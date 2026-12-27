using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows.Media.Imaging;

namespace ReverieWin.Services;

internal sealed record WorkshopEntry(string Id,string Title,string Preview,string Type);
internal sealed record WorkshopPage(List<WorkshopEntry> Entries,int Pages);

// Read public Steam pages only. Private lists, subscriptions and downloads stay in Steam.
internal static class Workshop
{
    private const string Community="https://steamcommunity.com/";
    private const string Favourites="myworkshopfiles/?appid=431960&browsesort=myfavorites&browsefilter=myfavorites";
    internal const string MyFavorites=Community+"my/"+Favourites;
    private static readonly HttpClient Client=new(new HttpClientHandler
    {
        AllowAutoRedirect=false,UseCookies=false,AutomaticDecompression=DecompressionMethods.All,
        MaxConnectionsPerServer=5
    }) {Timeout=TimeSpan.FromSeconds(18),MaxResponseContentBufferSize=4*1024*1024};

    internal static bool IsId(string? s)=>s is {Length:>0 and <=20} && s.All(char.IsAsciiDigit) &&
        ulong.TryParse(s,out var n) && n>0;
    private static bool SteamUri(string input,out Uri uri) =>
        Uri.TryCreate(input,UriKind.Absolute,out uri!) && uri.Scheme=="https" && uri.Host=="steamcommunity.com"
        && uri.UserInfo=="" && uri.IsDefaultPort;
    internal static string? ItemId(string input)
    {
        if(IsId(input))return input;
        if(!SteamUri(input,out var uri) || uri.AbsolutePath.TrimEnd('/') is not
            ("/sharedfiles/filedetails" or "/workshop/filedetails"))return null;
        return uri.Query.TrimStart('?').Split('&').FirstOrDefault(p=>p.StartsWith("id=") && IsId(p[3..]))?[3..];
    }
    internal static string ItemLink(string id)=>IsId(id)?Community+"sharedfiles/filedetails/?id="+id:
        throw new ArgumentException(nameof(id));
    internal static string? Profile(string input)
    {
        if(input.Length==17 && IsId(input))return "profiles/"+input;
        if(!SteamUri(input,out var uri))return null;
        var part=uri.AbsolutePath.Split('/',StringSplitOptions.RemoveEmptyEntries);
        if(part.Length<2)return null;
        if(part[0]=="profiles" && part[1].Length==17 && IsId(part[1]) ||
           part[0]=="id" && part[1].Length is >0 and <=64 && part[1].All(c=>char.IsAsciiLetterOrDigit(c)||c is '-' or '_'))
            return part[0]+"/"+part[1];
        return null;
    }
    internal static string? Browse(string input,int page,bool favorites,bool chinese)
    {
        var suffix="&p="+Math.Clamp(page,1,10000)+"&l="+(chinese?"schinese":"english");
        if(favorites)return Profile(input) is {} path?Community+path+"/"+Favourites+suffix:null;
        return Community+"workshop/browse/?appid=431960&section=readytouseitems&browsesort="+
            (input.Length==0?"trend":"textsearch")+"&searchtext="+Uri.EscapeDataString(input)+suffix;
    }

