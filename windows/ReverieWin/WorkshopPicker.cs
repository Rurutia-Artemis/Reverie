using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ReverieWin.Services;
using static ReverieWin.Sk;

namespace ReverieWin;

internal sealed partial class AmbientEditor
{
    private WorkshopPicker? _picker;
    private readonly WorkshopPicker.Selection _libraryState=new();
    private void CloseLibrary()
    {
        _picker?.Dispose();
        _picker=null;
    }

    private void OpenLibrary()
    {
        Suspend();
        void Back(){CloseLibrary();Build();}
        void Pick(WallpaperItem item)
        {
            CloseLibrary();
            if(!SelectFile(item.Project,true))
            {
                Build();
                Warn(Tr("项目正在更新，请刷新壁纸库后再选。","Refresh the library once this project finishes updating."));
            }
        }
        _picker=new WorkshopPicker(_b,_libraryState,_draft.FileName,Back,Pick);
        if(_first)_owner.Content=new Border{Background=SettingsTheme.WindowBrush(_t,AppSettings.GlowStrength),
            Padding=new Thickness(38,24,38,26),Child=_picker};
        else _pane.Child=_picker;
    }
}

// A subpage of the current editor. Selecting a card edits its draft only.
internal sealed class WorkshopPicker : Grid, IDisposable
{
    internal sealed class Selection
    {
        internal string Tab="installed";
        internal readonly Dictionary<string,string> Inputs=new();
        internal int Page=1;
    }

    private const int PageSize=12;
    private readonly SkBuilder _b;
    private readonly Selection _state;
    private readonly string? _selected;
    private readonly Action _back;
    private readonly Action<WallpaperItem> _pick;
    private readonly WallpaperStars _stars=new();
    private readonly Dictionary<(string Path,long Version),BitmapSource> _covers=new();
    private readonly Queue<(string Path,long Version)> _coverOrder=new();
    private readonly CancellationTokenSource _life=new();
    private CancellationTokenSource? _search,_pictures;
    private readonly DispatcherTimer _timer=new(){Interval=TimeSpan.FromSeconds(20)};
    private List<WallpaperItem> _items=[];
    private Dictionary<string,WallpaperItem> _installed=new();
    private bool _scanning,_loaded,_disposed;
    private WorkshopPage? _remote;
    private string _submitted="";
    private string _message="";
    private readonly UniformGrid _cards=new(){Columns=3,VerticalAlignment=VerticalAlignment.Top};
    private readonly ScrollViewer _scroll;
    private readonly TextBlock _status;
    private readonly Border _controls=new(),_footer=new();
    private bool Online=>_state.Tab is "workshop" or "steam";
    private bool Favorites=>_state.Tab=="steam";
    private string Input=>_state.Inputs.GetValueOrDefault(_state.Tab,"").Trim();

    internal WorkshopPicker(SkBuilder b,Selection state,string file,Action back,Action<WallpaperItem> pick)
    {
        _b=b;_state=state;_back=back;_pick=pick;
        _selected=Path.GetFileName(Path.GetDirectoryName(WallpaperLibrary.ProjectFor(file)));
        _status=_b.Text("",13,480,Brush(b.T.Text2),true);
        _status.Margin=new Thickness(2,9,2,6);
        _scroll=new ScrollViewer{Content=_cards,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility=ScrollBarVisibility.Hidden,Focusable=true,Margin=new Thickness(-5,0,-5,0)};
        void Add(UIElement el,GridLength height)
        {
            SetRow(el,RowDefinitions.Count);
            RowDefinitions.Add(new RowDefinition{Height=height});Children.Add(el);
        }
        Add(_controls,GridLength.Auto);Add(_status,GridLength.Auto);
        Add(_scroll,new GridLength(1,GridUnitType.Star));Add(_footer,GridLength.Auto);
        SizeChanged+=(_,e)=>_cards.Columns=e.NewSize.Width<680?2:3;
        _timer.Tick+=(_,_)=>Scan();
        Header();
        Loaded+=(_,_)=>{if(!_disposed){_timer.Start();Scan();}};
        Unloaded+=(_,_)=>Dispose();
    }

