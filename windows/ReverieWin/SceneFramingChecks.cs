#if CALIBRATION
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using ReverieWin.Services;

namespace ReverieWin;

public partial class SettingsWindow
{
    internal WallpaperEngine? SceneTrial => _wallpaper?.SceneTrial;
    internal void SetCheckHost(MainWindow? panel)=>_host=panel;
}

internal sealed partial class AmbientEditor
{
    internal WallpaperEngine? SceneTrial => _trialEngine;
}

public partial class MainWindow
{
    // Only an explicit display name enables a real, short-lived panel trial.
    internal void CheckSceneFraming(string project, string? display)
    {
        if (!Path.GetFileName(AppSettings.FolderPath).StartsWith("check-") || Directory.Exists(AppSettings.FolderPath))
            throw new InvalidOperationException("Scene test needs an unused calibration profile");
        if(display=="--hd-preview"){ AmbientEditor.CheckLiveFrame=true; display=null; }
        var panel = new PanelMonitor("bar","","",343,1440,1920,462,96,96,false);
        var above = panel with { Top=0, Height=1440, Primary=true };
        var below = panel with { Top=1902, Height=1080 };
        Check(WallpaperEngine.SceneBounds(343,1440,1920,462,[panel,above]) == (1440,1080),"expand below");
        Check(WallpaperEngine.SceneBounds(343,1440,1920,462,[panel,below]) == (822,1080),"expand above");
        Check(WallpaperEngine.SceneBounds(343,1440,1920,462,[panel,above,below]).Top>=2982,"no other monitor overlap");
        Check(WallpaperEngine.SceneCrop(2560,1440,1920,462,.5)==(0,412,2560,616),"proportional crop");
        Check(WallpaperEngine.SceneCrop(1920,1080,1920,462,double.NaN)==(0,309,1920,462),"centre invalid position");
        Check(WallpaperEngine.SceneCrop(1920,1080,1920,462,-2).Y==0 &&
            WallpaperEngine.SceneCrop(1920,1080,1920,462,2).Y==618,"clamp to scene");
        if (display != null)
        {
            panel = ScreenLocator.All().Single(m=>!m.Primary && m.Device==display && m.Width==1920 && m.Height==462);
            AppSettings.TargetDisplay = panel.Uuid;
        }
        Check(WallpaperLibrary.Read(project)?.Type=="scene","installed scene");
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher));
        AppSettings.Language="zh";
        AppSettings.Ambient=new AmbientPlan { Enabled=true, Source="engine", FileName=project,
            Style="classic", Focus=.37, Order=[AmbientPlan.Wall,AmbientPlan.Music] };
        var settings = new SettingsWindow(this) { ShowActivated=false,ShowInTaskbar=false,Opacity=0,
            IsHitTestVisible=false,WindowStartupLocation=WindowStartupLocation.Manual,Left=-32000,Top=-32000 };
        var card=settings.DetachedSettings();
        void Pump(int milliseconds=0)
        {
            var end=Environment.TickCount64+milliseconds;
            do
            {
                if(milliseconds>0)Thread.Sleep(16);
                Dispatcher.Invoke(()=>{},DispatcherPriority.ContextIdle);
                settings.UpdateLayout();
            }while(Environment.TickCount64<end);
        }
        void Click(string label)
        {
            Pump();
            var button=Descendants(card).OfType<Button>().Single(b=>AutomationProperties.GetName(b)==label);
            Check(button.IsEnabled,label);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Pump();
        }
        SkSlider Slider()=>Descendants(card).OfType<SkSlider>().Single(b=>AutomationProperties.GetName(b)=="画面取景");
        int[] PanelSample()
        {
            // Sample only the verified trial area, without saving any screen pixels.
            var trial=Application.Current.Windows.OfType<Window>().Single(w=>w.Title=="Reverie · 试放");
            var hwnd=new System.Windows.Interop.WindowInteropHelper(trial).Handle;
            Check(trial.IsVisible && GetWindowRect(hwnd,out var r) && panel.MatchesBounds(r.Left,r.Top,r.Right,r.Bottom)
                && ScreenLocator.All().Contains(panel),"sample only the trial on the chosen secondary display");
            using var strip=new System.Drawing.Bitmap(panel.Width,1);
            using var g=System.Drawing.Graphics.FromImage(strip);
            g.CopyFromScreen(panel.Left,panel.Top+panel.Height/2,0,0,strip.Size);
            var values=new List<int>();
            for(int x=20;x<panel.Width;x+=23)
            {
                var c=strip.GetPixel(x,0);
                values.AddRange([c.R,c.G,c.B]);
            }
            return values.ToArray();
        }
        try
        {
            Calibration.PrepareOffscreen(settings);
            settings.Show();
            Click("壁纸与轮播");
            Pump(350);
            Check(Slider().IsEnabled && Slider().ActualWidth>20 && Math.Abs(Slider().Value-.37)<.001,"scene slider");
            Check(!Descendants(card).OfType<Button>().Any(b=>AutomationProperties.GetName(b)=="换文件"),"keep Engine source");
            Click("带时钟");
            if(display==null)
            {
                var mute=Descendants(card).OfType<SkToggle>().Single(c=>AutomationProperties.GetName(c)=="壁纸静音");
                Check(AppSettings.WallpaperMuted && mute.Value,"default mute for existing scenes");
                // DetachedSettings disconnects both directions. Reconnect just for audio.
                settings.SetCheckHost(this);
                _settingsWindow=settings;
                mute.SetValue(false,true);
                Check(!AppSettings.WallpaperMuted && HoverWallpaperMute.Visibility==Visibility.Visible &&
                    AutomationProperties.GetName(HoverWallpaperMute)=="壁纸静音","immediate unmute and hover state");
                AppSettings.Load();
                Check(!AppSettings.WallpaperMuted && AppSettings.Ambient.WallpaperSelection==WallpaperPages.Wall,
                    "sound saved without applying the clock draft");
                HoverWallpaperMute.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                settings.SetCheckHost(null);
                _settingsWindow=null;
                Check(mute.Value && AutomationProperties.GetName(HoverWallpaperMute)=="开启壁纸声音",
                    "muting from the panel updates the settings switch");
                AppSettings.Load();
                Check(AppSettings.WallpaperMuted,"quick mute survives reload");
            }
            Check(Descendants(card).OfType<AmbientClock>().Any(c=>c.IsVisible) && Slider().IsEnabled &&
                Math.Abs(Slider().Value-.37)<.001,"clock and framing over scene");
            if(AmbientEditor.CheckLiveFrame)
            {
                var surface=Descendants(card).OfType<AmbientSurface>().Single();
                long deadline=Environment.TickCount64+12000;
                while(!surface.HasSceneFrame && Environment.TickCount64<deadline)Pump(50);
                Check(surface.HasSceneFrame && Descendants(card).OfType<TextBlock>().Any(t=>t.Text.Contains("高清预览")),
                    "full-resolution scene captured by the selected preview");
                Check(Slider().IsEnabled && Math.Abs(surface.Framing-.37)<.001,"keep crop while upgrading preview");
                Click("仅壁纸");
                var topPreview=Descendants(card).OfType<AmbientSurface>().Single();
                Slider().SetFromX(10);
                while(!topPreview.HasSceneFrame && Environment.TickCount64<deadline)Pump(50);
                Pump(200);
                Check(topPreview.HasSceneFrame && Math.Abs(topPreview.Framing)<.001 &&
                    !Descendants(card).OfType<AmbientClock>().Any(c=>c.IsVisible),"HD framing after hiding the clock");
                var image=new System.Windows.Media.Imaging.RenderTargetBitmap((int)card.ActualWidth,(int)card.ActualHeight,
                    96,96,System.Windows.Media.PixelFormats.Pbgra32);
                image.Render(card);
                var encoder=new System.Windows.Media.Imaging.PngBitmapEncoder();
                encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(image));
                using var output=File.Create(Path.Combine(AppContext.BaseDirectory,"scene-preview.png"));
                encoder.Save(output);
            }
            else Click("仅壁纸");
            Check(!Descendants(card).OfType<AmbientClock>().Any(c=>c.IsVisible),"plain scene has no clock");
            var preview=Descendants(card).OfType<AmbientSurface>().Single();
            if (display != null)
            {
                Click("试放 30 秒");
                long until=Environment.TickCount64+9500;
                while (settings.SceneTrial?.LastCrop==null && Environment.TickCount64<until) Pump(50);
                Check(settings.SceneTrial?.LastCrop!=null,"native scene is active");
                Pump(850);
            }
            int[]? previous=null;
            foreach (double focus in new[]{0,.25,.5,.75,1})
            {
                var slider=Slider();
                slider.SetFromX(10+focus*(slider.ActualWidth-20));
                Pump();
                Check(Math.Abs(preview.Framing-focus)<.001 && AppSettings.Ambient.Focus==.37,"draft focus "+focus);
                if(display==null)continue;
                Pump(230);
                var crop=settings.SceneTrial!.LastCrop;
                var sample=PanelSample();
                double delta=previous==null ? 0 : previous.Zip(sample,(a,b)=>Math.Abs(a-b)).Average();
                Console.WriteLine($"Focus {focus:P0}, native crop {crop}, mean pixel change {delta:F1}");
                Check(crop==WallpaperEngine.SceneCrop(1920,1080,1920,462,focus),"DWM source at "+focus);
                Check(previous==null || delta>1,"visible change on panel at "+focus);
                previous=sample;
            }
            Click("居中");
            Check(Slider().Value==.5 && preview.Framing==.5,"recenter scene");
            Click("轮播");
            Check(settings.SceneTrial==null,"trial disposed when switching tabs");
            Click("壁纸");
            Check(Slider().Value==.5,"preserve draft across tabs");
            Slider().SetFromX(10+.72*(Slider().ActualWidth-20));
            Click("应用到屏幕");
            AppSettings.Ambient=new AmbientPlan();
            AppSettings.Load();
            Check(AppSettings.Ambient is {EngineScene:true,Style:"classic"} saved &&
                saved.FileName==project && Math.Abs(saved.Focus-.72)<.001 && saved.Order.SequenceEqual([AmbientPlan.Wall,AmbientPlan.Music]),
                "persist scene framing and preserve rotation");
            Console.WriteLine($"PASS {_checks} scene framing checks");
        }
        finally { settings.Close(); }
    }
}
#endif
