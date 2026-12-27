using System.IO;
using System.Text;

namespace ReverieWin.Services;

// A preview owns only a profile's layout. Never serialize the host's settings or data.
internal sealed class PanelDraft
{
    internal readonly BoardSettings Baseline;
    internal readonly BoardProfile Profile;
    internal BoardSettings Current { get; private set; }
    private readonly List<BoardSettings> undo=[], redo=[];
    internal bool Dirty => !Baseline.Same(Current);
    internal bool CanUndo => undo.Count>0;
    internal bool CanRedo => redo.Count>0;

    internal PanelDraft(BoardSettings saved, BoardProfile profile)
    {
        Baseline=saved.Clone();
        Current=saved.Clone();
        Profile=profile;
    }

    internal bool Set(BoardSettings next)
    {
        if (next.Same(Current) || !BoardDocument.ValidateAll(next)) return false;
        undo.Add(Current);
        if(undo.Count>40)undo.RemoveAt(0);
        redo.Clear();
        Current=next;
        return true;
    }

    internal void Step(bool forward)
    {
        var from=forward ? redo : undo;
        if(from.Count==0)return;
        (forward ? undo : redo).Add(Current);
        Current=from[^1];
        from.RemoveAt(from.Count-1);
    }

    internal BoardSettings? Change(string pageId,string widgetId,int dx,int dy,ResizeAxis? axis, bool leading)
    {
        if(dx==0 && dy==0)return null;
        var layout=Current.EditLayout(Profile);
        var page=layout.Pages.Find(p=>p.Id==pageId);
        var widget=page?.Widgets.Find(w=>w.Id==widgetId);
        if(page==null || widget==null || AmbientPlan.IsSpecial(page))return null;
        var grid=layout.Grid;
        var start=widget.Slot;
        if(axis is {} edge)
        {
            int change=edge==ResizeAxis.Horizontal ? dx : dy;
            int span=edge==ResizeAxis.Horizontal ? start.ColSpan : start.RowSpan;
            widget.Slot=BoardStudio.ResizedSlot(widget,span+(leading ? -change : change),edge,leading,grid,page.Widgets);
        }
        else
        {
            var slot=start.Clone();
            slot.Col=Math.Clamp(start.Col+dx,0,grid.Columns-start.ColSpan);
            slot.Row=Math.Clamp(start.Row+dy,0,grid.Rows-start.RowSpan);
            var drop=grid.Drop(widget,slot,page.Widgets);
            if(drop==null)return null;
            if(drop.IsSwap && drop.OtherNewSlot is {} other)
                page.Widgets.Single(w=>w.Id==drop.SwappedId).Slot=other;
            widget.Slot=drop.NewSlot;
        }
        if(widget.Slot.Same(start))return null;
        page.TrackMode=BoardTrackMode.grid;
        var next=Current.Clone();
        next.Save(layout,Profile);
        return BoardDocument.ValidateAll(next) ? next : null;
    }

    // Isolate presets by aspect ratio. Loading one does not replace the other profiles.
    internal string Folder=>Path.Combine(AppSettings.FolderPath,"Simulator",Profile.ToString());
    internal string Slot(int index)
    {
        if(index is <0 or >3) throw new ArgumentOutOfRangeException(nameof(index));
        return Path.Combine(Folder,$"layout-{index}.json");
    }
    internal bool SaveSlot(int index)
    {
        var layout=Current.EditLayout(Profile);
        var document=new BoardSettings();
        document.Custom[BoardSettings.Key(Profile)]=layout;
        string? code=document.Code();
        if(code==null || !layout.Valid(Profile) || ParseLayout(code,Profile) is not {} back || !layout.Same(back))return false;
        var target=Slot(index);
        var tmp=target+"."+Guid.NewGuid().ToString("N")+".tmp";
        try
        {
            Directory.CreateDirectory(Folder);
            File.WriteAllText(tmp,code,new UTF8Encoding(false));
            File.Move(tmp,target,true);
            return true;
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){return false;}
        finally {try { if(File.Exists(tmp))File.Delete(tmp); }catch(IOException){}catch(UnauthorizedAccessException){}}
    }
    private static BoardLayout? ParseLayout(string text,BoardProfile profile)
    {
        var board=BoardDocument.ParseShareCode(text);
        return board?.Custom.GetValueOrDefault(BoardSettings.Key(profile));
    }
    internal bool LoadSlot(int index)
    {
        try
        {
            var file=new FileInfo(Slot(index));
            if(!file.Exists || file.Length>BoardDocument.ImportMaxBytes)return false;
            var layout=ParseLayout(File.ReadAllText(file.FullName),Profile);
            if(layout==null || !layout.Valid(Profile))return false;
            var next=Current.Clone();
            next.Save(layout,Profile);
            return next.Same(Current) || Set(next);
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or ArgumentException){return false;}
    }
}
