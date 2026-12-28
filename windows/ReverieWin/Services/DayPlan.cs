using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Text.Json;

namespace ReverieWin.Services;

// Personal content and executable names always stay in settings.json, never in a layout code.
internal sealed class DayPlan
{
    internal const string Key="@daily";
    public string Event {get;set;}="";
    public DateTime? Date {get;set;}
    public string[] Tasks {get;set;}=[];
    public string[] Photos {get;set;}=[];
    public string City {get;set;}="";
    public int FocusMinutes {get;set;}=25;
    public int IdleMinutes {get;set;}
    public bool Night {get;set;}
    public bool Pets {get;set;}
    public bool AvoidPet {get;set;}
    public bool InspectPetLayer {get;set;}
    public string QuietApp {get;set;}="";
    public string App {get;set;}="";
    public string Target {get;set;}=Key;
    public bool Quiet {get;set;}

    internal DayPlan Clean()
    {
        var p=(DayPlan)MemberwiseClone();
        static string Trim(string? s,int max=42)=>new((s??"").Trim().Where(c=>!char.IsControl(c)).Take(max).ToArray());
        p.City=Trim(City,64);
        p.Event=Trim(Event);
        p.Tasks=(Tasks??[]).Select(t=>Trim(t)).Where(t=>t.Length>0).Take(6).ToArray();
        p.Photos=(Photos??[]).Where(AmbientPlan.LocalPath).Where(x=>Path.GetExtension(x).ToLowerInvariant()
            is ".jpg" or ".jpeg" or ".png" or ".bmp").Distinct(StringComparer.OrdinalIgnoreCase).Take(120).ToArray();
        p.FocusMinutes=Math.Clamp(FocusMinutes,1,120);
        p.IdleMinutes=Math.Clamp(IdleMinutes,0,120);
        p.App=Trim(App,96);
        p.QuietApp=Trim(QuietApp,96);
        p.Target=Trim(Target,160);
        return p;
    }

    internal static BoardPage Page(BoardProfile profile)
    {
        var day=AppSettings.Daily;
        var extra=day.Photos.Length>0 ? WidgetKind.photos : day.Tasks.Length>0 ? WidgetKind.tasks : WidgetKind.network;
        var info=day.City.Length>0 ? WidgetKind.weather : day.Date!=null ? WidgetKind.countdown : WidgetKind.calendar;
        WidgetKind[] list=[WidgetKind.clock,info,WidgetKind.focusTimer,WidgetKind.performance,extra];
        var page=new BoardPage{Id=Key,Source="shared",Role=BoardPageRole.mixed};
        (int X,int Y,int W,int H)[] positions=profile switch
        {
            BoardProfile.ultrawide=>[(0,0,3,2),(3,0,3,2),(6,0,4,2),(10,0,4,2),(14,0,3,2)],
            BoardProfile.landscape=>[(0,0,2,2),(2,0,2,2),(4,0,2,2),(0,2,3,2),(3,2,3,2)],
            BoardProfile.square=>[(0,0,2,1),(2,0,2,1),(0,1,4,1),(0,2,2,2),(2,2,2,2)],
            _=>[(0,0,2,1),(0,1,2,1),(0,2,2,1),(0,3,2,1),(0,4,2,1)]
        };
        for(int i=0;i<list.Length;i++)
        {
            var s=positions[i];
            page.Widgets.Add(BoardLayout.Widget(list[i],s.X,s.Y,s.W,s.H));
        }
        return page;
    }

    internal static string Holiday(DateTime day)=> (day.Month,day.Day) switch {
        (1,1)=>Sk.Tr("元旦","New Year"),(2,14)=>Sk.Tr("情人节","Valentine’s Day"),
        (5,1)=>Sk.Tr("劳动节","May Day"),(6,1)=>Sk.Tr("儿童节","Children’s Day"),
        (10,1)=>Sk.Tr("国庆节","National Day"),(12,25)=>Sk.Tr("圣诞节","Christmas"),_=>""};
}

// Elapsed time is independent of whether the widget is visible. No global timer or alarm.
internal sealed class FocusSession
{
    private TimeSpan _remaining;
    private long? _start;
    internal bool Running=>_start!=null;
    internal bool Started{get;private set;}
    internal TimeSpan Remaining(int minutes,long now)
    {
        if (!Started)return TimeSpan.FromMinutes(minutes);
        var result=_remaining-(_start is long since ? TimeSpan.FromMilliseconds(Math.Max(0,now-since)) : TimeSpan.Zero);
        if(result>TimeSpan.Zero)return result;
        _start=null;_remaining=TimeSpan.Zero;return TimeSpan.Zero;
    }
    internal void Toggle(int minutes,long now)
    {
        _remaining=Remaining(minutes,now);
        if(_remaining==TimeSpan.Zero) _remaining=TimeSpan.FromMinutes(minutes);
        _start=Running?null:now;
        Started=true;
    }
    internal void Reset(){_start=null;Started=false;}
}

