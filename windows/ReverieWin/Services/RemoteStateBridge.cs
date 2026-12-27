using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Threading;

namespace ReverieWin.Services;

/// <summary>
/// 一次状态采样（对应原版 RemoteStateBridge.messages() 的输入）：
/// 由 MainWindow 在 UI 线程上按当前界面状态构造。桥只做过滤/编码/trackKey 覆盖，
/// 不直接读取任何 WPF 控件或播放器对象，因此可脱离主窗口测试。
/// </summary>
public sealed class RemoteBridgeState
{
    /// <summary>外观（原版 palette + settings 各项开关）。桥原样发送。</summary>
    public RemoteAppearance Appearance { get; set; } = new();

    /// <summary>音乐。桥会覆盖 <see cref="RemoteMusic.TrackKey"/> 为当前 Track 计算的 key；其余字段原样发送。</summary>
    public RemoteMusic Music { get; set; } = new();

    /// <summary>歌词。桥会覆盖 <see cref="RemoteLyrics.TrackKey"/>；line 的 tr 字段原样发送。</summary>
    public RemoteLyrics Lyrics { get; set; } = new();

    /// <summary>额度原始数据（未过滤）。桥只保留 Claude/Codex、最多 6 张卡，并过滤各 provider 字典。</summary>
    public RemoteQuota Quota { get; set; } = new();

    /// <summary>花费原始数据（未过滤）。桥只保留 Claude/Codex 的 provider；days 与 dayLabels 不等长时清空 days。</summary>
    public RemoteCost Cost { get; set; } = new();

    /// <summary>
    /// 当前曲目身份；null 表示 idle（或 otherApp 之外没有可播放曲目）→ trackKey 为 null。
    /// 由业务层根据播放器状态计算（原版 MusicViewModel.identity）。
    /// </summary>
    public RemoteTrackIdentity? Track { get; set; }

    /// <summary>封面/背景原始素材（原版 m.artwork / m.backdrop）。null 表示无封面。</summary>
    public RemoteArtworkSource? Artwork { get; set; }
}

/// <summary>
/// 状态桥（原版 RemoteStateBridge.swift 的 1:1 移植）：把界面状态推到 <see cref="RemoteServer"/>，
/// 把客户端的命令回传给播放控制。
///
/// 与原版一致的职责划分：
/// - 桥负责：跟随 <see cref="RemoteSettingsStore.Enabled"/> 启停服务、30s 节流推送、配对/登录后的即时快照、
///   曲目身份 → trackKey、封面/背景编码缓存、quota/cost 白名单过滤、命令的 trackKey 门控；
/// - 主窗口负责：构造 <see cref="RemoteBridgeState"/>（读 UI 状态）、响应 <see cref="PlaybackRequested"/>、
///   把 <see cref="CostPeriodRequested"/> 写回花费周期（原版 settings.costPeriod）。
///
/// 线程模型：
/// - 在 WPF 界面线程构造时会自动捕获 <see cref="SynchronizationContext.Current"/>（DispatcherSynchronizationContext）。
///   快照通过 Send 阻塞服务端读线程、在 UI 线程读状态；命令通过 Post 派发到 UI 线程；
///   <see cref="PublishNow"/> 在 UI 线程调用时内联执行。
/// - 若当前没有同步上下文（控制台/测试），全部内联执行。
/// </summary>
public sealed class RemoteStateBridge : IDisposable
{
    private readonly RemoteSettingsStore _settings;
    private readonly Func<RemoteBridgeState> _stateProvider;
    private readonly object _lifecycle = new();
    private readonly HashSet<string> _digests = new(StringComparer.Ordinal);
    private Timer? _timer;
    private bool _started;
    private bool _appliedEnabled;
    private bool _disposed;

    // artwork 缓存（原版 artworkKey / lastCover / lastBackdrop / coverJPEG / backdropPNG）
    private string? _artworkKey;
    private object? _lastCover;
    private object? _lastBackdrop;
    private string? _coverJpeg;
    private string? _backdropPng;

