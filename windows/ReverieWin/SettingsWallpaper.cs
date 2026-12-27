using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using ReverieWin.Services;
using static ReverieWin.Sk;

namespace ReverieWin;

public partial class SettingsWindow
{
    private AmbientEditor? _wallpaper;
    private bool? _rotationRequested;
    internal void SyncWallpaperMute()=>_wallpaper?.SyncWallpaperMute();

    internal void ShowRotation()
    {
        _pane=SettingsPane.Wallpaper;
        _rotationRequested=true;
        RebuildAll();
    }

    internal FrameworkElement BuildWallpaperPane()
    {
        _wallpaper??=new AmbientEditor(this);
        var result=_wallpaper.Pane(_rotationRequested);
        _rotationRequested=null;
        return result;
    }

    internal void SelectDisplay(string value)
    {
        var plan=AppSettings.Ambient.Normalized();
        plan.Windowed=value==WindowChoice;
        if(plan.Windowed && plan.Enabled && plan.EngineScene)
        {
            MessageBox.Show(this,L("场景壁纸需要副屏。请先在「壁纸与轮播」换成内置壁纸、图片或视频。",
                "Scenes require a second display. Select the built-in wallpaper, an image or a video first."),"Reverie");
            return;
        }
        var before=(AppSettings.TargetDisplay,AppSettings.UltrawideMigrationDone,AppSettings.Ambient);
        if(!plan.Windowed)
        {
            AppSettings.TargetDisplay=value;
            AppSettings.UltrawideMigrationDone=true;
        }
        AppSettings.Ambient=plan;
        if(!AppSettings.TrySave())
        {
            (AppSettings.TargetDisplay,AppSettings.UltrawideMigrationDone,AppSettings.Ambient)=before;
            MessageBox.Show(this,L("保存失败，已保留原屏幕。","Could not save. Your display is unchanged."),"Reverie");
            return;
        }
        Host?.ApplyDisplayLive();
        RebuildAll();
    }

    internal const string WindowChoice="@window";
}

internal sealed partial class AmbientEditor
{
    private Border _pane=null!;
    private bool _rotation;

    private void PrepareDraft()
    {
        // Upgrading classic users can preview without replacing their existing selection.
        if(!_draft.Enabled && !_draft.Configured && _draft.Source=="lake" &&
            _draft.Order.SequenceEqual([AmbientPlan.Wall,AmbientPlan.Music,AmbientPlan.Clock]))
        {
            _draft.IncludeUsage=true;
            var profile=BoardCanvas.FromScreen(_draft.Windowed?1920:_target?.Width??1920,
                _draft.Windowed?462:_target?.Height??462).Profile;
            _draft.Order.AddRange(_boards.DisplayLayout(profile).Pages
                .Where(p=>p.Role!=BoardPageRole.music).Select(p=>p.Id));
        }
        _draft.Enabled=true;
    }

    internal FrameworkElement Pane(bool? rotation)
    {
        _theme=AppSettings.Theme;
        _boards=BoardDocument.Restore()??new BoardSettings();
        _draft.Windowed=AppSettings.Ambient.Windowed;
        _target=_draft.Windowed?null:ScreenTarget.Resolve(ScreenLocator.All(),AppSettings.TargetDisplay,"");
        if(rotation.HasValue)
        {
            _rotation=rotation.Value;
            _scroll=null;
        }
        _pane=new Border();
        Build();
        return _pane;
    }

    private void BuildPane(double scroll)
    {
        var root=new Grid();
        root.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        root.RowDefinitions.Add(new RowDefinition());
        root.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        var heading=_b.HStack(12,_b.Text(Tr("壁纸与轮播","Wallpaper & rotation"),17,640),
            Note(AppSettings.Ambient.Enabled?Tr("自定义","Custom"):Tr("当前使用经典页面","Classic pages active")));
        var tabs=_b.Segments([(Tr("壁纸","Wallpaper"),"wall"),(Tr("轮播","Rotation"),"rotation")],
            _rotation?"rotation":"wall",key=>{
                _rotation=key=="rotation";_scroll=null;Build();
            });
        // Keep sound reachable without pushing the framing slider below the fold.
        _muteSwitch=null;
        var header=Between(heading,_draft.HasWallpaperAudio
            ? _b.HStack(15,_b.HStack(8,_b.Text(Tr("壁纸静音","Mute wallpaper"),14,560),WallpaperMuteSwitch()),tabs)
            : tabs);
        header.Margin=new Thickness(0,0,0,12);
        root.Children.Add(header);
        var contents=new StackPanel();
        _notice=Note("");
        if(!_rotation)
        {
            contents.Children.Add(PreviewScene(_draft.Source=="engine"?190:212,out var clockTools));
            var caption=_b.Text(SourceTitle+"    ·    "+ScreenSize(),13,560,Brush(_t.Text2));
            _previewCaption=caption;
            caption.TextTrimming=TextTrimming.CharacterEllipsis;
            var previewRow=Between(caption,clockTools);
            previewRow.Margin=new Thickness(2,9,2,14);
            contents.Children.Add(previewRow);
            var rows=new StackPanel{Margin=new Thickness(0,15,0,7)};
            ContentOptions(rows);
            contents.Children.Add(_b.Group(rows));
        }
        else
        {
            var rows=new StackPanel();
            RotationOptions(rows);
            contents.Children.Add(_b.Group(rows));
            var note=Note(Tr("用箭头排序，点加减号调整停留时间。","Reorder with arrows and adjust durations with − and +."));
            note.Margin=new Thickness(16,12,12,0);
            contents.Children.Add(note);
        }

        _scroll=new ScrollViewer{Content=contents,
            HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,Focusable=false};
        _scroll.ScrollToVerticalOffset(scroll);
        Grid.SetRow(_scroll,1);
        root.Children.Add(_scroll);

        var controls=new StackPanel{Margin=new Thickness(0,10,0,0)};
        controls.Children.Add(_b.Hairline(0));
        var revert=ActionButton(Tr("撤销修改","Revert"),()=>{
            _draft=AppSettings.Ambient.Normalized();
            PrepareDraft();
            _showClock=_draft.LocalFile==null && !_draft.EngineScene;
            _selectedFiles.Clear();
            StopTrial();
            Build();
        });
        var left=AppSettings.Ambient.Enabled
            ? _b.HStack(8,revert,ActionButton(Tr("恢复经典页面","Classic pages"),()=>Save(true)))
            : _b.HStack(8,revert);
        var right=_b.HStack(8,
            ActionButton(Tr("试放 30 秒","Try for 30s"),()=>TryPanel(30)),
            ActionButton(AppSettings.Ambient.Enabled?Tr("应用到屏幕","Apply"):Tr("启用并应用","Enable & apply"),()=>Save(false),SkTone.Primary));
        var actions=Between(left,right);
        actions.Margin=new Thickness(0,12,0,0);
        controls.Children.Add(actions);
        _notice.Margin=new Thickness(2,6,0,0);
        _notice.MinHeight=18;
        _notice.Text=_rotation
            ?Tr("更换屏幕或切换小窗请到「屏幕与通用」。","Change the display or switch to window mode in Display & System.")
            :WallpaperHint();
        controls.Children.Add(_notice);
        Grid.SetRow(controls,2);
        root.Children.Add(controls);
        _pane.Child=root;
    }
}
