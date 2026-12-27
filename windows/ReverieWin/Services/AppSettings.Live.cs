using System.IO;
using System.Security.Cryptography;
using System.Text.Json;

namespace ReverieWin.Services;

internal enum LiveSync { Unchanged, Loaded, Missing, Unreadable }

public static partial class AppSettings
{
    internal static bool LivePreview { get; set; }
    internal static bool OfflineDemo => Simulation && !LivePreview;

    private static (long Saved,long Length,long Credentials,long Legacy)? _seen;
    private static byte[]? _content;

    internal static bool SavedBoard(out string? code)
    {
        code=null;
        try
        {
            var dto=JsonSerializer.Deserialize<SettingsDto>(File.ReadAllBytes(FilePath),JsonOpts);
            if(dto==null)return false;
            code=dto.BoardLayout;
            return true;
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or JsonException){return false;}
    }

    // The installed panel remains the only writer. Never create/repair a profile here.
    internal static LiveSync ReadLive(bool force = false)
    {
        if (!Simulation || !LivePreview) throw new InvalidOperationException();
        try
        {
            var info = new FileInfo(FilePath);
            if (!info.Exists) return LiveSync.Missing;
            var stamp = (Saved: info.LastWriteTimeUtc.Ticks, info.Length,
                Credentials: File.GetLastWriteTimeUtc(CredentialsPath).Ticks,
                Legacy: File.GetLastWriteTimeUtc(LegacyCredentialsPath).Ticks);
            if (!force && _seen == stamp) return LiveSync.Unchanged;
            var dto = JsonSerializer.Deserialize<SettingsDto>(File.ReadAllBytes(FilePath), JsonOpts);
            if (dto == null) return LiveSync.Unreadable;

            // Normal usage scans touch the file every minute. They must not rebuild a
            // playing video, dismiss a manual page selection, or interrupt a seek.
            var scanned = dto.CostScanAt;
            dto.CostScanAt = null;
            var hash = SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(dto, JsonOpts));
            dto.CostScanAt = scanned;
            if (!force && _seen is {} prior && prior.Credentials == stamp.Credentials &&
                prior.Legacy == stamp.Legacy && hash.AsSpan().SequenceEqual(_content))
            {
                _seen = stamp;
                return LiveSync.Unchanged;
            }

            Load(dto);
            if (_readFailed || CredentialIssue != null) return LiveSync.Unreadable;
            _seen = stamp;
            _content = hash;
            return LiveSync.Loaded;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
        {
            return LiveSync.Unreadable;
        }
    }
}
