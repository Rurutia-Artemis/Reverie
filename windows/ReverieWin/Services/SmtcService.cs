using System.IO;
using System.Windows.Media.Imaging;
using Windows.Foundation;
using Windows.Media.Control;
using Windows.Storage.Streams;
using MediaStatus = Windows.Media.Control.GlobalSystemMediaTransportControlsSessionPlaybackStatus;
using Session = Windows.Media.Control.GlobalSystemMediaTransportControlsSession;

namespace ReverieWin.Services;

/// <summary>
/// Windows-side equivalent of Reverie's NowPlayingStore: reads the system media session
/// (SMTC) that 网易云音乐 / QQ音乐 / Spotify / any other player publishes.
/// </summary>
public sealed class SmtcService
{
    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    private GlobalSystemMediaTransportControlsSession? _session;
    private string _key = "";

    public string Title { get; private set; } = "";
    public string Artist { get; private set; } = "";
    public string Album { get; private set; } = "";
    public BitmapSource? Cover { get; private set; }
    public string AppId { get; private set; } = "";
    public string OtherAppName { get; private set; } = "";
    public string LastDiagnostic { get; private set; } = "";
    public bool HasTrack => _session is not null && !string.IsNullOrWhiteSpace(Title);
    internal bool Paused { get; private set; }
    internal string? PlayerId => SettingIdOf(AppId);
    internal bool Connected => HasTrack && AllowedBySettings(AppId) &&
        Status(_session!) is MediaStatus.Paused or MediaStatus.Playing;

    internal event Action? TrackChanged;
    internal event Action? ThumbnailChanged;
    internal event Action? TransportChanging;
    internal bool HasArtwork { get; private set; }
    internal string TrackKey => _key;
    private int _coverGeneration;
    private Task? _loadingCover;
    private long _nextCoverProbe;
    private int _coverProbes;
    readonly SeekGate _seek = new();
    long _skipTime = -5000;
    bool _skipping;
    internal void CancelSeek() => _seek.Cancel();
    internal bool CanSeek => HasTrack && AllowedBySettings(AppId) && !Paused && !_skipping &&
        Environment.TickCount64 - _skipTime >= 650;
    internal static string KeyOf(string? app, string? title, string? artist, string? album) =>
        $"{app}\0{title}\0{artist}\0{album}";

    internal bool IsNetEase => PlayerId=="com.netease.163music";

    internal bool NeedsNetEaseRail
    {
        get
        {
            if (!IsNetEase) return false;
            try
            {
                var session = _session;
                if (session?.GetPlaybackInfo()?.Controls?.IsPlaybackPositionEnabled != true) return true;
                var time = session.GetTimelineProperties();
                return time.EndTime <= time.StartTime;
            }
            catch { return true; }
        }
    }

    internal async Task<bool> SeekAsync(TimeSpan position, TimeSpan duration, SeekDispatch? dispatch)
    {
        var session = _session;
        if (session is null || !CanSeek || duration <= TimeSpan.Zero) return false;
        int ticket = _seek.Next();
        var started = NeteaseElog.GetTickCount64();
        var key = _key;
        bool Current() => _seek.CanSend(ticket,started,NeteaseElog.GetTickCount64());
        async Task<bool> SameSong()
        {
            if (!Current()) return false;
            var props = await session.TryGetMediaPropertiesAsync().AsTask().WaitAsync(TimeSpan.FromMilliseconds(750));
            return Current() && IsPlaying(session) &&
                key == KeyOf(session.SourceAppUserModelId, props.Title, props.Artist, props.AlbumTitle);
        }
        if (NeedsNetEaseRail != (dispatch != null)) return false;
        position = SeekGate.Clamp(position, duration);
        try
        {
            await Task.Delay(180);
            if (!await SameSong()) return false;
            if (dispatch != null)
            {
                var ratio = position.TotalSeconds / duration.TotalSeconds;
                var clock = NeteaseElog.Instance;
                var sample = clock.Playhead();
                if (!sample.ok || !sample.playing || !clock.MatchesTrack(Title, Artist) || sample.duration != duration)
                    return false;
                var elapsed = sample.position.TotalSeconds / duration.TotalSeconds;
                var sent = await Task.Run(() => NeteaseProgress.SendAsync(ratio, elapsed, _seek, ticket, started, SameSong, dispatch));
                if (!sent && _seek.Current(ticket)) LogSeek(dispatch.AccessDenied ? "NetEase window access denied" :
                    dispatch.Unreadable ? "NetEase window unavailable" : "NetEase timeline not verified");
                return sent;
            }
            return Current() && await session.TryChangePlaybackPositionAsync(position.Ticks);
        }
        catch (Exception ex) { LogSeek($"seek {ex.GetType().Name}"); return false; }
    }