    private Button Btn(string label,Action action,SkTone tone=SkTone.Ghost,bool enabled=true)
    {
        var button=_b.Button(label,action,tone,32,enabled:enabled);
        AutomationProperties.SetName(button,label);
        return button;
    }

    private static Grid Line(FrameworkElement left,FrameworkElement right)
    {
        var line=new Grid();
        line.ColumnDefinitions.Add(new ColumnDefinition());
        line.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
        left.VerticalAlignment=right.VerticalAlignment=VerticalAlignment.Center;
        SetColumn(right,1);
        line.Children.Add(left);line.Children.Add(right);
        return line;
    }

    private void Header()
    {
        var rows=new StackPanel();
        var tabs=_b.Segments([(Tr("已安装","Installed"),"installed"),(Tr("本机收藏","Starred"),"starred"),
            (Tr("Steam 收藏","Steam favorites"),"steam"),(Tr("创意工坊","Workshop"),"workshop")],
            _state.Tab,tab=>{
                _search?.Cancel();
                _state.Tab=tab;_state.Page=1;_message="";_remote=null;_submitted="";
                Header();Render(true);
            },true);
        var title=Btn(Tr("‹   返回壁纸","‹   Back"),_back);
        rows.Children.Add(Line(_b.HStack(14,title,_b.Text("Wallpaper Engine",17,640)),tabs));
        var hint=Favorites?Tr("粘贴 Steam 公开个人主页链接或 17 位 ID","Enter a public Steam profile URL or SteamID64"):
            Online?Tr("搜索创意工坊，留空查看热门壁纸","Search the Workshop or leave blank for popular wallpapers"):
                Tr("搜索壁纸名称、编号或粘贴工坊链接","Search by title, item ID or Workshop link");
        var field=_b.Field(hint,Input,s=>{
            _state.Inputs[_state.Tab]=s;
            if(!Online){_state.Page=1;_message="";Render(true);}
        },withSearchIcon:true);
        field.Margin=new Thickness(0,0,10,0);
        var box=((Grid)field.Child).Children.OfType<TextBox>().Single();
        box.MaxLength=240;
        AutomationProperties.SetName(box,hint);
        void Submit()
        {
            if(Online)Search(Input,1);
            else {_state.Page=1;Render(true);}
        }
        box.KeyDown+=(_,e)=>{if(e.Key==Key.Enter){Submit();e.Handled=true;}};
        var buttons=Online
            ?_b.HStack(7,Btn(Favorites?Tr("在 Steam 查看","Open Steam"):Tr("在 Steam 搜索","Open Steam"),
                ()=>OpenSteam(Favorites?Workshop.MyFavorites:Workshop.Browse(Input,1,false,AppSettings.Language!="en")!)),
                Btn(Favorites?Tr("读取收藏","Load favorites"):Tr("搜索","Search"),Submit,SkTone.Primary))
            :_b.HStack(7,Btn(Tr("刷新","Refresh"),()=>Scan(true)),Btn(Tr("创意工坊搜索","Search Workshop"),()=>{
                _state.Inputs["workshop"]=Input;
                _state.Tab="workshop";_state.Page=1;_message="";_remote=null;
                Header();Search(Input,1);
            },SkTone.Primary));
        var bar=Line(field,buttons);
        bar.Margin=new Thickness(0,14,0,0);
        rows.Children.Add(bar);
        if(Favorites)
        {
            var help=Line(_b.Text(Tr("登录后复制浏览器地址栏里带 /id/ 或 /profiles/ 的网址，粘贴到上方。",
                "Sign in, then copy the /id/ or /profiles/ URL from the browser and paste it above."),
                13,480,Brush(_b.T.Text2),true),Btn(Tr("打开我的主页","Open my profile"),OpenProfile));
            help.Margin=new Thickness(2,10,0,0);
            rows.Children.Add(help);
        }
        _controls.Child=rows;
    }