    /// <summary>
    /// 构造桥。不会立即监听；调用 <see cref="Start"/> 后才跟随 settings 启停。
    /// </summary>
    /// <param name="settings">远程设置存储（独立 remote.json；Enabled 默认 false）。</param>
    /// <param name="stateProvider">返回当前界面状态；会在 UI 线程上被调用（无同步上下文时内联）。</param>
    /// <param name="options">服务端选项（测试可改端口/超时）；null 用默认（47800..47809）。</param>
    /// <param name="macName">welcome.macName；null 用 Environment.MachineName。</param>
    public RemoteStateBridge(
        RemoteSettingsStore settings,
        Func<RemoteBridgeState> stateProvider,
        RemoteServerOptions? options = null,
        string? macName = null)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _stateProvider = stateProvider ?? throw new ArgumentNullException(nameof(stateProvider));
        SyncContext = SynchronizationContext.Current;
        Server = new RemoteServer(settings, options, macName);
        Server.Snapshot = () => RunOnUi(() => (IReadOnlyList<RemoteMessage>)BuildMessages());
        Server.CommandReceived += OnServerCommand;
    }

    /// <summary>底层服务端（端口/状态/日志等只读观察用；启停由桥管理，不要直接 Start/Stop）。</summary>
    public RemoteServer Server { get; }

    /// <summary>设置存储（与构造参数相同）。</summary>
    public RemoteSettingsStore Settings => _settings;

    /// <summary>
    /// 用于快照（Send）与命令派发（Post）的同步上下文；默认构造时捕获的 Current。
    /// 设为 null = 全部内联（控制台/测试）。
    /// </summary>
    public SynchronizationContext? SyncContext { get; set; }

    /// <summary>
    /// quota/cost 允许的 provider 白名单。原版写死 ["Claude","Codex"]（<see cref="RemoteProtocol.RemoteProviders"/>），
    /// 默认同原版；Windows 版来源是 Claude/Codex/Antigravity（及 extras，见 QuotaProviders），
    /// 可在 Start() 前改成对应名称（如 new[]{"Claude","Codex","Antigravity"}），或设为空集合 = 不筛选。
    /// 同时作用于 cards、providerUpdatedAt、stale、problems、plans 和 cost.providers。
    /// </summary>
    public IReadOnlyList<string> AllowedProviders { get; set; } = RemoteProtocol.RemoteProviders;

    /// <summary>
    /// 播放命令（playPause/next/prev）已通过 trackKey 校验后触发；参数是动作本身。
    /// 在 UI 线程触发。like 不触发（原版兼容旧客户端但不处理收藏）。
    /// 处理函数同步改播放器状态即可；桥随后按 30s 节流窗口内的合并规则推送新状态（无需自行 PublishNow，重复调用也安全）。
    /// </summary>
    public event Action<RemoteCommandAction>? PlaybackRequested;

    /// <summary>
    /// setCostPeriod 命令触发（不受 trackKey 限制）。在 UI 线程触发；处理函数把新周期写回界面后，
    /// 桥会立刻调用 <see cref="PublishNow"/>（原版：settings.costPeriod = period; schedule()）。
    /// </summary>
    public event Action<RemoteCostPeriod>? CostPeriodRequested;

    /// <summary>
    /// 开始跟随设置（幂等）：若 settings.Enabled 已为 true 则立刻启动服务并推送一次；
    /// 之后 Enabled 切换、设备增删由桥自动处理。不会修改 settings。
    /// </summary>
    public void Start()
    {
        lock (_lifecycle)
        {
            if (_disposed || _started) return;
            _started = true;
            _settings.Changed += OnSettingsChanged;
        }
        ApplyEnabled();
    }

    /// <summary>
    /// 停止服务并停止跟随设置（幂等；不改 settings.Enabled，下一次 Start 会按 Enabled 恢复）。
    /// 应用退出或主窗口关闭时调用；与设置页开关无关（关开关应改 settings.Enabled = false）。
    /// </summary>
    public void Stop()
    {
        lock (_lifecycle)
        {
            if (!_started) return;
            _started = false;
            _settings.Changed -= OnSettingsChanged;
            DisposeTimer();
        }
        _appliedEnabled = false;
        Server.Stop();
    }

    /// <summary>
    /// 立即推送一次当前状态（原版 schedule() 的同步版本）。仅当 settings.Enabled 为 true 时生效；
    /// 服务未运行、或内容与上次相同（服务端按类型去重/缓存）时不会发出任何东西。
    /// 界面状态变化后调用即可，不必等 30s 定时器；重复调用安全。
    /// </summary>
    public void PublishNow()
    {
        if (_disposed || !_settings.Enabled) return;
        PublishCore();
    }

    /// <summary>停止服务并释放服务端（幂等）；之后 settings 变化不再触发启停。</summary>
    public void Dispose()
    {
        if (_disposed) return;
        Stop();
        _disposed = true;
        Server.Dispose();
    }

    // ── 设置跟随 ──────────────────────────────────────────────────────────

    private void OnSettingsChanged()
    {
        if (_disposed || !_started) return;
        if (_settings.Enabled != _appliedEnabled)
        {
            ApplyEnabled();
            return;
        }
        if (!_appliedEnabled) return;

        // 设备表变化（配对成功 AddDevice / 删除 / 改名）→ 通知服务端断开已失效设备。
        // 原版：settings.$remoteDevices.dropFirst() → server.devicesChanged()。
        HashSet<string> digests;
        try { digests = _settings.DeviceDigests(); }
        catch { return; }
        lock (_lifecycle)
        {
            if (_digests.SetEquals(digests)) return;
            _digests.Clear();
            foreach (var d in digests) _digests.Add(d);
        }
        Server.DevicesChanged();
    }

    private void ApplyEnabled()
    {
        bool enabled;
        lock (_lifecycle)
        {
            if (_disposed || !_started) return;
            enabled = _settings.Enabled;
            if (enabled == _appliedEnabled) return;
            _appliedEnabled = enabled;
            if (!enabled)
            {
                DisposeTimer();
                Server.Stop();
                return;
            }
            _digests.Clear();
            foreach (var d in _settings.DeviceDigests()) _digests.Add(d);
        }
        if (!enabled) return;

        // 原版 setEnabled(true)：server.start(); server.publish(messages()); 起 30s 定时器。
        Server.Start();
        PublishCore();
        lock (_lifecycle)
        {
            if (_disposed || !_started || !_settings.Enabled) return;
            DisposeTimer();
            _timer = new Timer(_ => PublishFromTimer(), null, TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(30));
        }
    }

    private void DisposeTimer()
    {
        _timer?.Dispose();
        _timer = null;
    }

    private void PublishFromTimer()
    {
        // 原版 schedule()：定时器回调只排一次推送；合并由服务端 publish 完成。
        Post(PublishCore);
    }

    // ── 状态推送 ──────────────────────────────────────────────────────────

    private void PublishCore()
    {
        try
        {
            if (!_settings.Enabled) return;
            var messages = RunOnUi(BuildMessages);
            Server.Publish(messages);
        }
        catch (Exception ex)
        {
            Log("Remote publish failed: " + ex.Message);
        }
    }

    private RemoteMessage[] BuildMessages()
    {
        var state = _stateProvider();
        var key = RemoteTrack.Key(state.Track);

        var music = state.Music ?? new RemoteMusic();
        var lyrics = state.Lyrics ?? new RemoteLyrics();
        // 原版：m.trackKey 由桥计算并覆盖；客户端回传的 cmd.trackKey 必须与之相等才执行。
        music.TrackKey = key;
        lyrics.TrackKey = key;

        // 原版：phase 只发 idle/otherApp/track；otherAppName 仅 otherApp 状态携带（由桥按 phase 归一）。
        if (music.Phase is not ("track" or "otherApp")) music.Phase = "idle";
        music.OtherAppName = music.Phase == "otherApp" ? music.OtherAppName : null;

        // 原版：liked 仅 fixture 模式为 true，正常运行恒为 nil（省略）；fixture 模式未移植 → 恒省略。
        music.Liked = null;

        // artwork：key 变化或图像对象引用变化才重新编码；同曲同封面不重复编码（原版缓存语义）。
        RemoteArtwork artwork;
        if (key is null)
        {
            _artworkKey = null;
            _lastCover = null;
            _lastBackdrop = null;
            _coverJpeg = null;
            _backdropPng = null;
            artwork = new RemoteArtwork { TrackKey = null };
        }
        else
        {
            var src = state.Artwork;
            object? cover = src?.Cover;
            object? backdrop = src?.Backdrop;
            if (key != _artworkKey || !ReferenceEquals(cover, _lastCover))
            {
                _coverJpeg = src?.Cover is { } c ? RemoteMedia.EncodeCoverJpeg(c) : null;
                _lastCover = cover;
            }
            if (key != _artworkKey || !ReferenceEquals(backdrop, _lastBackdrop))
            {
                _backdropPng = src?.Backdrop is { } b ? RemoteMedia.EncodeBackdropPng(b) : null;
                _lastBackdrop = backdrop;
            }
            _artworkKey = key;
            artwork = new RemoteArtwork
            {
                TrackKey = key,
                CoverJpeg = _coverJpeg,
                BackdropPng = _backdropPng,
                BackdropLuminance = src?.BackdropLuminance,
            };
        }

        return new RemoteMessage[]
        {
            state.Appearance ?? new RemoteAppearance(),
            music,
            lyrics,
            artwork,
            FilterQuota(state.Quota),
            FilterCost(state.Cost),
        };
    }

    // ── quota / cost 过滤（原版 RemoteStateBridge.messages()） ──────────────

    private bool AllowedProvider(string? name)
    {
        if (name is null) return false;
        var allowed = AllowedProviders;
        if (allowed is null || allowed.Count == 0) return true; // 空 = 不筛选
        return allowed.Contains(name, StringComparer.Ordinal);
    }

    private RemoteQuota FilterQuota(RemoteQuota? source)
    {
        if (source is null) return new RemoteQuota();
        var cards = new List<RemoteQuotaCard>();
        foreach (var card in source.Cards ?? new List<RemoteQuotaCard>())
        {
            if (cards.Count >= RemoteProtocol.RemoteQuotaLimit) break;
            if (!AllowedProvider(card.Provider)) continue;
            cards.Add(new RemoteQuotaCard
            {
                Id = card.Id,
                Provider = card.Provider,
                Title = card.Title,
                Kind = card.Kind,
                Used = card.Used,
                WindowMinutes = card.WindowMinutes,
                ResetsAt = card.ResetsAt,
                Amount = card.Amount,
                Unit = card.Unit,
                Colors = new List<string>(card.Colors ?? new List<string>()),
            });
        }

        return new RemoteQuota
        {
            Status = source.Status,
            Reason = source.Reason,
            Cards = cards,
            UpdatedMinutes = source.UpdatedMinutes,
            UpdatedAt = source.UpdatedAt,
            ProviderUpdatedAt = FilterDict(source.ProviderUpdatedAt, v => v),
            StaleAfter = source.StaleAfter,
            Stale = FilterDict(source.Stale, v => v),
            Problems = FilterDict(source.Problems, v => v),
            Plans = FilterDict(source.Plans, v => v),
            ShowUsed = source.ShowUsed,
            Now = source.Now,
        };
    }

    private Dictionary<string, TValue> FilterDict<TValue>(
        Dictionary<string, TValue>? source, Func<TValue, TValue> _)
    {
        var result = new Dictionary<string, TValue>();
        if (source is null) return result;
        foreach (var (name, value) in source)
        {
            if (AllowedProvider(name)) result[name] = value;
        }
        return result;
    }

    private RemoteCost FilterCost(RemoteCost? source)
    {
        if (source is null) return new RemoteCost();
        var providers = new List<RemoteCostProvider>();
        foreach (var provider in source.Providers ?? new List<RemoteCostProvider>())
        {
            if (!AllowedProvider(provider.Name)) continue;
            var models = new List<RemoteCostModel>();
            foreach (var model in provider.Models ?? new List<RemoteCostModel>())
            {
                models.Add(new RemoteCostModel
                {
                    Id = model.Id,
                    Name = model.Name,
                    Usd = model.Usd,
                    Tokens = model.Tokens,
                    Colors = new List<string>(model.Colors ?? new List<string>()),
                });
            }
            providers.Add(new RemoteCostProvider
            {
                Name = provider.Name,
                Models = models,
                Daily = new List<double>(provider.Daily ?? new List<double>()),
                Total = provider.Total,
            });
        }

        // 原版：days = cost.summary?.days ?? []; if days.count != dayLabels.count { days = [] }
        var dayLabels = source.DayLabels ?? new List<string>();
        var days = source.Days ?? new List<int>();
        var filteredDays = days.Count == dayLabels.Count
            ? new List<int>(days)
            : new List<int>();

        return new RemoteCost
        {
            Providers = providers,
            Period = source.Period,
            Days = filteredDays,
            DayLabels = new List<string>(dayLabels),
            UpdatedMinutes = source.UpdatedMinutes,
            UpdatedAt = source.UpdatedAt,
            Scanning = source.Scanning,
            Now = source.Now,
        };
    }

    // ── 命令处理（原版 RemoteStateBridge.command） ──────────────────────────

    private void OnServerCommand(RemoteCommand command)
    {
        if (_disposed) return;
        Post(() => HandleCommand(command));
    }

    private void HandleCommand(RemoteCommand command)
    {
        // setCostPeriod 不受 trackKey 门控：原版先于身份判断处理，并改 settings.costPeriod 后 schedule()。
        if (command.Action == RemoteCommandAction.SetCostPeriod)
        {
            if (command.Period is { } period)
            {
                try
                {
                    CostPeriodRequested?.Invoke(period);
                }
                catch (Exception ex)
                {
                    Log("Remote cost period handler failed: " + ex.Message);
                }
                PublishNow();
            }
            return;
        }

        RemoteBridgeState state;
        try
        {
            state = _stateProvider();
        }
        catch (Exception ex)
        {
            Log("Remote command state read failed: " + ex.Message);
            return;
        }

        // 原版：identity = music.vm(now).identity; guard trackKey(identity) == c.trackKey else return
        var key = RemoteTrack.Key(state.Track);
        if (key is null || !string.Equals(key, command.TrackKey, StringComparison.Ordinal))
        {
            Log($"Remote cmd ignored (track mismatch): {command.Action}");
            return;
        }

        switch (command.Action)
        {
            case RemoteCommandAction.PlayPause:
            case RemoteCommandAction.Next:
            case RemoteCommandAction.Prev:
                try
                {
                    PlaybackRequested?.Invoke(command.Action);
                }
                catch (Exception ex)
                {
                    Log("Remote playback handler failed: " + ex.Message);
                }
                break;
            case RemoteCommandAction.Like:
                // 原版：兼容旧客户端（like 会带 trackKey 到达），但不处理收藏。
                break;
            default:
                break;
        }
    }

    // ── 线程调度 ──────────────────────────────────────────────────────────

    private T RunOnUi<T>(Func<T> func)
    {
        var ctx = SyncContext;
        if (ctx is null || ReferenceEquals(SynchronizationContext.Current, ctx)) return func();
        T result = default!;
        Exception? error = null;
        ctx.Send(_ =>
        {
            try { result = func(); }
            catch (Exception ex) { error = ex; }
        }, null);
        if (error is not null) ExceptionDispatchInfo.Capture(error).Throw();
        return result;
    }

    private void Post(Action action)
    {
        var ctx = SyncContext;
        if (ctx is null || ReferenceEquals(SynchronizationContext.Current, ctx))
        {
            try { action(); }
            catch (Exception ex) { Log("Remote bridge callback failed: " + ex.Message); }
            return;
        }
        try
        {
            ctx.Post(_ =>
            {
                try { action(); }
                catch (Exception ex) { Log("Remote bridge callback failed: " + ex.Message); }
            }, null);
        }
        catch (Exception ex)
        {
            Log("Remote bridge post failed: " + ex.Message);
        }
    }

    private void Log(string message)
    {
        try { Server.Log?.Invoke(message); }
        catch { /* 日志回调不得影响协议 */ }
    }
}
