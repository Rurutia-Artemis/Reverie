using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows.Threading;

namespace ReverieWin.Services;

// Only opt-in checks from a regular panel. Never follow a URL supplied in release JSON.
internal static class WindowsUpdates
{
    private const string Repo="DUOROUNAI/Reverie";
    private const string Api="https://api.github.com/repos/"+Repo+"/releases";
    private const int PageSize=30;
    private const string TagPrefix="windows-v";
    private const string Releases="https://github.com/"+Repo+"/releases";
    private static readonly string Stamp=Path.Combine(AppSettings.FolderPath,"windows-update.json");
    private static readonly DispatcherTimer Timer=new(){Interval=TimeSpan.FromMinutes(30)};
    private static readonly string Build=typeof(WindowsUpdates).Assembly
        .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0]??"0.0.0";
    private static readonly Version Current=Version.Parse(Build.Split('-')[0]);
    internal static string Label=>"Windows  "+Build;
    internal static string? NewVersion{get;private set;}
    private static bool _normal;
    private static CancellationTokenSource? _request;
    private static DateTime _last;
    private static bool _failed;
    internal static event Action? Changed;
    private sealed record CheckResult(DateTime Checked,string? Version,bool Failed,bool VerifiedTag);
    internal static string Status=> !AppSettings.CheckWindowsUpdates
        ? Sk.Tr("仅检查 Windows 版，不会自动下载","Windows releases only. No automatic downloads.")
        : NewVersion is {} v ? Sk.Tr($"发现 Windows 新版本 {v}",$"Windows {v} available")
        : _request!=null ? Sk.Tr("正在检查…","Checking…")
        : _failed ? Sk.Tr("暂时无法检查，稍后自动重试","Unavailable, will retry later")
        : _last!=default ? Sk.Tr($"上次检查  {_last.ToLocalTime():MM/dd HH:mm}",$"Last checked  {_last.ToLocalTime():MM/dd HH:mm}")
        : Sk.Tr("每日检查一次，只提醒","Daily check, notification only");

    internal static void Start()
    {
        if(_normal || AppSettings.Simulation)return;
        _normal=true;
        Timer.Tick+=(_,_)=>Poll();
        if(File.Exists(Stamp))try
        {
            if(new FileInfo(Stamp).Length<=1024 && JsonSerializer.Deserialize<CheckResult>(File.ReadAllBytes(Stamp)) is {} old &&
                old.VerifiedTag && old.Checked.Kind==DateTimeKind.Utc && old.Checked<=DateTime.UtcNow)
            {
                _last=old.Checked;_failed=old.Failed;
                if(IsNewer(old.Version,Current,Build.Contains('-')))NewVersion=old.Version;
            }
        }
        catch(Exception e) when(e is JsonException or IOException or UnauthorizedAccessException){}
        Configure();
    }

    internal static void Configure()
    {
        if(!_normal)return;
        Timer.Stop();
        if(!AppSettings.CheckWindowsUpdates)_request?.Cancel();
        else {Timer.Start();Poll();}
        Changed?.Invoke();
    }

    internal static bool IsNewer(string? value,Version current,bool preview) =>
        value is {Length:>0 and <32} && Regex.IsMatch(value,@"\A(?:0|[1-9][0-9]{0,8})(?:\.(?:0|[1-9][0-9]{0,8})){2}\z") &&
        Version.TryParse(value,out var v) && (v>current || (preview && v==current));
    private static string? Field(JsonElement obj,string key) =>
        obj.TryGetProperty(key,out var v) && v.ValueKind==JsonValueKind.String ? v.GetString() : null;

    // Same contract as the windows branch sync. Other tags can also contain
    // Windows assets. An installer filename by itself is not a release.
    internal static string? FindLatest(string json,Version current,bool preview) =>
        ReadPage(json,current,preview,out _)?.ToString();

    private static Version? ReadPage(string json,Version current,bool preview,out int count)
    {
        using var doc=JsonDocument.Parse(json);
        count=doc.RootElement.GetArrayLength();
        Version? latest=null;
        foreach(var release in doc.RootElement.EnumerateArray())
        {
            if(release.ValueKind!=JsonValueKind.Object ||
                !release.TryGetProperty("draft",out var draft) || draft.ValueKind!=JsonValueKind.False ||
                !release.TryGetProperty("prerelease",out var pre) || pre.ValueKind!=JsonValueKind.False ||
                string.IsNullOrWhiteSpace(Field(release,"published_at")) ||
                Field(release,"tag_name") is not {Length:<48} tag || !tag.StartsWith(TagPrefix,StringComparison.Ordinal) ||
                !release.TryGetProperty("assets",out var assets) || assets.ValueKind!=JsonValueKind.Array)continue;
            var value=tag[TagPrefix.Length..];
            if(!IsNewer(value,current,preview))continue;
            var expected="Reverie-"+value+"-win-x64.exe";
            foreach(var file in assets.EnumerateArray())
            {
                if(file.ValueKind!=JsonValueKind.Object || Field(file,"name")!=expected || Field(file,"state")!="uploaded" ||
                    !file.TryGetProperty("size",out var size) || size.ValueKind!=JsonValueKind.Number ||
                    !size.TryGetInt64(out var bytes) || bytes<=0)continue;
                var version=Version.Parse(value);
                if(latest==null || version>latest)latest=version;
                break;
            }
        }
        return latest;
    }

    internal static async Task<string?> LatestAsync(HttpClient http,Version current,bool preview,CancellationToken token)
    {
        Version? best=null;
        // Poll supplies a single deadline for the complete feed, including
        // additional pages. Do not stop when only previews fill the first page.
        for(int page=1;;page++)
        {
            token.ThrowIfCancellationRequested();
            var json=await http.GetStringAsync($"{Api}?per_page={PageSize}&page={page}",token).ConfigureAwait(false);
            var next=ReadPage(json,current,preview,out int count);
            if(next!=null && (best==null || next>best))best=next;
            if(count<PageSize)return best?.ToString();
        }
    }
    private static async void Poll()
    {
        var now=DateTime.UtcNow;
        if(!AppSettings.CheckWindowsUpdates || _request!=null || (now>=_last && now-_last<TimeSpan.FromDays(1)))return;
        using var cancel=new CancellationTokenSource(TimeSpan.FromSeconds(10));
        _request=cancel;
        try
        {
            using var http=new HttpClient(new HttpClientHandler {UseCookies=false,AllowAutoRedirect=false}){MaxResponseContentBufferSize=1024*1024};
            http.DefaultRequestHeaders.UserAgent.ParseAdd("Reverie-Windows/"+Build);
            var next=await LatestAsync(http,Current,Build.Contains('-'),cancel.Token);
            if(!AppSettings.CheckWindowsUpdates || cancel.IsCancellationRequested)return;
            NewVersion=next;_failed=false;
        }
        catch(Exception e) when(e is OperationCanceledException or HttpRequestException or JsonException or InvalidOperationException or IOException)
        {
            _failed=true;
        }
        finally{_request=null;}
        if(!AppSettings.CheckWindowsUpdates)return;
        _last=now;
        try{File.WriteAllBytes(Stamp,JsonSerializer.SerializeToUtf8Bytes(new CheckResult(now,NewVersion,_failed,true)));}
        catch(Exception e) when(e is IOException or UnauthorizedAccessException){}
        Changed?.Invoke();
    }

    internal static void OpenReleases()
    {
        try{Process.Start(new ProcessStartInfo(Releases){UseShellExecute=true});}
        catch(Exception ex) when(ex is System.ComponentModel.Win32Exception or InvalidOperationException){}
    }
}
