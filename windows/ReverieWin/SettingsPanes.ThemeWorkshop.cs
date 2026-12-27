using System.IO;
using System.Windows;
using System.Windows.Controls;
using ReverieWin.Services;
namespace ReverieWin;

public partial class SettingsWindow
{
    internal ThemePackage? BeforeTheme;
    internal bool UnsavedBoard=>_studioDraft!=null && !_studioDraft.Same(StudioApplied());
    internal void FinishTheme(bool layout)
    {
        if(layout)
        {
            _studioDraft=null;_studioUndo.Clear();_studioRedo.Clear();
            _studioSelected=null;_studioPageId=null;
        }
        Host?.ApplyThemeLive();
        Host?.ApplyCoverTintLive();
        Host?.ApplyLookLive();
        Host?.RequestTypographyLive();
        RebuildAll();
    }
}

public sealed partial class SettingsPanes
{
    private FrameworkElement ThemeWorkshop()
    {
        var body=new StackPanel();
        void SetShape(int radius,int shadow)
        {
            int oldR=AppSettings.CardRadius,oldS=AppSettings.CardShadowPercent;
            AppSettings.CardRadius=radius;AppSettings.CardShadowPercent=shadow;
            if(!AppSettings.TrySave()){AppSettings.CardRadius=oldR;AppSettings.CardShadowPercent=oldS;}
            _w.Host?.ApplyThemeLive();_w.RebuildAll();
        }
        body.Children.Add(_b.Item(L("积木字号","Widget text"),L("按可用空间适配，原版固定布局保持原样。","Fits the available space. Fixed classic layouts stay unchanged."),trailing:_b.Segments(
            [("90%","90"),("100%","100"),("110%","110")],AppSettings.TileTextPercent.ToString(),v=>{
                int old=AppSettings.TileTextPercent;
                AppSettings.TileTextPercent=int.Parse(v);
                if(!AppSettings.TrySave())AppSettings.TileTextPercent=old;
                _w.Host?.ApplyLookLive();_w.RebuildAll();
            })));
        body.Children.Add(_b.Hairline());
        body.Children.Add(_b.Item(L("卡片圆角","Card corners"),trailing:_b.Segments(
            [(L("方正","Square"),"4"),(L("原版","Original"),"32"),(L("柔圆","Soft"),"48")],
            AppSettings.CardRadius.ToString(),v=>SetShape(int.Parse(v),AppSettings.CardShadowPercent))));
        body.Children.Add(_b.Hairline());
        body.Children.Add(_b.Item(L("卡片阴影","Card shadows"),trailing:_b.Segments(
            [(L("无","Off"),"0"),(L("轻","Soft"),"50"),(L("原版","Original"),"100")],
            AppSettings.CardShadowPercent.ToString(),v=>SetShape(AppSettings.CardRadius,int.Parse(v)))));
        body.Children.Add(_b.Hairline());
        void Alert(string text)=>MessageBox.Show(_w,text,"Reverie",MessageBoxButton.OK,MessageBoxImage.Information);
        void Apply(ThemePackage data,bool undo)
        {
            if(data.Layout!=null && _w.UnsavedBoard)
            {
                Alert(L("请先应用工作台中尚未保存的修改。","Apply your Studio changes before replacing the layout."));return;
            }
            var prior=ThemePackage.Capture(data.Layout!=null);
            if(!data.Commit()){Alert(L("保存失败，已保留原设置。","Save failed. Your settings were retained."));return;}
            _w.BeforeTheme=undo?null:prior;
            _w.FinishTheme(data.Layout!=null);
        }
        const string filter="Reverie|*.reverie";
        void Export(bool layout)
        {
            var file=new Microsoft.Win32.SaveFileDialog{Filter=filter,FileName="Reverie-"+AppSettings.Theme,DefaultExt="reverie"};
            if(file.ShowDialog(_w)!=true)return;
            try
            {
                byte[] bytes=ThemePackage.Capture(layout,true).Encode();
                if(ThemePackage.Decode(bytes)==null) {Alert(L("主题超出限制或版式异常，请先仅导出外观。","Theme too large or invalid. Try exporting the look only."));return;}
                File.WriteAllBytes(file.FileName,bytes);
            }
            catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){Alert(L("导出失败，请选择可写入的目录。","Cannot write to that folder."));}
        }
        void Import()
        {
            var file=new Microsoft.Win32.OpenFileDialog{Filter=filter};
            if(file.ShowDialog(_w)!=true)return;
            ThemePackage? package=null;
            try
            {
                using var input=File.OpenRead(file.FileName);
                if(input.Length<=ThemePackage.Limit)
                {
                    byte[] data=new byte[input.Length];input.ReadExactly(data);
                    package=ThemePackage.Decode(data);
                }
            }
            catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){}
            if(package==null){Alert(L("主题损坏、过大或版本不支持，未作更改。","Invalid or unsupported theme. Nothing changed."));return;}
            var note=package.Layout!=null?L("将替换外观和已保存的工作台版式。","Replace appearance and stored Studio layouts?"):
                L("只替换外观，保留版式。","Apply this appearance and keep your layout?");
            if(MessageBox.Show(_w,note+Environment.NewLine+L("账号、轮播和本地壁纸保持原样。","Accounts, schedules and wallpaper stay unchanged."),
                "Reverie",MessageBoxButton.OKCancel,MessageBoxImage.Question)==MessageBoxResult.OK) Apply(package,false);
        }
        var actions=_b.HStack(8,_b.Button(L("导出外观","Look only"),()=>Export(false)),
            _b.Button(L("含已存版式","With layout"),()=>Export(true)),_b.Button(L("导入","Import"),Import,SkTone.Primary));
        body.Children.Add(_b.Item(L("分享主题","Share theme"),
            L("不含账号、个人标题、壁纸文件、相册或待办。","Excludes accounts, private labels, wallpaper files, photos and tasks."),trailing:actions));
        var undo=_w.BeforeTheme is {} before?_b.Button(L("撤销导入","Undo import"),()=>Apply(before,true)):null;
        return _b.Section(L("主题工坊","Theme workshop"),null,undo,_b.Group(body));
    }
}