// Only a configured city, never automatic geolocation. One visible widget starts
// the request. Multiple widgets share the same result, including the retry timer.
internal static class DayWeather
{
    internal sealed record Forecast(string Place,double Celsius,double[] Highs,DateTime Read,
        double? Feels=null,double? Humidity=null,double? Rain=null,double[]? Lows=null,int? Code=null, DateTime? FirstDay=null);
    private static readonly HttpClient Http=new(){Timeout=TimeSpan.FromSeconds(8),MaxResponseContentBufferSize=128*1024};
    private static string _city="";
    private static DateTime _retry;
    private static Forecast? _last;
    private static CancellationTokenSource? _request;
    internal static void Clear()
    {
        _request?.Cancel();_request=null;
        _city="";_last=null;_retry=DateTime.MinValue;
    }
    internal static (Forecast? Data,bool Loading) Read(string city)
    {
        if(AppSettings.OfflineDemo || city.Length==0)return (null,false);
        if(city!=_city) { Clear();_city=city; }
        if(_request==null && DateTime.UtcNow>=_retry)
        {
            _request=new CancellationTokenSource();
            _=Refresh(city,_request);
        }
        return (_last,_request!=null);
    }
    internal static Forecast Parse(string place,string json)
    {
        using var doc=JsonDocument.Parse(json);
        var root=doc.RootElement;
        double value=root.GetProperty("current").GetProperty("temperature_2m").GetDouble();
        var current=root.GetProperty("current");
        var daily=root.GetProperty("daily");
        static double? Number(JsonElement el,double min,double max) =>
            el.ValueKind==JsonValueKind.Number && el.TryGetDouble(out var n) && n>=min && n<=max ? n : null;
        double? Now(string field,double min=0,double max=100) =>
            current.TryGetProperty(field,out var v) ? Number(v,min,max) : null;
        var highs=daily.GetProperty("temperature_2m_max").EnumerateArray().Take(5)
            .Select(x=>Number(x,-120,75) ?? throw new InvalidDataException()).ToArray();
        if(highs.Length<3 || !double.IsFinite(value) || value is < -120 or > 75)throw new InvalidDataException();
        var lows=daily.TryGetProperty("temperature_2m_min",out var lo) && lo.ValueKind==JsonValueKind.Array
            ? lo.EnumerateArray().Take(highs.Length).Select(x=>Number(x,-120,75)??double.NaN).ToArray() : [];
        double? rain=daily.TryGetProperty("precipitation_probability_max",out var r) && r.ValueKind==JsonValueKind.Array
            && r.GetArrayLength()>0 ? Number(r[0],0,100) : null;
        DateTime? first=daily.TryGetProperty("time",out var dates) && dates.ValueKind==JsonValueKind.Array &&
            dates.GetArrayLength()>0 && dates[0].ValueKind==JsonValueKind.String &&
            DateTime.TryParseExact(dates[0].GetString(),"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out var date)
            ? date : null;
        return new Forecast(place,value,highs,DateTime.Now,Now("apparent_temperature",-150,100),
            Now("relative_humidity_2m"),rain,lows,(int?)Now("weather_code",0,99),first);
    }
    private static async Task Refresh(string city,CancellationTokenSource request)
    {
        try
        {
            using var location=JsonDocument.Parse(await Http.GetStringAsync(
                "https://geocoding-api.open-meteo.com/v1/search?count=1&language="+Sk.Tr("zh","en")+"&name="+Uri.EscapeDataString(city),request.Token));
            var match=location.RootElement.GetProperty("results")[0];
            double lat=match.GetProperty("latitude").GetDouble(),lon=match.GetProperty("longitude").GetDouble();
            string place=match.GetProperty("name").GetString()??city;
            string uri=FormattableString.Invariant($"https://api.open-meteo.com/v1/forecast?latitude={lat}&longitude={lon}&current=temperature_2m,apparent_temperature,relative_humidity_2m,weather_code&daily=temperature_2m_max,temperature_2m_min,precipitation_probability_max&forecast_days=5&timezone=auto");
            var next=Parse(place,await Http.GetStringAsync(uri,request.Token));
            if(request==_request) { _last=next;_retry=DateTime.UtcNow.AddMinutes(30); }
        }
        catch(Exception ex) when(ex is HttpRequestException or OperationCanceledException or JsonException or InvalidOperationException or KeyNotFoundException or IndexOutOfRangeException or InvalidDataException or FormatException or IOException)
        {
            if(request==_request)_retry=DateTime.UtcNow.AddMinutes(5);
        }
        finally {if(request==_request)_request=null;request.Dispose();}
    }
}
