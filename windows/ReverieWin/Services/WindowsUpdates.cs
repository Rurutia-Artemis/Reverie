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
    private const string Api="https://api.github.com/repos/"+Repo+"/releases?per_page=30";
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
    private sealed record CheckResult(DateTime Checked,string? Version,bool Failed);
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
                old.Checked.Kind==DateTimeKind.Utc && old.Checked<=DateTime.UtcNow)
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
        value is {Length:>0 and <32} && Regex.IsMatch(value,@"\A[0-9]+\.[0-9]+\.[0-9]+\z") &&
        Version.TryParse(value,out var v) && (v>current || (preview && v==current));
    internal static string? FindLatest(string json,Version current,bool preview)
    {
        using var doc=JsonDocument.Parse(json);
        Version? latest=null;
        foreach(var release in doc.RootElement.EnumerateArray())
        {
            if(release.ValueKind!=JsonValueKind.Object ||
                !release.TryGetProperty("draft",out var draft) || draft.ValueKind!=JsonValueKind.False ||
                !release.TryGetProperty("prerelease",out var pre) || pre.ValueKind!=JsonValueKind.False ||
                !release.TryGetProperty("assets",out var assets) || assets.ValueKind!=JsonValueKind.Array)continue;
            foreach(var file in assets.EnumerateArray())
            {
                if(file.ValueKind!=JsonValueKind.Object || !file.TryGetProperty("name",out var name) ||
                    name.ValueKind!=JsonValueKind.String || name.GetString() is not { Length:<80 } text)continue;
                var match=Regex.Match(text,@"\AReverie-([0-9]+\.[0-9]+\.[0-9]+)-win-x64\.exe\z");
                if(!match.Success||!IsNewer(match.Groups[1].Value,current,preview))continue;
                var version=Version.Parse(match.Groups[1].Value);
                if(latest==null || version>latest)latest=version;
            }
        }
        return latest?.ToString();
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
            string json=await http.GetStringAsync(Api,cancel.Token);
            var next=FindLatest(json,Current,Build.Contains('-'));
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
        try{File.WriteAllBytes(Stamp,JsonSerializer.SerializeToUtf8Bytes(new CheckResult(now,NewVersion,_failed)));}
        catch(Exception e) when(e is IOException or UnauthorizedAccessException){}
        Changed?.Invoke();
    }

    internal static void OpenReleases()
    {
        try{Process.Start(new ProcessStartInfo(Releases){UseShellExecute=true});}
        catch(Exception ex) when(ex is System.ComponentModel.Win32Exception or InvalidOperationException){}
    }
}
