#if CALIBRATION
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ReverieWin.Services;

namespace ReverieWin;

public partial class MainWindow
{
    internal void CheckMusicTint(string folder)
    {
        if (!Path.GetFileName(AppSettings.FolderPath).StartsWith("check-") || Directory.Exists(AppSettings.FolderPath))
            throw new InvalidOperationException("Music tint requires an unused calibration profile");
        Directory.CreateDirectory(folder);
        AppSettings.Language = "zh";
        AppSettings.Ambient = new AmbientPlan
        {
            Enabled = true, Windowed = true, Style = "behind", IncludeUsage = true,
            Order = [AmbientPlan.Music, AmbientPlan.Wall, AmbientPlan.Clock, WindowsPages.MeterId, WindowsPages.CooId]
        };
        AppSettings.CoverTint = "normal";
        Width = 1920;
        Height = 462;
        _studioFixture = _playing = true;
        _lyrics = StudioLyrics();
        _lyricIdx = 2;
        _duration = TimeSpan.FromSeconds(246);
        var settings = new SettingsWindow(this);
        var card = settings.DetachedSettings();
        Application.Current.MainWindow = this;
        void Click(string label)
        {
            card.Measure(new Size(1450,990));
            card.Arrange(new Rect(0,0,1450,990));
            card.UpdateLayout();
            var button = Descendants(card).OfType<Button>().Single(b => AutomationProperties.GetName(b) == label);
            Check(button.IsEnabled,"enabled "+label);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if (label != "音乐播放")
                Check(Descendants(card).OfType<Button>().Single(b=>AutomationProperties.GetName(b)==label).Content
                    is Grid, "selected segment "+label);
        }
        static BitmapSource Cover(ImageSource art)
        {
            var v = new DrawingVisual();
            using (var dc = v.RenderOpen()) dc.DrawImage(art,new Rect(0,0,256,256));
            var bmp = new RenderTargetBitmap(256,256,96,96,PixelFormats.Pbgra32);
            bmp.Render(v);
            bmp.Freeze();
            return bmp;
        }
        static int Difference(BitmapSource x, BitmapSource y)
        {
            var area = new Int32Rect(480,12,1400,12);
            var a = new byte[4*area.Width*area.Height];
            var b = new byte[a.Length];
            x.CopyPixels(area,a,area.Width*4,0);
            y.CopyPixels(area,b,area.Width*4,0);
            return a.Zip(b,(m,n)=>Math.Abs(m-n)).Sum()/(area.Width*area.Height);
        }
        var sun = Cover(DrawStudioCover(false));
        var moon = Cover(DrawStudioCover(true));
        Click("音乐播放");
        foreach (var theme in new[]{"light","night"})
        {
            AppSettings.Theme = _theme = theme;
            ApplyTheme();
            InitBoard();
            SwitchPage(0);
            Check(_boardPage?.HasMusic == true && _ambientSurface != null && _boardVisible,"wallpaper music grid");
            var surface = _ambientSurface;
            UseCover(_coverSource = sun);
            _dwell = 7;
            var frames = new List<BitmapSource>();
            Color Shade() => ((SolidColorBrush)_ambientShade!.Background).Color;
            double VisibleWallpaper() => (1-Shade().A/255d) * (_ambientAlbum!.Source == null ? 1 : 1-_ambientAlbum.Opacity);
            double previous = 1;
            foreach (var (label,value) in new[]{("无染色","none"),("淡","light"),("适中","normal"),("浓","strong")})
            {
                Click(label);
                Check(AppSettings.CoverTint == value && _dwell == 7 && _page == 0 &&
                    ReferenceEquals(_ambientSurface,surface),"in-place music tint "+value);
                double transmission = VisibleWallpaper();
                Check(transmission < previous-.06, "distinct wallpaper coverage "+value);
                previous = transmission;
                if (value == "none")
                {
                    var plain = Shade();
                    Check(plain.R == plain.G && plain.G == plain.B && transmission > .40,"neutral readable wallpaper");
                    UseCover(_hdCover = moon);
                    Check(_ambientAlbum!.Source == null && Shade() == plain,"no tint even when artwork changes");
                    _hdCover = null;
                    UseCover(_coverSource = sun);
                }
                else Check(Shade().R != Shade().B && _ambientAlbum!.Source != null,"album hue "+value);
                StageView.Measure(new Size(1920,462));
                StageView.Arrange(new Rect(0,0,1920,462));
                StageView.UpdateLayout();
                var bmp = new RenderTargetBitmap(1920,462,96,96,PixelFormats.Pbgra32);
                bmp.Render(StageView);
                int delta = frames.Count > 0 ? Difference(frames[^1],bmp) : 0;
                Console.WriteLine($"{theme} {value} wallpaper={transmission:P1} RGB difference={delta}");
                if (frames.Count > 0) Check(delta > 28,theme+" visible change to "+value);
                frames.Add(bmp);
            }
            Check(previous is > 0 and < .05,"rich hides most wallpaper detail");
            var strip = new DrawingVisual();
            using (var dc = strip.RenderOpen())
                for (int i=0; i<frames.Count; i++) dc.DrawImage(frames[i],new Rect(0,235*i,960,231));
            var output = new RenderTargetBitmap(960,235*frames.Count-4,96,96,PixelFormats.Pbgra32);
            output.Render(strip);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(output));
            using (var f = File.Create(Path.Combine(folder,"music-tint-"+theme+".png"))) encoder.Save(f);

            var warm = Shade();
            UseCover(_hdCover = moon);
            Check(Shade() != warm && ReferenceEquals(_ambientAlbum!.Source,MusicBg.Source),"late HD artwork refresh");
            var cool = Shade();
            foreach (var index in new[]{1,2})
            {
                SwitchPage(index);
                Check(Shade().A == 0 && _ambientAlbum!.Source == null,"no tint over wallpaper or clock");
                Click("淡");
                Click("浓");
                Check(Shade().A == 0,"other pages stay clear during settings changes");
            }
            foreach (var index in new[]{3,4})
            {
                SwitchPage(index);
                var neutral = Shade();
                Check(_boardPage?.Id == AppSettings.Ambient.Order[index] && _ambientAlbum!.Source == null &&
                    neutral.A > 0 && neutral.R == neutral.G && neutral.G == neutral.B,"neutral account page");
                Click("淡");
                Check(Shade() == neutral,"music settings leave account page untouched");
                Click("浓");
            }
            SwitchPage(0);
            Check(Shade() == cool && ReferenceEquals(surface,_ambientSurface),"tint survives page changes");
            _hdCover = null;
            ClearBackdrop();
            Check(_ambientAlbum!.Source == null && Shade() != cool,"clear the last song's colour");
            Check(Math.Abs(VisibleWallpaper()-previous) < .005,"wallpaper coverage steady without artwork");
            var fallback = Shade();
            Click("无染色");
            Check(Shade() != fallback,"music without a cover still responds");
            _studioFixture = false;
            Click("浓");
            Check(Shade().R == Shade().G && Shade().G == Shade().B,"idle background stays neutral");
            _studioFixture = true;
        }
        AppSettings.CoverTint = "light";
        AppSettings.Load();
        Check(AppSettings.CoverTint == "strong","saved tint survives reload");
        Width = 2304;
        Height = 528;
        UpdateCanvasForWindow();
        SwitchPage(0);
        UseCover(_coverSource = sun);
        Check(!_boardVisible && PageMusic.Visibility == Visibility.Visible && _ambientAlbum?.Source != null,
            "classic music page over wallpaper");
        Click("无染色");
        Check(_ambientAlbum?.Source == null && MusicBackdrop.Opacity == 0,"classic wallpaper without tint");
        AppSettings.CoverTint = "normal";
        AppSettings.Load();
        Check(AppSettings.CoverTint == "none","persist no tint");
        AppSettings.Ambient.Enabled = false;
        SwitchPage(0);
        UseCover(_coverSource = sun);
        Check(MusicBackdrop.Visibility == Visibility.Collapsed && AlbumGlowLayer.Visibility == Visibility.Collapsed &&
            CoverArt.Source != null,"no album background on classic page, keep artwork");
        var noTint = BdBoardBackground(_boardPage!,Palette.For(_theme),_boardCanvas);
        Check(!Descendants(noTint).OfType<Image>().Any(),"no album image in grid background");
        var prior = MusicBg.Source;
        Click("适中");
        Check(!ReferenceEquals(prior,MusicBg.Source) && MusicBackdrop.Visibility == Visibility.Visible && MusicBackdrop.Opacity == 1 &&
            _ambientBase?.Visibility == Visibility.Collapsed,"standard music backdrop still updates");
        settings.Close();
        _ambientSurface?.Dispose();
        Console.WriteLine($"PASS {_checks} music tint checks");
    }
}
#endif