    private void OpenProfile()
    {
        // Use the browser so the user has an address bar. Steam handles login.
        const string url="https://steamcommunity.com/my/";
        try { Process.Start(new ProcessStartInfo(url){UseShellExecute=true})?.Dispose(); }
        catch { _status.Text=Tr("请用浏览器打开 ","Open in your browser  ")+url; }
    }

    private void OpenSteam(string url)
    {
        try
        {
            // Only URLs built by Workshop from the fixed Steam community origin.
            Process.Start(new ProcessStartInfo("steam://openurl/"+url){UseShellExecute=true})?.Dispose();
        }
        catch
        {
            try {Process.Start(new ProcessStartInfo(url){UseShellExecute=true})?.Dispose();}
            catch {_status.Text=Tr("无法打开 Steam，请检查安装。","Could not open Steam.");}
        }
    }

    private async void Scan(bool explicitRefresh=false)
    {
        if(_scanning || _disposed)return;
        _scanning=true;
        var token=_life.Token;
        if(!_loaded || explicitRefresh)_status.Text=Tr("正在更新本地壁纸库…","Updating library…");
        try
        {
            var found=await Task.Run(()=>WallpaperLibrary.Scan(token),token);
            if(token.IsCancellationRequested)return;
            if(!_loaded || explicitRefresh || !found.SequenceEqual(_items))
            {
                _items=found;
                _installed=found.ToDictionary(i=>i.Id);
                _loaded=true;
                if(!Online)_message="";
                Render();
            }
        }
        catch(OperationCanceledException){}
        catch {if(!_disposed)_status.Text=Tr("暂时读不到本地壁纸，请稍后刷新。","Local library unavailable. Refresh to retry.");}
        finally {_scanning=false;}
    }

    private async void Search(string query,int page)
    {
        _search?.Cancel();_search?.Dispose();
        _search=CancellationTokenSource.CreateLinkedTokenSource(_life.Token);
        var token=_search.Token;
        var previous=query==_submitted?_remote:null;
        var previousPage=_state.Page;
        _submitted=query;
        _remote=null;
        _state.Page=page;
        if(Favorites && Workshop.Profile(query)==null)
        {
            _message=Tr("请填公开主页链接。私密收藏可点「在 Steam 查看」。","Use a public profile URL or open private favorites in Steam.");
            Render(true);return;
        }
        _message=Tr("正在读取 Steam…","Loading Steam…");
        Render(true);
        try
        {
            var result=await Workshop.FetchAsync(query,page,Favorites,AppSettings.Language!="en",token);
            if(token.IsCancellationRequested)return;
            _remote=result;
            _message="";
        }
        catch
        {
            if(token.IsCancellationRequested)return;
            if(previous!=null)
            {
                _remote=previous;
                _state.Page=previousPage;
                _message=Tr("这次没连上 Steam，已保留上一页结果。可再次翻页。","Could not reach Steam. Previous results kept. Try again.");
            }
            else _message=Favorites?Tr("未读到公开收藏。可在 Steam 查看，再回「已安装」选图。","No public list available. Open Steam, then check Installed."):
                Tr("暂时读不到工坊，点「在 Steam 搜索」继续。本地壁纸仍可选。","Workshop unavailable. Open Steam or choose an installed wallpaper.");
        }
        Render(true);
    }

