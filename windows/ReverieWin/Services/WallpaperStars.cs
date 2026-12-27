using System.IO;
using System.Text.Json;

namespace ReverieWin.Services;

// Bookmarks belong to the local user, independently of any uncommitted layout or Steam account.
internal sealed class WallpaperStars
{
    private readonly string _file=Path.Combine(AppSettings.FolderPath,"wallpaper-stars.json");
    private readonly Dictionary<string,WorkshopEntry> _items=new();
    internal IEnumerable<WorkshopEntry> Items=>_items.Values.Reverse();
    internal bool Has(string id)=>_items.ContainsKey(id);
    private readonly bool _readOnly;
    internal WallpaperStars()
    {
        try
        {
            if(!File.Exists(_file))return;
            if(new FileInfo(_file).Length>4194304)throw new InvalidDataException();
            foreach(var item in JsonSerializer.Deserialize<List<WorkshopEntry>>(File.ReadAllBytes(_file))!)
                if(Workshop.IsId(item.Id) && item.Title!=null && item.Type!=null && item.Preview!=null)
                    _items[item.Id]=item;
        }
        catch { _readOnly=true; }
    }

    internal bool Toggle(WorkshopEntry item)
    {
        if(_readOnly || !Workshop.IsId(item.Id))return false;
        var entries=new Dictionary<string,WorkshopEntry>(_items);
        if(!entries.Remove(item.Id))
            entries.Add(item.Id,item with {Preview=Workshop.TrustedImage(item.Preview)?item.Preview:""});
        string temp=_file+"."+Guid.NewGuid().ToString("N")+".tmp";
        try
        {
            var bytes=JsonSerializer.SerializeToUtf8Bytes(entries.Values);
            if(bytes.Length>4194304)return false;
            Directory.CreateDirectory(AppSettings.FolderPath);
            File.WriteAllBytes(temp,bytes);
            File.Move(temp,_file,true);
            _items.Clear();
            foreach(var pair in entries)_items.Add(pair.Key,pair.Value);
            return true;
        }
        catch { return false; }
        finally {try { File.Delete(temp); } catch {}}
    }
}