    internal static async Task<WorkshopPage> FetchAsync(string input,int page,bool favorites,bool chinese,CancellationToken token)
    {
        string url=Browse(input,page,favorites,chinese)??throw new ArgumentException(nameof(input));
        using var response=await Client.GetAsync(url,token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var html=await response.Content.ReadAsStringAsync(token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        return favorites?ParseFavorites(html,page):ParseBrowse(html);
    }

    private static string Text(JsonElement e,string name)=>e.TryGetProperty(name,out var v)?v.ToString():"";
    private static string Label(string title,string id)
    {
        var clean=new string(title.Where(c=>!char.IsControl(c)).Take(200).ToArray()).Trim();
        return clean.Length==0?id:clean;
    }
    internal static WorkshopPage ParseBrowse(string html)
    {
        // Only decode the server-rendered data block, never execute page scripts.
        var tag=html.IndexOf("id=\"valve-ssr-data\"",StringComparison.Ordinal);
        var start=tag<0?-1:html.IndexOf('>',tag);
        var end=start<0?-1:html.IndexOf("</script>",start,StringComparison.Ordinal);
        if(end<=start)throw new InvalidDataException();
        using var root=JsonDocument.Parse(html.AsMemory(start+1,end-start-1));
        var data=root.RootElement.GetProperty("renderContext").GetProperty("queryData");
        using var payload=JsonDocument.Parse(data.ValueKind==JsonValueKind.String?data.GetString()!:data.GetRawText());
        foreach(var query in payload.RootElement.GetProperty("queries").EnumerateArray())
        {
            if(!query.TryGetProperty("state",out var state) || !state.TryGetProperty("data",out var result) ||
                result.ValueKind!=JsonValueKind.Object || !result.TryGetProperty("results",out var rows) ||
                rows.ValueKind!=JsonValueKind.Array || !result.TryGetProperty("total_pages",out var count))continue;
            var entries=new List<WorkshopEntry>();
            foreach(var row in rows.EnumerateArray().Take(100))
            {
                var id=Text(row,"publishedfileid");
                if(Text(row,"consumer_appid")!="431960" || !IsId(id) || entries.Any(x=>x.Id==id) ||
                    row.TryGetProperty("banned",out var banned) && banned.ValueKind==JsonValueKind.True)continue;
                var type="";
                if(row.TryGetProperty("tags",out var tags) && tags.ValueKind==JsonValueKind.Array)
                    type=tags.EnumerateArray().Select(x=>Text(x,"tag").ToLowerInvariant())
                        .FirstOrDefault(x=>x is "scene" or "video" or "web" or "application" or "preset")??"";
                entries.Add(new(id,Label(Text(row,"title"),id),Text(row,"preview_url"),type));
            }
            return new(entries,Math.Clamp(count.GetInt32(),1,10000));
        }
        throw new InvalidDataException();
    }

    internal static WorkshopPage ParseFavorites(string html,int page)
    {
        var entries=new List<WorkshopEntry>();
        const string mark="data-publishedfileid=\"";
        for(int pos=0;entries.Count<100;)
        {
            int index=html.IndexOf(mark,pos,StringComparison.Ordinal);
            if(index<0)break;
            pos=index+mark.Length;
            int to=html.IndexOf('"',pos);
            if(to<pos || to-pos>20)continue;
            var id=html[pos..to];
            int left=html.LastIndexOf("<a ",index,StringComparison.Ordinal);
            int right=html.IndexOf('>',pos);
            if(!IsId(id) || entries.Any(x=>x.Id==id) || left<0 || right<=left || right-left>1500 ||
               !html.AsSpan(left,right-left).Contains("data-appid=\"431960\"",StringComparison.Ordinal))continue;
            var next=html.IndexOf(mark,pos,StringComparison.Ordinal);
            var card=html.Substring(right,Math.Min(16000,(next<0?html.Length:next)-right));
            string Field(string pattern)=>WebUtility.HtmlDecode(Regex.Match(card,pattern,RegexOptions.CultureInvariant,
                TimeSpan.FromMilliseconds(100)).Groups[1].Value);
            var title=Field("class=\"workshopItemTitle[^\"]*\"[^>]*>([^<]*)");
            var preview=Field("class=\"workshopItemPreviewImage[^\"]*\"[^>]*src=\"([^\"]+)\"");
            entries.Add(new(id,Label(title,id),preview,""));
        }
        if(entries.Count==0 && !html.Contains("workshopBrowseItems"))throw new InvalidDataException();
        bool more=entries.Count>0 && Regex.IsMatch(html,"[?&](?:amp;)?p="+(page+1)+"(?:&|\"|')",
            RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(200));
        return new(entries,page+(more?1:0));
    }

    internal static bool TrustedImage(string source)=>Uri.TryCreate(source,UriKind.Absolute,out var uri)
        && uri.Scheme=="https" && uri.UserInfo=="" && uri.IsDefaultPort && uri.AbsolutePath.StartsWith("/ugc/")
        && uri.Host is "images.steamusercontent.com" or "steamuserimages-a.akamaihd.net";

    // Steam often serves a full animated GIF even for tiny covers. Keep a few
    // complete frames so a fade from black doesn't leave an empty thumbnail.
    internal static int FrameEnd(ReadOnlySpan<byte> data,int limit=1)
    {
        if(data.Length<13 || !(data.StartsWith("GIF89a"u8) || data.StartsWith("GIF87a"u8)))return 0;
        static int Palette(byte flags)=>(flags&128)==0?0:3*(2<<(flags&7));
        int offset=13+Palette(data[10]);
        int complete=0;
        while(offset<data.Length)
        {
            byte block=data[offset++];
            if(block==0x21)offset++; // extension label
            else if(block==0x2c && offset+9<=data.Length)
                offset+=9+Palette(data[offset+8])+1; // image descriptor, local palette, LZW code size
            else break;
            while(offset<data.Length && data[offset]!=0)offset+=1+data[offset];
            if(offset>=data.Length)break;
            offset++;
            if(block==0x2c)
            {
                complete=offset;
                if(--limit==0)break;
            }
        }
        return complete;
    }

    private static async Task<byte[]> PreviewBytes(string url,CancellationToken token)
    {
        using var request=new HttpRequestMessage(HttpMethod.Get,url);
        request.Headers.Range=new System.Net.Http.Headers.RangeHeaderValue(0,65535);
        using var result=await Client.SendAsync(request,token).ConfigureAwait(false);
        if(result.IsSuccessStatusCode)
        {
            var bytes=await result.Content.ReadAsByteArrayAsync(token).ConfigureAwait(false);
            if(result.StatusCode!=HttpStatusCode.PartialContent ||
                result.Content.Headers.ContentRange?.Length==bytes.Length)return bytes;
            int end=FrameEnd(bytes,4);
            if(end>0)
            {
                Array.Resize(ref bytes,end+1);
                bytes[end]=0x3b;
                return bytes;
            }
        }
        else if(result.StatusCode!=HttpStatusCode.RequestedRangeNotSatisfiable)result.EnsureSuccessStatusCode();
        return await Client.GetByteArrayAsync(url,token).ConfigureAwait(false);
    }

    private static readonly SemaphoreSlim Decoders=new(4);
    private static bool FlatFrame(BitmapSource source)
    {
        var gray=new FormatConvertedBitmap(source,System.Windows.Media.PixelFormats.Gray8,null,0);
        var pixels=new byte[gray.PixelWidth*gray.PixelHeight];
        gray.CopyPixels(pixels,gray.PixelWidth,0);
        return pixels.Max()-pixels.Min()<8;
    }
    internal static async Task<BitmapSource?> Thumbnail(string source,bool local,CancellationToken token)
    {
        if(source.Length==0)return null;
        await Decoders.WaitAsync(token).ConfigureAwait(false);
        try
        {
            byte[] bytes;
            if(local)
            {
                if(!WallpaperEngine.LocalFile(source))return null;
                using var file=new FileStream(source,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
                if(file.Length is 0 or >16777216)return null;
                bytes=new byte[(int)file.Length];
                await file.ReadExactlyAsync(bytes,token).ConfigureAwait(false);
            }
            else
            {
                if(!TrustedImage(source))return null;
                var url=new Uri(source).GetLeftPart(UriPartial.Path)+"?imw=480&imh=270&ima=fit&impolicy=Letterbox";
                bytes=await PreviewBytes(url,token).ConfigureAwait(false);
            }
            token.ThrowIfCancellationRequested();
            using var stream=new MemoryStream(bytes,false);
            var frame=BitmapFrame.Create(stream,BitmapCreateOptions.DelayCreation,BitmapCacheOption.None);
            if(frame.PixelWidth is <=0 or >16384 || frame.PixelHeight is <=0 or >16384 ||
                (long)frame.PixelWidth*frame.PixelHeight>48000000)return null;
            if(frame.PixelWidth<=640 && frame.PixelHeight<=640 && frame.Decoder is GifBitmapDecoder gif &&
                gif.Frames.Count>1 && FlatFrame(frame))
            {
                foreach(var candidate in gif.Frames.Skip(1).Take(3))
                {
                    // Never use a partial update rectangle as the whole cover.
                    if(candidate.PixelWidth!=frame.PixelWidth || candidate.PixelHeight!=frame.PixelHeight ||
                        FlatFrame(candidate))continue;
                    var copy=new System.Windows.Media.Imaging.WriteableBitmap(candidate);
                    copy.Freeze();
                    return copy;
                }
            }
            stream.Position=0;
            var image=new BitmapImage();
            image.BeginInit();
            image.CacheOption=BitmapCacheOption.OnLoad;
            image.StreamSource=stream;
            if(frame.PixelHeight>frame.PixelWidth)image.DecodePixelHeight=Math.Min(480,frame.PixelHeight);
            else image.DecodePixelWidth=Math.Min(480,frame.PixelWidth);
            image.EndInit();
            image.Freeze();
            return image;
        }
        finally {Decoders.Release();}
    }
}