    private void Render(bool top=false)
    {
        _pictures?.Cancel();_pictures?.Dispose();
        _pictures=CancellationTokenSource.CreateLinkedTokenSource(_life.Token);
        _cards.Children.Clear();
        if(top)_scroll.ScrollToTop();
        List<WorkshopEntry> entries;
        int pages;
        string note;
        if(Online)
        {
            entries=_remote?.Entries??[];
            pages=_remote?.Pages??1;
            note=_remote==null?Favorites?
                Tr("只读取公开的壁纸收藏，不用登录。私密收藏请在 Steam 查看。","Only public favorites can be loaded. Open Steam for private lists."):
                Tr("输入关键词后搜索。订阅和下载在 Steam 完成，下载后这里会自动更新。","Search here. Subscribe in Steam. New downloads appear automatically."):
                entries.Count==0?Tr("本页没有找到壁纸。","No wallpapers on this page."):
                Tr("下载完成后可直接选用视频和场景。星标只保存在本机。","Choose installed videos or scenes. Stars are local.");
        }
        else
        {
            IEnumerable<WorkshopEntry> list=_state.Tab=="starred"?_stars.Items:
                _items.Select(i=>new WorkshopEntry(i.Id,i.Title,"",i.Type));
            string term=Workshop.ItemId(Input)??Input;
            var matches=list.Where(i=>i.Id.Contains(term,StringComparison.Ordinal) ||
                (_installed.GetValueOrDefault(i.Id)?.Title??i.Title).Contains(term,StringComparison.OrdinalIgnoreCase)).ToList();
            pages=Math.Max(1,(matches.Count+PageSize-1)/PageSize);
            _state.Page=Math.Clamp(_state.Page,1,pages);
            entries=matches.Skip((_state.Page-1)*PageSize).Take(PageSize).ToList();
            note=matches.Count==0?Input.Length>0?Tr("没有匹配的壁纸，试试其他关键词。","No matches. Try another keyword."):
                _state.Tab=="starred"?Tr("点壁纸旁的星星收藏，之后在这里选用。","Star a wallpaper to find it here."):
                Tr("暂未发现视频和场景。请在 Steam 下载，或返回手动选择项目。","Download a scene or video in Steam, or choose a project manually."):
                _state.Tab=="starred"?Tr($"本机收藏 {matches.Count} 张，独立于 Steam 收藏。",$"{matches.Count} local stars, separate from Steam."):
                Tr($"共 {matches.Count} 张视频和场景  ·  最近更新优先  ·  选好后可试放",$"{matches.Count} videos and scenes  ·  Recently updated first  ·  Preview before applying");
        }
        _status.Text=_message.Length>0?_message:note;
        foreach(var entry in entries)_cards.Children.Add(Card(entry,_pictures.Token));
        void Page(int p)
        {
            if(Online)Search(_submitted,p);
            else {_state.Page=p;Render(true);}
        }
        var number=_b.Text(Favorites?_state.Page.ToString():$"{_state.Page}  /  {pages}",13,560,Brush(_b.T.Text2));
        var pager=_b.HStack(10,Btn(Tr("上一页","Previous"),()=>Page(_state.Page-1),enabled:_state.Page>1 && (!Online || _remote!=null)),
            number,Btn(Tr("下一页","Next"),()=>Page(_state.Page+1),enabled:_state.Page<pages));
        var text=_b.Text(Tr("仅用于 Reverie，不改桌面壁纸。","Only changes the Reverie panel."),13,480,Brush(_b.T.Text2),true);
        _footer.Margin=new Thickness(0,10,0,0);
        _footer.Child=Line(text,pager);
    }

