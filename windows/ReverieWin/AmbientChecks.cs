#if CALIBRATION
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ReverieWin.Services;

namespace ReverieWin;

public partial class MainWindow
{
    internal void CheckAmbient(string folder)
    {
        const string wall = AmbientPlan.Wall, music = AmbientPlan.Music, clock = AmbientPlan.Clock;
        var previous = (AppSettings.Ambient, AppSettings.BoardLayout, AppSettings.GlowStrength);
        // Exercise the atomic writer without reloading credentials or global preferences.
        var file = Path.Combine(folder, $"ambient-{Guid.NewGuid():N}.json");
        try
        {
            // A synthetic media path remains local even if the output folder is a share.
            var local = @"C:\AmbientFixture\" + Path.GetFileNameWithoutExtension(file) + ".mp4";
            var draft = new AmbientPlan
            {
                Enabled = true, Source = "local", FileName = local, Style = "tile", Focus = .37,
                MusicFirst = false, Windowed = true, Order = [wall, music, " ", music, clock, wall],
                Seconds = new() { [wall] = 1, [music] = 27, [clock] = 600 }
            };
            var plan = draft.Normalized();
            Check(plan.HasWallpaperAudio && !new AmbientPlan().HasWallpaperAudio &&
                !new AmbientPlan{Source="local",FileName=@"C:\AmbientFixture\still.jpg"}.HasWallpaperAudio,
                "show sound controls for videos, hide for pictures and built-ins");
            string title="ReveriePanel-"+Guid.NewGuid().ToString("N");
            Check(WallpaperEngine.MuteCommand(title)==
                $"-control applyProperties -location \"{title}\" -properties RAW~({{\"volume\":0}})~END",
                "only target the panel pop-out, with literal engine JSON");
            foreach(string wrong in new[]{"","DISPLAY1","Wallpaper Pop-out",title+"\" -monitor 0"})
            {
                bool refused=false;
                try { WallpaperEngine.MuteCommand(wrong); } catch(ArgumentException) { refused=true; }
                Check(refused,"reject non-panel mute target");
            }
            Check(plan.Order.SequenceEqual([wall, music, clock]) && draft.Order.Count == 6 &&
                draft.Seconds[wall] == 1, "ambient de-duplicates without mutating draft");
            Check(plan.Stay(wall) == 5 && plan.Stay(music) == 27 && plan.Stay(clock) == 300,
                "ambient bounded dwell times");
            Check(new AmbientPlan { Order = [], Focus = double.NaN }.Normalized() is { Order: [clock], Focus: .5 },
                "ambient empty schedule and invalid focus");
            Check(new AmbientPlan { Source = "local", FileName = @"\\server\share\image.png" }.Normalized()
                is { Source: "lake", FileName: "" }, "ambient rejects remote files without opening them");
            Check(new AmbientPlan { Enabled = true, Source = "engine", FileName = local }.Normalized()
                is { Source:"engine", EngineVideo:true, EngineScene:false, Style:"behind", LocalFile: not null },
                "Engine video keeps its origin and supports backgrounds");
            Check(new AmbientPlan { Enabled = true, Source = "engine", FileName = @"C:\AmbientFixture\scene.pkg" }.Normalized()
                is { EngineScene:true, Style:"classic", LocalFile:null }, "only scenes need the Engine display layer");

            var video = new AmbientPlan
            {
                Source="engine", FileName=local, Enabled=true, IncludeUsage=true,
                Order=[wall,music,clock,"dsh-meter","coo-ledger","original-quota","original-cost"],
                Seconds=new(){[wall]=24,[clock]=11}
            };
            video.SelectWallpaper(WallpaperPages.Wall);
            Check(video.Order is [wall,music,"dsh-meter","coo-ledger","original-quota","original-cost"] &&
                video.Stay(wall)==24 && video.Stay(clock)==11 && video.MusicFirst && video.Auto,
                "wallpaper only keeps timing, music and ledger pages");
            var pages=video.Resolve(new BoardSettings().EditLayout(BoardProfile.ultrawide),BoardProfile.ultrawide);
            int at=0;
            for(int i=0;i<pages.Count*3;i++)
            {
                at=AmbientPlan.Advance(pages,at,i%2==0);
                Check(pages[at].Id!=clock,"clock cannot reappear during playback or idle rotation");
            }
            video.SelectWallpaper(WallpaperPages.Clock);
            Check(video.Order is [clock,music,"dsh-meter","coo-ledger","original-quota","original-cost"] &&
                video.Stay(clock)==11,"clock replaces just the wallpaper slot");
            video.Order=[music,"dsh-meter"];
            Check(video.WallpaperSelection==WallpaperPages.None,"no ambient pages is a valid custom choice");
            video.SelectWallpaper(WallpaperPages.Wall);
            Check(video.Order is [wall,music,"dsh-meter"],"explicitly add back the missing wallpaper");
            video.FileName=@"C:\AmbientFixture\scene.pkg";
            video.SelectWallpaper(WallpaperPages.Clock);
            Check(video.WallpaperSelection==WallpaperPages.Clock && video.Normalized().ClockOverWallpaper,
                "live scene supports a clock without a duplicate wallpaper page");

            AppSettings.WriteSettings(file, JsonSerializer.SerializeToUtf8Bytes(draft));
            plan = JsonSerializer.Deserialize<AmbientPlan>(File.ReadAllBytes(file))!.Normalized();
            Check(plan.Enabled && plan.Windowed && !plan.MusicFirst && plan.Auto && plan.Style == "tile" &&
                plan.Focus == .37 && plan.LocalFile == local && plan.Order.SequenceEqual([wall, music, clock]) &&
                plan.Stay(music) == 27, "isolated local ambient schedule round trip");
            AppSettings.Ambient = plan;
            Check(!AppSettings.UsageEnabled, "ordinary setup disables usage services");

            foreach (var profile in Enum.GetValues<BoardProfile>())
            {
                var board = new BoardSettings();
                var original = WindowsPages.DefaultLayout(BoardPreset.auto, profile);
                var ownMusic = original.Pages.First(p => p.Role == BoardPageRole.music);
                ownMusic.Widgets[0].Config.CustomTitle = "保留自定义音乐";
                board.Save(original, profile);
                var code = board.Code()!;
                AppSettings.BoardLayout = code;
                Check(BoardDocument.Restore()?.Same(board) == true, "restore custom board " + profile);
                var usage = original.Pages.Where(AmbientPlan.IsUsage).Select(p => p.Id).ToArray();
                plan.Order = [wall, music, .. usage, "deleted-page", clock];
                var ordinary = board.DisplayLayout(profile).Pages;
                Check(ordinary.Select(AmbientPlan.Key).SequenceEqual([wall, music, clock]) &&
                    !ordinary.Any(AmbientPlan.IsUsage) && ordinary[1].Same(ownMusic),
                    "ordinary schedule keeps custom music and excludes all ledgers " + profile);
                Check(AmbientPlan.Advance(ordinary, 0, true) == 1 && AmbientPlan.Advance(ordinary, 0, false) == 2 &&
                    AmbientPlan.Advance(ordinary, 2, false) == 0 && AmbientPlan.Advance([ordinary[1]], 0, false) == 0,
                    "music order, paused skip and single-page wrap " + profile);

                var mixed = original.Clone();
                mixed.Pages.First(p => p.Role == BoardPageRole.music).Widgets[0].Kind = WidgetKind.cooGemini;
                var safeMusic = AmbientPlan.MusicPage(mixed, profile, false);
                Check(!AmbientPlan.IsUsage(safeMusic) && safeMusic.Role == BoardPageRole.music &&
                    AmbientPlan.IsUsage(AmbientPlan.MusicPage(mixed, profile, true)),
                    "music with ledger widgets falls back only in ordinary mode " + profile);
                plan.Order = [.. usage];
                Check(board.DisplayLayout(profile).Pages is [{ Id: clock }], "filtered schedule has safe fallback " + profile);
                plan.IncludeUsage = true;
                Check(AppSettings.UsageEnabled && usage.Length > 0 &&
                    board.DisplayLayout(profile).Pages.Select(AmbientPlan.Key).SequenceEqual(usage),
                    "opt-in restores chosen ledger order " + profile);
                plan.IncludeUsage = false;
                Check(board.Code() == code && AppSettings.BoardLayout == code && !code.Contains(Path.GetFileName(local)) &&
                    BoardDocument.ParseShareCode(code)?.Same(board) == true,
                    "local schedule never rewrites or leaks into shared layouts " + profile);
            }
            AppSettings.Ambient = new AmbientPlan();
            Check(AppSettings.UsageEnabled, "legacy setup retains usage services");

            foreach (var id in new[] { "night", "light", "butter", "pink" })
            {
                var theme = SettingsTheme.For(id);
                Check(SettingsTheme.WindowBrush(theme, 0) is SolidColorBrush plain && plain.Color == theme.Bg,
                    "solid window keeps original colour " + id);
                Check(SettingsTheme.WindowBrush(theme, .5) is DrawingBrush { IsFrozen: true },
                    "adjustable window glow " + id);
            }
            AppSettings.GlowStrength = 1;
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
                dc.DrawRectangle(SettingsTheme.WindowBrush(SettingsTheme.For("pink"), AppSettings.GlowStrength),
                    null, new Rect(0, 0, 320, 200));
            var bmp = new RenderTargetBitmap(320, 200, 96, 96, PixelFormats.Pbgra32);
            bmp.Render(visual);
            bool Near(int x, int y, Color color)
            {
                var pixel = new byte[4];
                bmp.CopyPixels(new Int32Rect(x, y, 1, 1), pixel, 4, 0);
                return pixel[3] == 255 && Math.Abs(pixel[2]-color.R) <= 2 &&
                    Math.Abs(pixel[1]-color.G) <= 2 && Math.Abs(pixel[0]-color.B) <= 2;
            }
            Check(Near(0, 0, SettingsTheme.Hex("FFE3EC")) && Near(319, 199, SettingsTheme.Hex("E6E1FF")) &&
                Near(0, 199, SettingsTheme.Hex("FBF6F6")), "petal window matches setup preview corners");
        }
        finally
        {
            (AppSettings.Ambient, AppSettings.BoardLayout, AppSettings.GlowStrength) = previous;
            File.Delete(file);
        }
    }
}
#endif