    internal static void LogSeek(string msg)
    {
        if (AppSettings.Simulation) return;
        try
        {
            var dir = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ReverieWin");
            Directory.CreateDirectory(dir);
            File.AppendAllText(System.IO.Path.Combine(dir, "seek.log"), $"{DateTime.Now:HH:mm:ss.fff} {msg}\n");
        }
        catch { }
    }

    public async Task PollMetadataAsync()
    {
        GlobalSystemMediaTransportControlsSession? session;
        try
        {
            _manager ??= await GlobalSystemMediaTransportControlsSessionManager.RequestAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(2));
            session = PickSession(_manager, out var otherApp);
            if (LastDiagnostic.StartsWith("manager:")) LastDiagnostic="";
            OtherAppName = otherApp;
        }
        catch (Exception ex)
        {
            _manager = null;
            LastDiagnostic = "manager: " + ex.Message;
            CancelSeek();
            return;
        }

        if (session is null)
        {
            Disconnect();
            return;
        }

        try
        {
            var props = await session.TryGetMediaPropertiesAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(2));
            // The user may deselect the source or the player may exit while
            // Windows is resolving the title. Don't publish that old response.
            var appId = session.SourceAppUserModelId ?? "";
            var status = Status(session);
            if (!CanPublish(appId, status, props.Title)) { Disconnect(); return; }
            var key = KeyOf(appId, props.Title, props.Artist, props.AlbumTitle);
            var changed = key != _key;
            // Publish a session together with its metadata. Until then, controls
            // cannot accidentally operate on a different app than the one shown.
            _session = session;
            if (LastDiagnostic.StartsWith("props:")) LastDiagnostic="";
            var paused = status == MediaStatus.Paused;
            if (paused && !Paused)
            {
                CancelSeek();
                TransportChanging?.Invoke();
            }
            Paused = paused;
            if (!changed && (Environment.TickCount64 < _nextCoverProbe ||
                Cover is not null && (AlbumArt.Side(Cover) >= AlbumArt.MinSide || _coverProbes >= 2))) return;

            _key = key;
            Title = props.Title ?? "";
            Artist = props.Artist ?? "";
            Album = props.AlbumTitle ?? "";
            AppId = appId;