    private FrameworkElement Card(WorkshopEntry entry,CancellationToken token)
    {
        var local=_installed.GetValueOrDefault(entry.Id);
        string title=local?.Title??entry.Title;
        string type=local?.Type??entry.Type;
        string kind=type switch{"video"=>Tr("视频","Video"),"scene"=>Tr("场景","Scene"),
            "web" or "preset" or "application"=>Tr("暂不支持","Unsupported"),_=>"Steam"};
        var rows=new StackPanel{Margin=new Thickness(10,10,10,9)};
        string label=local!=null?Tr("用这张","Use this"):Tr("去 Steam","Steam");
        void Select()
        {
            if(local==null){OpenSteam(Workshop.ItemLink(entry.Id));return;}
            _pick(local);
        }
        var img=new Image{Stretch=Stretch.UniformToFill,IsHitTestVisible=false};
        RenderOptions.SetBitmapScalingMode(img,BitmapScalingMode.HighQuality);
        var picture=new Grid{Height=114,Background=Brush(_b.T.Inset)};
        picture.SizeChanged+=(_,e)=>picture.Clip=new RectangleGeometry(new Rect(e.NewSize),12,12);
        var fallback=_b.Text(kind,14,560,Brush(_b.T.Text3));
        fallback.HorizontalAlignment=HorizontalAlignment.Center;
        picture.Children.Add(fallback);picture.Children.Add(img);
        if(_selected==entry.Id)
        {
            var flag=new Border{Background=Brush(_b.T.PanelTop),CornerRadius=new CornerRadius(10),Padding=new Thickness(8,3,8,3),
                HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Top,Margin=new Thickness(7),
                Child=_b.Text(Tr("当前选择","Selected"),12,640)};
            picture.Children.Add(flag);
        }
        var cover=new Button{Content=picture,Template=SkBuilder.SkButtonEmpty(),Cursor=Cursors.Hand,
            HorizontalContentAlignment=HorizontalAlignment.Stretch,Background=Brushes.Transparent,ToolTip=title};
        AutomationProperties.SetName(cover,label+"  ·  "+title+"  ·  "+entry.Id);
        cover.Click+=(_,_)=>Select();
        rows.Children.Add(cover);
        var caption=_b.Text(title,15,640);
        caption.TextTrimming=TextTrimming.CharacterEllipsis;
        caption.ToolTip=title+"  ·  "+entry.Id;
        caption.Margin=new Thickness(2,8,0,6);
        rows.Children.Add(caption);
        var starred=_stars.Has(entry.Id);
        var starText=new TextBlock{Text=starred?"★":"☆",FontSize=20,VerticalAlignment=VerticalAlignment.Center};
        var star=SkButton.Make(starText,()=>{
            if(!_stars.Toggle(entry)){_status.Text=Tr("收藏保存失败，请检查本机存储。","Could not save local favorites.");return;}
            Render();
        },SkTone.Plain,_b.T,32,0,34);
        starText.FontFamily=new FontFamily("Segoe UI Symbol");
        starText.Foreground=Brush(starred?_b.T.Accent:_b.T.Text2);
        star.ToolTip=starred?Tr("取消本机收藏","Unstar"):Tr("加入本机收藏","Star locally");
        AutomationProperties.SetName(star,star.ToolTip+"  ·  "+entry.Id);
        var typeText=_b.Text(kind,13,480,Brush(_b.T.Text2));
        typeText.TextTrimming=TextTrimming.CharacterEllipsis;
        rows.Children.Add(Line(typeText,_b.HStack(3,star,Btn(label,Select,_selected==entry.Id?SkTone.Primary:SkTone.Ghost))));
        var card=_b.Group(rows);
        card.Margin=new Thickness(5);
        var path=local?.Preview??entry.Preview;
        if(path.Length>0)LoadPicture(img,path,local?.PreviewStamp,token);
        return card;
    }

    private async void LoadPicture(Image image,string path,long? stamp,CancellationToken token)
    {
        try
        {
            var key=(path,stamp??0);
            if(_covers.TryGetValue(key,out var cached)){image.Source=cached;return;}
            var source=await Task.Run(async ()=>
            {
                var bitmap=await Workshop.Thumbnail(path,stamp.HasValue,token).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                return CacheableCover(bitmap);
            },token);
            if(token.IsCancellationRequested || source==null)return;
            // Keep recently viewed covers only while this subpage is open.
            if(!_covers.ContainsKey(key))
            {
                if(_coverOrder.Count>=36)_covers.Remove(_coverOrder.Dequeue());
                _coverOrder.Enqueue(key);
            }
            _covers[key]=source;
            image.Source=source;
        }
        catch(Exception ex)
        {
            // Broken or missing covers should not prevent selection.
            Debug.WriteLine("Wallpaper thumbnail unavailable: "+ex.GetType().Name);
        }
    }

    // A cached BitmapImage retains StreamSource even with OnLoad. Holding a
    // disposed MemoryStream can pin an entire animated GIF for a small tile.
    internal static BitmapSource? CacheableCover(BitmapSource? source)
    {
        if (source is not BitmapImage { StreamSource: MemoryStream }) return source;
        var pixels = new WriteableBitmap(source);
        pixels.Freeze();
        return pixels;
    }

    public void Dispose()
    {
        if(_disposed)return;
        _disposed=true;
        _timer.Stop();
        _life.Cancel();_life.Dispose();
        _pictures?.Dispose();_search?.Dispose();
        _covers.Clear();
        _coverOrder.Clear();
    }
}
