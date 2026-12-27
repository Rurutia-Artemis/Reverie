#if CALIBRATION
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ReverieWin.Services;

namespace ReverieWin;

internal static class AlbumArtChecks
{
    private sealed class Pictures(Func<Uri, byte[]> get) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) =>
            Task.FromResult(new HttpResponseMessage { Content = new ByteArrayContent(get(request.RequestUri!)) });
    }

    private static byte[] Picture(int side)
    {
        var bmp = BitmapSource.Create(side, side, 96, 96, PixelFormats.Gray8, null, new byte[side*side], side);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bmp));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }

    internal static async Task Run()
    {
        var dir = AppSettings.FolderPath;
        if (!Path.GetFileName(dir).StartsWith("check-") || Directory.Exists(dir)) throw new InvalidOperationException();
        var count = 0;
        void Check(bool ok, string description)
        {
            if (!ok) throw new InvalidOperationException(description);
            count++;
        }
        const string title = "Track（Live）", artist = "Artist";
        var result = JsonSerializer.Deserialize<JsonElement>("""
          [{"name":"Other","ar":[{"name":"Artist"}],"al":{"picUrl":"https://p1.music.126.net/other.jpg"}},
           {"name":"Track(Live)","ar":[{"name":"Artist B"}],"al":{"picUrl":"https://p1.music.126.net/another.jpg"}},
           {"name":"Track(Live)","ar":[{"name":"Artist"}],"al":{"name":"Test","picUrl":"http://p2.music.126.net/one.jpg?param=108y108"}},
           {"name":"Track(Live)","artists":[{"name":"Artist"}],"album":{"name":"New","picUrl":"https://p2.music.126.net/two.jpg"}}]
          """);
        Check(AlbumArt.Match(result,title,artist,"Test")?.AbsoluteUri == "https://p2.music.126.net/one.jpg","Normalize title, HTTPS and size");
        Check(AlbumArt.Match(result,title,artist,"New")?.AbsolutePath == "/two.jpg","Prefer the correct release");
        Check(AlbumArt.Match(result,title,"Art","") == null && AlbumArt.Match(result,"No","Artist","") == null,"Reject unrelated first result");
        var small = Picture(108);
        var large = Picture(800);
        Check(AlbumArt.Decode(Picture(2048)) is { IsFrozen:true, PixelWidth:1024, PixelHeight:1024 },
            "Cap oversized embedded artwork before it reaches the panel");
        var requests = new List<Uri>();
        using var client = new HttpClient(new Pictures(uri =>
        {
            requests.Add(uri);
            return requests.Count == 1 ? small : large;
        }));
        int lookups = 0;
        Task<JsonElement> Search(string t,string a) { lookups++; return Task.FromResult(result); }
        var service = new AlbumArt(client,dir,Search);
        try
        {
            var cover = await service.GetAsync(title,artist,"Test",default);
            Check(cover is { IsFrozen:true, PixelWidth:800 } && requests.Count == 2 &&
                requests[0].Query == "?param=800y800" && requests[1].Query == "", "Upgrade small derivative to full artwork");
            var afterRestart = new AlbumArt(client,dir,Search);
            Check(AlbumArt.Side(await afterRestart.GetAsync(title,artist,"Test",default)) == 800 &&
                requests.Count == 2 && lookups == 1, "Replay without network");
            var file = Directory.GetFiles(dir,"*.art").Single();
            File.WriteAllBytes(file,[0,1,2]);
            Check(AlbumArt.Side(await service.GetAsync(title,artist,"Test",default)) == 800 && requests.Count == 3,
                "Recover from broken cache");
            File.WriteAllBytes(file,small);
            Check(AlbumArt.Side(await service.GetAsync(title,artist,"Test",default)) == 800 && requests.Count == 4,
                "Do not pin thumbnails");
            File.SetLastWriteTimeUtc(file,DateTime.UtcNow.AddDays(-15));
            var noResults = new AlbumArt(client,dir,(_,_)=>Task.FromResult(default(JsonElement)));
            Check(AlbumArt.Side(await noResults.GetAsync(title,artist,"Test",default))==800 && requests.Count==4,
                "Keep an old HD cover when fresh artwork cannot be resolved");
            Check(AlbumArt.Side(await service.GetAsync(title,artist,"Test",default))==800 && requests.Count==5 &&
                File.GetLastWriteTimeUtc(file)>DateTime.UtcNow.AddMinutes(-1), "Refresh stale artwork when available");
            Check(AlbumArt.Side(await service.GetAsync(title,artist,"New",default)) == 800 &&
                requests.Last().AbsolutePath == "/two.jpg", "Separate album cache");
            int tries=0;
            var unstable = new AlbumArt(client,dir,(_,_) => ++tries == 1 ?
                Task.FromException<JsonElement>(new HttpRequestException()) : Task.FromResult(result));
            Check(AlbumArt.Side(await unstable.GetAsync(title,artist,"Other",default)) == 800 && tries == 2,
                "Transient lookup retries");
            using var stop = new CancellationTokenSource();
            var pending = new TaskCompletionSource<JsonElement>();
            var delayed = new AlbumArt(client,dir,(_,_) => pending.Task);
            var job = delayed.GetAsync(title,artist,"Cancelled", stop.Token);
            int previous = requests.Count;
            stop.Cancel();
            pending.TrySetResult(result);
            try { await job; Check(false, "Request must cancel"); }
            catch(OperationCanceledException) { Check(previous == requests.Count,"Cancelled song never downloads"); }
            Console.WriteLine($"Artwork checks passed: {count}");
        }
        finally
        {
            if (Directory.Exists(dir))
                foreach(var file in Directory.EnumerateFiles(dir,"*.art")) File.Delete(file);
        }
    }
}
#endif
