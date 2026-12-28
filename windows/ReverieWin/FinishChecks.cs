#if CALIBRATION
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ReverieWin.Services;

namespace ReverieWin;

public partial class MainWindow
{
    internal void CheckFinishes(string folder)
    {
        if (!Path.GetFileName(AppSettings.FolderPath).StartsWith("check-") || Directory.Exists(AppSettings.FolderPath))
            throw new InvalidOperationException("An unused test profile is required.");
        Directory.CreateDirectory(folder);
        AppSettings.Theme = _theme = "pink";
        AppSettings.Language = "zh";
        AppSettings.GlowStrength = 1;
        ApplyTheme();
        static RenderTargetBitmap RenderView(FrameworkElement el, int w, int h)
        {
            el.Measure(new Size(w,h)); el.Arrange(new Rect(0,0,w,h)); el.UpdateLayout();
            var png=new RenderTargetBitmap(w,h,96,96,PixelFormats.Pbgra32);
            png.Render(el);
            return png;
        }
        void Export(FrameworkElement el, string name, int w=1160, int h=760)
        {
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(RenderView(el,w,h)));
            using var stream=File.Create(Path.Combine(folder,name+".png"));
            png.Save(stream);
        }
        static byte[] Pixels(Brush brush)
        {
            var view = new Border{Background=brush};
            var buffer = new byte[180*60*4];
            RenderView(view,180,60).CopyPixels(buffer,720,0);
            return buffer;
        }
        void CheckReadability(byte[] pixels, string id, bool dark)
        {
            // A few small star points may be bright, but never a full ribbon behind text.
            int outliers=0;
            for (int i=0; i<pixels.Length; i+=4)
            {
                var luma=.21*pixels[i+2]+.72*pixels[i+1]+.07*pixels[i];
                if (dark ? luma>100 : luma<155) outliers++;
            }
            Check(outliers < pixels.Length/4 * .005, "readable backdrop " + id);
        }
        var settings = new SettingsWindow(this);
        var card = settings.FullStudio("appearance");
        var contact = new Grid { Background=Sk.Brush(Sk.Hex("FFF6F9")) };
        for(int n=0;n<2;n++)
        {
            contact.RowDefinitions.Add(new RowDefinition());
            contact.ColumnDefinitions.Add(new ColumnDefinition());
        }
        int index=0;
        var samples = new List<byte[]>();
        foreach (var (id,name) in new[]{("classic","原版"),("frost","磨砂"),("velvet","丝绒"),("aurora","极光")})
        {
            RenderView(card,990,665);
            var button = Descendants(card).OfType<Button>().Single(b=>AutomationProperties.GetName(b)=="质感 · "+name);
            Check(button.TranslatePoint(new Point(button.ActualWidth,button.ActualHeight),card) is {X:<=990,Y:<=665},
                "texture visible at minimum window size "+id);
            var previousFinish=AppSettings.GlowFinish;
            button.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice,0) { RoutedEvent=Mouse.MouseEnterEvent });
            button.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice,0) { RoutedEvent=Mouse.MouseLeaveEvent });
            Check(AppSettings.GlowFinish==previousFinish, "hover does not select "+id);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(AppSettings.GlowFinish == id, "choice applied "+id);
            if (id!="classic")
            {
                AppSettings.GlowFinish="classic";
                AppSettings.Load();
                Check(AppSettings.GlowFinish == id, "saved texture "+id);
            }
            var theme=SettingsTheme.For("pink");
            var brush=SettingsTheme.WindowBrush(theme,1);
            var pixels=Pixels(brush);
            CheckReadability(pixels,"pink "+id,false);
            Check(!samples.Any(old=>old.SequenceEqual(pixels)), "distinct texture "+id);
            samples.Add(pixels);
            var background=(Brush)Resources["PanelFinishBrush"];
            if(id!="classic")
            {
                Check(pixels.SequenceEqual(Pixels(background)),"panel matches settings "+id);
                Check(((Brush)Resources["AlbumFinishBrush"]).Opacity < .5,"subtle music overlay "+id);
            }
            var item = new Grid {Margin=new Thickness(7)};
            item.Children.Add(new Border{CornerRadius=new CornerRadius(16),Background=brush});
            item.Children.Add(new TextBlock{Text=name,FontFamily=Sk.InterfaceFont,FontSize=18,FontWeight=FontWeights.SemiBold,
                Foreground=Sk.Brush(theme.Text),Margin=new Thickness(20,16,0,0)});
            Grid.SetColumn(item,index%2); Grid.SetRow(item,index/2);
            contact.Children.Add(item);
            index++;
            Export(card,"appearance-pink-"+id);
            Export(new SettingsWindow(this).FullStudio("music"),"music-pink-"+id);
            var before = AppSettings.GlowStrength;
            AppSettings.GlowStrength=0;
            Check(BackdropFinish.Panel(Palette.For("pink")) is SolidColorBrush { Color:var solid } &&
                solid == Palette.For("pink").Bg && BackdropFinish.Album(Palette.For("pink"))==Brushes.Transparent,
                "zero gives plain panel "+id);
            AppSettings.GlowStrength=before;
        }
        Export(contact,"finishes-pink",960,394);
        foreach (var themeId in new[]{"butter","night","light"})
        {
            AppSettings.Theme=_theme=themeId;
            var theme=SettingsTheme.For(themeId);
            var sheet=new System.Windows.Controls.Primitives.UniformGrid
                { Columns=2,Rows=2,Background=theme.BgBrush };
            foreach(var id in new[]{"classic","frost","velvet","aurora"})
            {
                AppSettings.GlowFinish=id;
                var brush=SettingsTheme.WindowBrush(theme,1);
                CheckReadability(Pixels(brush),themeId+" "+id,themeId=="night");
                if(id!="classic")
                    Check(Pixels(brush).SequenceEqual(Pixels(BackdropFinish.Panel(Palette.For(themeId)))),
                        "theme and panel agree "+themeId+" "+id);
                sheet.Children.Add(new Border{CornerRadius=new CornerRadius(14),Background=brush,Margin=new Thickness(6)});
            }
            Export(sheet,"finishes-"+themeId,1080,514);
            AppSettings.GlowFinish="velvet";
            ApplyTheme();
            Export(new SettingsWindow(this).FullStudio("appearance"),"appearance-"+themeId+"-velvet");
            AppSettings.GlowFinish="aurora";
            ApplyTheme();
            Export(new SettingsWindow(this).FullStudio("appearance"),"appearance-"+themeId+"-aurora");
        }
        AppSettings.GlowFinish="classic";
        AppSettings.Theme=_theme="light"; ApplyTheme();
        Export(new SettingsWindow(this).FullStudio("music"),"music-light-classic");
        Check(ReferenceEquals(StudioCover(),StudioSun.Value), "return from pink to sunset");
        // Match the Windows showcase with the actual settings pane, including its slider.
        AppSettings.Theme=_theme="pink";
        AppSettings.GlowFinish="frost";
        AppSettings.GlowStrength=.5;
        ApplyTheme();
        var frost=new SettingsWindow(this).FullStudio("appearance");
        Export(frost,"pink-frost-50");
        var glow=Descendants(frost).OfType<TextBlock>().First(t=>t.Text=="氛围光强度");
        var heading=Descendants(frost).OfType<TextBlock>().First(t=>t.Text=="背景主题");
        var position=heading.TranslatePoint(new Point(),frost);
        var target=new Rect(Math.Max(0,position.X-14),Math.Max(0,position.Y-14),
            frost.ActualWidth-position.X-4,glow.TranslatePoint(new Point(),frost).Y-position.Y+64);
        var frame=new RenderTargetBitmap((int)frost.ActualWidth*2,(int)frost.ActualHeight*2,192,192,PixelFormats.Pbgra32);
        frame.Render(frost);
        var panel=new CroppedBitmap(frame,new Int32Rect((int)(target.X*2),(int)(target.Y*2),
            (int)(target.Width*2),(int)(target.Height*2)));
        var encoder=new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(panel));
        using(var stream=File.Create(Path.Combine(folder,"pink-frost-panel.png"))) encoder.Save(stream);
        Check(Descendants(frost).OfType<TextBlock>().Any(t=>t.Text=="50%") &&
              AppSettings.GlowFinish=="frost" && ReferenceEquals(StudioCover(),StudioMoon.Value),
              "pink frost preview shows half strength and moon");
        Console.WriteLine($"PASS {_checks} material checks");
    }
}
#endif