            bool artworkArrived = !changed && !HasArtwork && props.Thumbnail is not null;
            HasArtwork = props.Thumbnail is not null;
            if (changed)
            {
                CancelSeek();
                _coverGeneration++;
                _loadingCover = null;
                _coverProbes = 0;
                _nextCoverProbe = 0;
                Cover = null;
                TrackChanged?.Invoke();
            }
            // NetEase already starts HD artwork with the title. A late system
            // thumbnail must not clear the HD cover or restart its download.
            else if (artworkArrived && !IsNetEase) TrackChanged?.Invoke();
            if (props.Thumbnail is {} thumb && _loadingCover is not { IsCompleted:false })
            {
                if (Cover is not null) _coverProbes++;
                _nextCoverProbe = Environment.TickCount64 + (_coverProbes == 0 ? 1800 : 4500);
                _loadingCover = RefreshCoverAsync(thumb,_coverGeneration);
            }
        }
        catch (Exception ex)
        {
            // A player can close mid-read; keep the last good frame and retry on the next tick.
            LastDiagnostic = "props: " + ex.Message;
            CancelSeek();
        }
    }

    private async Task RefreshCoverAsync(IRandomAccessStreamReference thumb,int generation)
    {
        var cover = await LoadCoverAsync(thumb);
        if (generation != _coverGeneration || cover is null || AlbumArt.Side(cover) <= AlbumArt.Side(Cover)) return;
        Cover = cover;
        LastDiagnostic = "";
        ThumbnailChanged?.Invoke();
    }

    public (bool playing, TimeSpan position, TimeSpan duration, DateTimeOffset updated) Playhead()
    {
        var session = _session;
        if (session is null) return (false, TimeSpan.Zero, TimeSpan.Zero, DateTimeOffset.UtcNow);
        try
        {
            var info = session.GetPlaybackInfo();
            var timeline = session.GetTimelineProperties();
            var playing = info.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
            var duration = timeline.EndTime - timeline.StartTime;
            return (playing, timeline.Position, duration, timeline.LastUpdatedTime);
        }
        catch
        {
            return (false, TimeSpan.Zero, TimeSpan.Zero, DateTimeOffset.UtcNow);
        }
    }

    public Task<bool> ToggleAsync()
    {
        CancelSeek();
        TransportChanging?.Invoke();
        return Guard(s => s.TryTogglePlayPauseAsync());
    }

    // Explicit play, never toggle: a cold-started player may already be playing.
    // The session can be ready to accept a command before the first title arrives.
    internal async Task<bool> SendAfterLaunchAsync(string id, MusicCommand command, Func<bool> cancelled)
    {
        var manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync()
            .AsTask().WaitAsync(TimeSpan.FromSeconds(2));
        long until = Environment.TickCount64 + 10000;
        while (!cancelled() && Environment.TickCount64 < until)
        {
            if (AppSettings.AllowedSources.Count!=0 && !AppSettings.AllowedSources.Contains(id)) return false;
            var sessions = manager.GetSessions();
            if (sessions.Any(s=>IsMusicSource(s) && IsPlaying(s) && SettingIdOf(s.SourceAppUserModelId)!=id)) return false;
            var target = sessions.FirstOrDefault(s=>SettingIdOf(s.SourceAppUserModelId)==id &&
                Status(s) is MediaStatus.Playing or MediaStatus.Paused or MediaStatus.Stopped);
            if (target!=null)
            {
                // A player can publish a temporary session and replace it during startup.
                GlobalSystemMediaTransportControlsSessionPlaybackInfo info;
                try { info = target.GetPlaybackInfo(); }
                catch (System.Runtime.InteropServices.COMException) { await Task.Delay(300); continue; }
                if (info?.Controls == null) { await Task.Delay(300); continue; }
                var buttons = info.Controls;
                if (command==MusicCommand.Play && info.PlaybackStatus==MediaStatus.Playing) return true;
                var operation = command switch
                {
                    MusicCommand.Play when buttons.IsPlayEnabled => target.TryPlayAsync(),
                    MusicCommand.Next when buttons.IsNextEnabled => target.TrySkipNextAsync(),
                    MusicCommand.Previous when buttons.IsPreviousEnabled => target.TrySkipPreviousAsync(),
                    _ => null
                };
                if (operation!=null) return await operation.AsTask().WaitAsync(TimeSpan.FromSeconds(2));
            }
            await Task.Delay(300);
        }
        return false;
    }
    public Task<bool> NextAsync() => Skip(true);
    public Task<bool> PreviousAsync() => Skip(false);

    async Task<bool> Skip(bool next)
    {
        CancelSeek();
        TransportChanging?.Invoke();
        if (_skipping || Environment.TickCount64 - _skipTime < 350) return false;
        _skipping = true;
        _skipTime = Environment.TickCount64;
        try { return await Guard(s => next ? s.TrySkipNextAsync() : s.TrySkipPreviousAsync()); }
        finally { _skipTime = Environment.TickCount64; _skipping = false; }
    }

    private async Task<bool> Guard(Func<GlobalSystemMediaTransportControlsSession, IAsyncOperation<bool>> action)
    {
        var session = _session;
        if (session is null) return false;
        var track = _key;
        try
        {
            if (!await _seek.WaitForReleaseAsync() || track != _key || !Connected ||
                !ReferenceEquals(session, _session)) return false;
            return await action(session).AsTask().WaitAsync(TimeSpan.FromSeconds(2));
        }
        catch
        {
            return false;
        }
    }

    private void Disconnect()
    {
        _session = null;
        CancelSeek();
        // A player can withdraw its media session while paused. Keep only that
        // frame in memory; never direct a transport command to a defunct session.
        if (Paused && AllowedBySettings(AppId)) return;
        Clear();
    }

    private void Clear()
    {
        _session = null;
        Paused = false;
        _coverGeneration++;
        _loadingCover = null;
        HasArtwork = false;
        Title = "";
        Artist = "";
        Album = "";
        Cover = null;
        AppId = "";
        if (_key.Length==0) return;
        _key = "";
        CancelSeek();
        TrackChanged?.Invoke();
    }

    // Upstream only shows music apps (netease / Apple Music) unless the user allows more; browsers
    // (ego lite, Edge, Chrome...) and video clients also publish SMTC sessions while a video is
    // open. Those are treated as "other app" and only shown as a hint while actually playing.
    private static readonly string[] MusicSourceHints =
    {
        "cloudmusic", "netease.163music", "qqmusic", "spotify", "itunes", "applemusic", "foobar2000",
        "aimp", "kugou", "kwmusic", "migu", "sodamusic", "music.ui",
    };

    private static bool IsMusicSource(GlobalSystemMediaTransportControlsSession session)
    {
        try
        {
            var id = (session.SourceAppUserModelId ?? "").ToLowerInvariant();
            if (id.Length == 0) return false;
            foreach (var hint in MusicSourceHints)
                if (id.Contains(hint, StringComparison.Ordinal)) return true;
            return MusicLauncher.StoreId(id)!=null;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Maps a Windows session's app id to the upstream bundle id stored in settings.</summary>
    internal static string? SettingIdOf(string appId)
    {
        var id = (appId ?? "").ToLowerInvariant();
        if (id.Length == 0) return null;
        if (id.Contains("cloudmusic") || id.Contains("netease")) return "com.netease.163music";
        if (id.Contains("spotify")) return "com.spotify.client";
        if (id.Contains("itunes") || id.Contains("applemusic") || id.Contains("music.ui")) return "com.apple.Music";
        if (id.Contains("qqmusic")) return "com.tencent.QQMusicMac";
        return MusicLauncher.StoreId(id);
    }

    /// <summary>Upstream allowed list: empty = all sources; otherwise only the ticked players count as music.</summary>
    private static bool AllowedBySettings(string appId)
    {
        var allowed = AppSettings.AllowedSources;
        if (allowed.Count == 0) return true;
        var sid = SettingIdOf(appId);
        return sid is not null && allowed.Contains(sid);
    }

    internal static bool CanPublish(string app, MediaStatus status, string? title) =>
        status is MediaStatus.Paused or MediaStatus.Playing && AllowedBySettings(app)
        && !string.IsNullOrWhiteSpace(title);

    private static MediaStatus Status(Session session)
    {
        try { return session.GetPlaybackInfo().PlaybackStatus; }
        catch { return MediaStatus.Closed; }
    }

    private static bool IsPlaying(Session session) => Status(session)==MediaStatus.Playing;

    private static string DisplayNameOf(string appId)
    {
        var id = (appId ?? "").ToLowerInvariant();
        if (id.Length == 0) return "其它应用";
        if (id.Contains("egolite")) return "ego Lite 浏览器";
        if (id.Contains("msedge") || id.Contains("microsoftedge")) return "Edge";
        if (id.Contains("chrome")) return "Chrome";
        if (id.Contains("firefox")) return "Firefox";
        if (id.Contains("bilibili") || id.Contains("哔哩")) return "哔哩哔哩";
        if (id.Contains("cloudmusic")) return "网易云音乐";
        if (id.Contains("qqmusic")) return "QQ音乐";
        if (id.Contains("spotify")) return "Spotify";
        return appId ?? "其它应用";
    }

    private GlobalSystemMediaTransportControlsSession? PickSession(
        GlobalSystemMediaTransportControlsSessionManager manager, out string otherApp)
    {
        otherApp = "";
        // Playback drives navigation; a paused session still drives the player UI.
        var sessions = manager.GetSessions().Select(s=>(Session:s,State:Status(s))).ToList();
        var playing = sessions.Where(s=>s.State==MediaStatus.Playing).Select(s=>s.Session).ToList();
        var music = playing.Where(s => IsMusicSource(s) && AllowedBySettings(s.SourceAppUserModelId ?? "")).ToList();

        if (music.Count > 0)
        {
            var current = manager.GetCurrentSession();
            if (current is not null && music.Contains(current) && HasTimeline(current)) return current;
            return music.FirstOrDefault(HasTimeline) ?? music[0];
        }

        var paused = sessions.Where(s=>s.State==MediaStatus.Paused && IsMusicSource(s.Session)
            && AllowedBySettings(s.Session.SourceAppUserModelId ?? "")).Select(s=>s.Session).ToList();
        if (paused.Count > 0)
        {
            var last = paused.FirstOrDefault(s=>s==_session) ??
                paused.FirstOrDefault(s=>s.SourceAppUserModelId==AppId);
            if (last != null) return last;
            if (!Paused || !AllowedBySettings(AppId))
            {
                var current = manager.GetCurrentSession();
                return paused.FirstOrDefault(s=>s==current) ?? paused[0];
            }
        }
        var other = playing.FirstOrDefault();
        if (other is not null) otherApp = DisplayNameOf(other.SourceAppUserModelId ?? "");
        return null;
    }

    private static bool HasTimeline(GlobalSystemMediaTransportControlsSession session)
    {
        try
        {
            return session.GetTimelineProperties().EndTime > TimeSpan.Zero;
        }
        catch
        {
            return false;
        }
    }

    private async Task<BitmapSource?> LoadCoverAsync(IRandomAccessStreamReference? reference)
    {
        if (reference is null)
        {
            LastDiagnostic = "cover: no thumbnail reference";
            return null;
        }

        var stage = "open";
        try
        {
            using var stream = await reference.OpenReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(3));
            stage = "size";
            if (stream.Size > 16 * 1024 * 1024) return null;
            var size = (uint)stream.Size;
            if (size == 0)
            {
                LastDiagnostic = "cover: empty stream";
                return null;
            }

            stage = "inputstream";
            var input = stream.GetInputStreamAt(0);
            stage = "reader";
            using var reader = new DataReader(input);
            stage = "load";
            if (await reader.LoadAsync(size).AsTask().WaitAsync(TimeSpan.FromSeconds(3)) != size) return null;
            stage = "read";
            var bytes = new byte[size];
            reader.ReadBytes(bytes);

            stage = "decode";
            // Don't decode a full-resolution embedded picture on the UI thread.
            return await Task.Run(() => AlbumArt.Decode(bytes));
        }
        catch (Exception ex)
        {
            LastDiagnostic = $"cover[{stage}]: " + ex.GetType().Name + " " + ex.Message;
            return null;
        }
    }
}
