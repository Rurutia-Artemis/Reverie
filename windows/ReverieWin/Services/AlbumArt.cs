using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows.Media.Imaging;

namespace ReverieWin.Services;

// The system image is a placeholder. Only persist verified, panel-sized artwork.
internal sealed class AlbumArt(HttpClient images, string folder,
    Func<string, string, Task<JsonElement>> search)
{
    internal const int MinSide = 480;
    private const int MaxFile = 2 * 1024 * 1024, MaxCount = 48;
    internal static int Side(BitmapSource? image) => image == null ? 0 : Math.Min(image.PixelWidth, image.PixelHeight);

    internal async Task<BitmapSource?> GetAsync(string title, string artist, string album, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(title)) return null;
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{title}\0{artist}\0{album}")));
        var file = Path.Combine(folder, key + ".art");
        BitmapSource? best = null, stale = null;
        try
        {
            token.ThrowIfCancellationRequested();
            var info = new FileInfo(file);
            if (info.Exists && info.Length is > 0 and <= MaxFile)
            {
                var cached = Decode(await File.ReadAllBytesAsync(file, token).ConfigureAwait(false));
                if (Side(cached) >= MinSide)
                {
                    if (info.LastWriteTimeUtc > DateTime.UtcNow.AddDays(-14)) return cached;
                    // Revalidate an old cover, but don't fall back to a tiny
                    // Windows thumbnail if the network or search is unavailable.
                    stale = cached;
                }
            }
        }
        catch (Exception) when (!token.IsCancellationRequested) { /* A stale or damaged cache is a miss. */ }

        Uri? picture = null;
        for (var attempt = 0; attempt < 3; attempt++)
        {
            token.ThrowIfCancellationRequested();
            if (attempt > 0) await Task.Delay(attempt == 1 ? 900 : 4000, token).ConfigureAwait(false);
            try
            {
                if (picture == null)
                {
                    var songs = await search(title, artist).WaitAsync(token).ConfigureAwait(false);
                    picture = Match(songs, title, artist, album);
                    if (picture == null) return stale ?? best;
                }
                // Drop thumbnail parameters supplied by the search result. Ask for the original
                // on the second try in case the scaled CDN variant failed or was undersized.
                var uri = attempt == 1 ? picture : new UriBuilder(picture) { Query = "param=800y800" }.Uri;
                using var response = await images.GetAsync(uri, token).ConfigureAwait(false);
                response.EnsureSuccessStatusCode();
                var bytes = await response.Content.ReadAsByteArrayAsync(token).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                var art = Decode(bytes);
                if (Side(art) <= Side(best)) continue;
                best = art;
                if (Side(best) < MinSide) continue;
                if (bytes.Length <= MaxFile) await SaveAsync(file, bytes, token).ConfigureAwait(false);
                return best;
            }
            catch (Exception) when (!token.IsCancellationRequested)
            {
                // Transient lookup, timeout, CDN or decoder failure. Never retry on a track change.
                if (attempt == 1) picture = null;
            }
        }
        return stale ?? best;
    }

    internal static Uri? Match(JsonElement songs, string title, string artist, string album)
    {
        static string Normal(string value) => value.Normalize(NormalizationForm.FormKC).Trim().ToUpperInvariant();
        static string Field(JsonElement item, string field) => item.ValueKind == JsonValueKind.Object &&
            item.TryGetProperty(field, out var prop) && prop.ValueKind == JsonValueKind.String ? prop.GetString()! : "";
        var songName = Normal(title);
        var performer = Normal(artist);
        var record = Normal(album);
        Uri? fallback = null;
        if (songs.ValueKind != JsonValueKind.Array) return null;
        foreach (var song in songs.EnumerateArray())
        {
            if (Normal(Field(song, "name")) != songName) continue;
            if (!song.TryGetProperty("al", out var al) && !song.TryGetProperty("album", out al)) continue;
            var sameAlbum = record.Length > 0 && Normal(Field(al, "name")) == record;
            if (performer.Length == 0 && !sameAlbum) continue;
            if (performer.Length > 0)
            {
                if (!song.TryGetProperty("ar", out var ar) && !song.TryGetProperty("artists", out ar)) continue;
                if (ar.ValueKind != JsonValueKind.Array) continue;
                var names = ar.EnumerateArray().Select(x => Normal(Field(x, "name"))).Where(s => s.Length > 0).ToArray();
                var parts = performer.Split(['/', ',', '&', '、', ';'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
                if (!names.Contains(performer) && (parts.Length == 0 || !parts.All(names.Contains))) continue;
            }
            if (!Uri.TryCreate(Field(al, "picUrl"), UriKind.Absolute, out var url) ||
                url.Scheme is not ("http" or "https") || url.UserInfo.Length > 0 || !url.IsDefaultPort ||
                !url.Host.EndsWith(".music.126.net", StringComparison.OrdinalIgnoreCase)) continue;
            var original = new UriBuilder(url) { Scheme = "https", Port = -1, Query = "", Fragment = "" }.Uri;
            if (sameAlbum) return original;
            fallback ??= original;
        }
        return fallback;
    }

    internal static BitmapSource? Decode(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes, writable: false);
        var frame = BitmapFrame.Create(stream, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
        if (frame.PixelWidth is < 1 or > 8192 || frame.PixelHeight is < 1 or > 8192) return null;
        stream.Position = 0;
        var bmp = new BitmapImage();
        bmp.BeginInit();
        bmp.CacheOption = BitmapCacheOption.OnLoad;
        if (frame.PixelWidth > 1024 && frame.PixelWidth >= frame.PixelHeight) bmp.DecodePixelWidth = 1024;
        else if (frame.PixelHeight > 1024) bmp.DecodePixelHeight = 1024;
        bmp.StreamSource = stream;
        bmp.EndInit();
        bmp.Freeze();
        return bmp;
    }

    private async Task SaveAsync(string path, byte[] bytes, CancellationToken token)
    {
        if (AppSettings.Simulation) return;
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            var directory = Directory.CreateDirectory(folder);
            await File.WriteAllBytesAsync(temp, bytes, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            File.Move(temp, path, true);
            foreach (var old in directory.EnumerateFiles("*.art").OrderByDescending(f => f.LastWriteTimeUtc).Skip(MaxCount))
                old.Delete();
        }
        catch (Exception) when (!token.IsCancellationRequested) { /* A read-only cache must not hide a good download. */ }
        finally { try { File.Delete(temp); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
    }
}
