using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using ReverieWin.Services;

namespace ReverieWin;

public partial class SettingsWindow
{
    private string? _studioSliderFocus;

    // Update only the selected layers during the gesture. Rebuilding the studio
    // here would replace the captured slider and create a history entry per pixel.
    private Grid TransparencyControl(SkBuilder b, string label, string name, int initial,
        Action<int> preview, Action<int,bool> commit)
    {
        var row=new Grid { VerticalAlignment=VerticalAlignment.Center };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width=GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width=new GridLength(46) });
        var title=b.Text(label,13,560,_t.Text2Brush);
        var value=b.Text(initial+"%",13,600);
        value.TextAlignment=TextAlignment.Right;
        value.VerticalAlignment=title.VerticalAlignment=VerticalAlignment.Center;
        int saved=initial;
        void Update(double next)
        {
            value.Text=(int)next+"%";
            preview((int)next);
        }
        var slider=new SkSlider(initial,0,100,false,_t,Update)
        {
            Margin=new Thickness(6,0,0,0),Focusable=true,VerticalAlignment=VerticalAlignment.Center
        };
        AutomationProperties.SetName(slider,name);
        if (_studioSliderFocus==name)
        {
            _studioSliderFocus=null;
            slider.Loaded+=(_,_)=>slider.Focus();
        }
        void Save(bool keyboard)
        {
            int next=(int)slider.Value;
            if (saved==next) return;
            saved=next;
            commit(next,keyboard);
        }
        slider.LostMouseCapture+=(_,_)=>Save(false);
        slider.KeyDown+=(_,e)=>
        {
            if (Keyboard.Modifiers is not (ModifierKeys.None or ModifierKeys.Shift)) return;
            int step=Keyboard.Modifiers==ModifierKeys.Shift?5:1;
            double? next=e.Key switch
            {
                Key.Left or Key.Down=>slider.Value-step,
                Key.Right or Key.Up=>slider.Value+step,
                Key.Home=>0,Key.End=>100,_=>null
            };
            if (next==null) return;
            e.Handled=true;
            slider.Value=next.Value;
            Update(slider.Value);
            Save(true);
        };
        Grid.SetColumn(slider,1);
        Grid.SetColumn(value,2);
        row.Children.Add(title);
        row.Children.Add(slider);
        row.Children.Add(value);
        return row;
    }

    private FrameworkElement BoxTransparencyControl(SkBuilder b, Grid surface)
    {
        var row=TransparencyControl(b,L("透明度","Transparency"),L("积木盒透明度","Widget box transparency"),
            AppSettings.WidgetBoxTransparency, v=>surface.Opacity=(100-v)/100d, (v,_)=>
            {
                int old=AppSettings.WidgetBoxTransparency;
                AppSettings.WidgetBoxTransparency=v;
                if (AppSettings.TrySave()) return;
                AppSettings.WidgetBoxTransparency=old;
                _studioNotice=L("积木盒透明度保存失败，请重试。","Couldn't save widget box transparency. Try again.");
                RebuildAll();
            });
        row.Width=220;
        row.ToolTip=L("只调整积木盒的底色，自动保存。点上方预览可单独调整积木。",
            "Auto-saved for the box only. Select a tile above to adjust it.");
        return row;
    }

    private FrameworkElement WidgetTransparencyControls(SkBuilder b, BoardWidget widget, bool hasSurface,
        Action<WidgetConfig>? preview, Action<Action<WidgetConfig>,string?> apply)
    {
        var config=widget.Config.Clone();
        var row=new Grid { Margin=new Thickness(0,9,0,9) };
        void Add(bool card)
        {
            string label=card?L("底板透明度","Card transparency"):L("整块透明度","Tile transparency");
            void Set(WidgetConfig c, int value)
            {
                if (card) c.CardTransparency=value;
                else c.Transparency=value;
            }
            var field=TransparencyControl(b,label,label,card?config.CardTransparency:config.Transparency,
                v=>{ Set(config,v); preview?.Invoke(config); },
                (v,key)=>
                {
                    if(key)_studioSliderFocus=label;
                    apply(c=>Set(c,v),key ? $"transparency-{widget.Id}-{card}":null);
                });
            field.ToolTip=card ? L("只淡化底板，保留文字和图表","Fade the card only, keeping text and charts clear")
                : L("整块一起淡化，100% 时在副屏隐藏","Fade the entire tile. 100% hides it on the display.");
            field.Margin=new Thickness(0,0,16,0);
            Grid.SetColumn(field,row.ColumnDefinitions.Count);
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.Children.Add(field);
        }
        if (hasSurface && widget.Surface==WidgetSurface.card) Add(true);
        Add(false);
        var reset=b.Button(L("重置","Reset"),()=>apply(c=>c.Transparency=c.CardTransparency=0,null),height:28,padding:11);
        AutomationProperties.SetName(reset,L("重置透明度","Reset transparency"));
        Grid.SetColumn(reset,row.ColumnDefinitions.Count);
        row.ColumnDefinitions.Add(new ColumnDefinition {Width=GridLength.Auto});
        row.Children.Add(reset);
        return row;
    }
}
