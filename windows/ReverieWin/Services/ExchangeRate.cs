using System.Globalization;
using System.Net.Http;
using System.Xml.Linq;

namespace ReverieWin.Services;

internal static class ExchangeRate
{
    const string Daily = "https://www.ecb.europa.eu/stats/eurofxref/eurofxref-daily.xml";
    static readonly HttpClient Client = new() { Timeout=TimeSpan.FromSeconds(10), MaxResponseContentBufferSize=131072 };
    static DateTime next;
    static bool busy;

    internal static (DateTime Date, decimal Rate)? Parse(string xml, DateTime today)
    {
        try
        {
            var day = XDocument.Parse(xml).Descendants().Single(e=>e.Name.LocalName=="Cube" && e.Attribute("time")!=null);
            if (!DateTime.TryParseExact((string?)day.Attribute("time"), "yyyy-MM-dd", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var date) || date>today.Date || date<today.Date.AddDays(-10)) return null;
            decimal Get(string currency) => (decimal)day.Elements().Single(e=>(string?)e.Attribute("currency")==currency).Attribute("rate")!;
            decimal usd=Get("USD"), cny=Get("CNY");
            if (usd<=0 || cny<=0) return null;
            decimal rate=Math.Round(cny/usd,6);
            return rate is >1m and <30m ? (date,rate) : null;
        }
        catch (Exception e) when (e is System.Xml.XmlException or InvalidOperationException or FormatException or ArgumentException or OverflowException) { return null; }
    }

    // Called on the UI dispatcher. Never send provider data or credentials to the rate service.
    internal static async Task<bool> Update(bool force=false)
    {
        if (!AppSettings.AutoRate || busy || (!force && DateTime.UtcNow<next)) return false;
        busy=true;
        next=DateTime.UtcNow.AddMinutes(30);
        try
        {
            var quote=Parse(await Client.GetStringAsync(Daily),DateTime.Today);
            if (quote is not { } valid || !AppSettings.AutoRate || valid.Date<AppSettings.RateDate) return false;
            next=DateTime.UtcNow.AddHours(2);
            if (valid.Date==AppSettings.RateDate && valid.Rate==AppSettings.CachedRate) return false;
            AppSettings.CachedRate=valid.Rate;
            AppSettings.RateDate=valid.Date;
            AppSettings.Save();
            return true;
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException) { return false; }
        finally { busy=false; }
    }
}
