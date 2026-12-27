#if CALIBRATION
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ReverieWin.Services;

namespace ReverieWin;

public partial class MainWindow
{
    // Render detached WPF controls with local fixtures. Do not poll a player,
    // fetch artwork/lyrics or load an installed profile in this check.
    internal void CheckArtParity(string folder)
    {
        Directory.CreateDirectory(folder);
        AppSettings.Language = "zh";
        AppSettings.PageMode = "original";
        AppSettings.Ambient = new AmbientPlan { Enabled = false };
        AppSettings.YuanPerDollar = 0;
        AppSettings.Theme = _theme = "pink";
        ApplyTheme();
        var (sample, _) = StudioNumbers();
        var now = DateTime.Now;
        var items = (Dictionary<string,List<QuotaItem>>)typeof(QuotaStore).GetField("_items",
            BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(_quotaStore)!;
        items["claude"] = [QuotaItem.PercentItem("claude.weekly","claude","每周",40,10080,now.AddMinutes(3060)),
            QuotaItem.PercentItem("claude.row.fable","claude","Fable 每周",78,10080,now.AddMinutes(3060))];
        items["codex"] = [QuotaItem.PercentItem("codex.weekly","codex","每周",31,10080,now.AddMinutes(5230)),
            QuotaItem.BalanceItem("codex.credits","codex","Credits",61386,"余额")];
        items["antigravity"] = [QuotaItem.PercentItem("antigravity.fiveHour","antigravity","5 小时",18,300,now.AddMinutes(130)),
            QuotaItem.PercentItem("antigravity.weekly","antigravity","每周",46,10080,now.AddMinutes(4020))];
        AppSettings.QuotaSelected = ["claude.weekly","claude.row.fable","codex.weekly","codex.credits","antigravity.fiveHour","antigravity.weekly"];
        AppSettings.ClaudePlanLabel = AppSettings.AntigravityPlanLabel = "Ultra";
        AppSettings.CodexPlanLabel = "Pro";
        ApplyUsage(sample);

        void Render(int width, int height, int page, string name)
        {
            Width = width;
            Height = height;
            UpdateCanvasForWindow();
            SwitchPage(page);
            ApplySpend();
            UpdateClock();
            var size = new Size(width, height);
            StageView.Measure(size);
            StageView.Arrange(new Rect(size));
            StageView.UpdateLayout();
            if (page == 0) { UpdateProgress(); UpdateLyrics(_anchorPos); StageView.UpdateLayout(); }
            var image = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            image.Render(StageView);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(image));
            using var file = File.Create(Path.Combine(folder, name+".png"));
            encoder.Save(file);
            Check(file.Length > 8000 && _boardPage?.Role == (page switch {
                0 => BoardPageRole.music, 1 => BoardPageRole.quota, _ => BoardPageRole.cost }), "fixture "+name);
        }

        Render(1600,900,1,"reference-grid");
        AppSettings.Theme = _theme = "night";
        ApplyTheme();
        ApplyUsage(sample);
        Render(2304,528,1,"reference-usage");
        _studioFixture = _playing = true;
        _duration = TimeSpan.FromSeconds(246);
        _anchorPos = TimeSpan.FromSeconds(94);
        _anchorUtc = DateTime.UtcNow;
        _lyrics = StudioLyrics().Select((line,index)=>new LrcLine { Text=line.Tr, Time=index*40 }).ToList();
        TrackTitle.Text = "海边的第七个夏天";
        TrackArtist.Text = "林间 Lin Jian";
        AlbumText.Text = "Slow Tide";
        IdlePanel.Visibility = Visibility.Collapsed;
        InfoColumn.Visibility = CoverFrame.Visibility = CoverGlow.Visibility = Visibility.Visible;
        TrackTitle.Visibility = TrackArtist.Visibility = AlbumText.Visibility = Visibility.Visible;
        UpdateLyricRegion();
        PlayGlyph.Visibility = Visibility.Collapsed;
        PauseGlyph.Visibility = Visibility.Visible;
        var drawing = new DrawingVisual();
        using (var dc = drawing.RenderOpen()) dc.DrawImage(StudioCover(), new Rect(0,0,528,528));
        var art = new RenderTargetBitmap(528,528,96,96,PixelFormats.Pbgra32);
        art.Render(drawing);
        art.Freeze();
        UseCover(_coverSource = art);
        Render(2304,528,0,"reference-music");
        Check(!_boardVisible && _lyricIdx == 2 && TrackTitle.Text.Length > 0, "classic artwork, metadata and current line");
        _lyrics = StudioLyrics();
        _lyricIdx = 2;
        foreach (var (w,h) in new[] { (480,800), (720,720), (800,480), (1920,1080), (1080,1920), (1920,462) })
        {
            Render(w,h,0,$"{w}x{h}-music");
            if (!_boardVisible) continue;
            var engine = new MagneticGridEngine(_boardLayout!.Grid,_boardCanvas.Width,_boardCanvas.Height);
            var frame = engine.WidgetFrame(_boardPage!.Widgets.Single(x=>x.Kind==WidgetKind.musicControls),BdGlobalCover());
            var controls = Descendants(_boardLayer!).OfType<Border>()
                .Where(b=>b.Cursor==Cursors.Hand && b.CornerRadius.TopLeft > 0 && b.Width==b.Height).ToArray();
            frame.Inflate(1,1);
            Check(controls.Length >= 3 && controls.All(b=>b.ActualHeight >= 25 &&
                frame.Contains(b.TransformToAncestor(_boardLayer!).TransformBounds(new Rect(b.RenderSize)))),
                $"Transport buttons fit the {w}×{h} music tile");
        }
        _studioFixture = _playing = false;
        AppSettings.Theme = _theme = "light";
        ApplyTheme();
        ApplyUsage(sample);
        Render(2304,528,2,"reference-spend");
        Check(SpendTotal.Text == "52.2M" && SpendTotalLabel.Text.Contains("Token"), "classic totals use local tokens");
        AppSettings.Theme = _theme = "pink";
        ApplyTheme();
        foreach (string style in new[]{"ring","rank","trend"})
        {
            AppSettings.CostStyle = style;
            foreach (bool month in new[]{false,true})
            {
                _originalMonth = month;
                Render(1920,462,2,"tokens-" + style + (month ? "-month" : "-week"));
                var text = Descendants(_boardLayer!).OfType<TextBlock>().Select(t => t.Text).ToArray();
                Check(text.Any(t => t.Contains("Token")) && !text.Any(t => t.Contains('¥') || t.Contains('$') || t.Contains("估算")),
                    "No currency in the local token chart " + style + " month=" + month);
                Check(text.Any(t => t.Contains("GPT")) && text.Any(t => t.Contains("Claude")) &&
                    text.Any(t => t.Contains("Gemini")), "Three families in " + style);
            }
        }
        _originalMonth=false;
        AppSettings.CostStyle="ring";
        AppSettings.Theme = _theme = "light";
        ApplyTheme();
        AppSettings.Language = "en";
        if (sample.GptTokens.Models.Remove("其他",out decimal other)) sample.GptTokens.Models["Other"] = other;
        sample.ClaudeTokens.Models = Enumerable.Range(1,4).ToDictionary(i=>"Demonstration-model-with-a-long-name-"+i, i=>103407000m*i);
        sample.ClaudeTokens.WeekCost = sample.ClaudeTokens.Models.Values.Sum();
        ApplyUsage(sample);
        Render(720,1280,2,"portrait-spend-en");
        var labels = Descendants(_boardLayer!).OfType<TextBlock>().ToList();
        var rows = labels.Where(t=>t.Text.StartsWith("Demonstration-model")).ToList();
        Check(rows.Count == 4 && rows.All(t=>t.ActualHeight <= 2*t.LineHeight+1), "Long model names fit two lines");
        Check(labels.Any(t=>t.Text=="Today" && t.Parent is Canvas &&
            t.TranslatePoint(new Point(0,t.ActualHeight),_boardLayer!).Y <= _boardCanvas.Height), "Spend chart visible after four long rows");
        Render(1280,720,2,"landscape-spend-en");
        Render(2304,528,2,"classic-spend-en");
        Check((string)SpendMonth.Content == "Month" && !SpendDate.Text.Contains('月'), "Classic dates match English settings");
        Check(!_remoteSettings.IsValueCreated && RemoteBridge is null, "art fixtures leave pairing data closed");
        Console.WriteLine($"PASS {_checks} detached art checks");
    }
}
#endif
