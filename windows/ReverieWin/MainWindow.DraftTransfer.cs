using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Windows;
using ReverieWin.Services;

namespace ReverieWin;

// Only the regular app can commit a draft, through its existing Apply button.
// The envelope is short-lived, restricted to a fixed local path and contains no credentials.
internal sealed record StudioTransfer(int Width,int Height,string Page,string Layout,string Source)
{
    internal const string Signal=@"Local\ReverieWin.ReceiveLayout.v1";
    private static string Pending=>Path.Combine(AppSettings.FolderPath,"Simulator","studio.pending");
    internal static string Revision()=>Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
        Encoding.UTF8.GetBytes(AppSettings.BoardLayout ?? "")));

    internal void Publish()
    {
        var bytes=JsonSerializer.SerializeToUtf8Bytes(this);
        if (bytes.Length>3*BoardDocument.ImportMaxBytes)throw new IOException();
        Directory.CreateDirectory(Path.GetDirectoryName(Pending)!);
        var tmp=Pending+"."+Guid.NewGuid().ToString("N");
        try
        {
            File.WriteAllBytes(tmp,bytes);
            File.Move(tmp,Pending,true);
        }
        finally {if(File.Exists(tmp))File.Delete(tmp);}
    }

    internal static StudioTransfer? Take()
    {
        try
        {
            var file=new FileInfo(Pending);
            if (!file.Exists || file.Length>3*BoardDocument.ImportMaxBytes ||
                DateTime.UtcNow-file.LastWriteTimeUtc>TimeSpan.FromMinutes(1))return null;
            var raw=File.ReadAllBytes(Pending);
            File.Delete(Pending);
            var item=JsonSerializer.Deserialize<StudioTransfer>(raw);
            if(item==null || !SimulatorSession.Sizes.Contains((item.Width,item.Height)) ||
                string.IsNullOrEmpty(item.Layout) || item.Page==null)return null;
            return item;
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or JsonException){return null;}
    }
}

public partial class MainWindow
{
    private void ListenForDraft()
    {
        if(_simulator || _shotPath!=null || _settingsShot!=null)return;
        try
        {
            var signal=new EventWaitHandle(false,EventResetMode.AutoReset,StudioTransfer.Signal);
            var wait=ThreadPool.RegisterWaitForSingleObject(signal,(_,_)=>Dispatcher.InvokeAsync(()=>{
                if(_closingPanel || StudioTransfer.Take() is not {} pending)return;
                OpenSettings();
                _settingsWindow?.ReceiveDraft(pending);
            }),null,Timeout.Infinite,false);
            Closed+=(_,_)=>{wait.Unregister(null);signal.Dispose();};
        }
        catch(Exception ex) when(ex is UnauthorizedAccessException or IOException or WaitHandleCannotBeOpenedException){ }
    }

    private void SendDraft()
    {
        if(_simulation is not {Live:true} s || _draftPanel is not {} draft || !draft.Dirty)return;
        if(!AppSettings.SavedBoard(out var saved) || saved!=AppSettings.BoardLayout)
        {
            RefreshDraft(Sk.Tr("正式版有更新。请先存入方案，退出同步后再载入。","Saved layout changed. Save a preset, exit, sync and reload."));
            return;
        }
        var code=draft.Current.Code();
        if(code==null || BoardDocument.ParseShareCode(code) is not {} parsed || !parsed.Same(draft.Current)
            || !BoardDocument.ValidateAll(parsed))
        {
            RefreshDraft(Sk.Tr("版式无法导入，请检查大小和积木位置","Check layout size and widget positions."));
            return;
        }
        try
        {
            if(EventWaitHandle.TryOpenExisting(StudioTransfer.Signal,out var signal))
            {
                using(signal)
                {
                    new StudioTransfer(s.Width,s.Height,_boardPage?.Id ?? "",code,StudioTransfer.Revision()).Publish();
                    signal.Set();
                }
                RefreshDraft(Sk.Tr("请到工作台确认并应用，试排已保留","Review and apply in Studio. Draft retained."));
                return;
            }
            if (MessageBox.Show(this,Sk.Tr("当前正式版没有直连工作台。要复制版式码并打开原设置吗？这会替换剪贴板内容。\n\n在「版式工作台」点「…」→「导入版式码」，粘贴后核对，再点「应用到副屏」。",
                "Direct transfer is unavailable. Copy the layout code and open settings? This replaces your clipboard.\n\nIn Studio choose … → Import layout code, paste, review and apply."),"Reverie",
                MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
            Clipboard.SetText(code);
            RefreshDraft(Sk.Tr("已复制，工作台 → … → 导入版式码","Copied. Studio → … → Import layout code"));
            OpenOriginalSettings();
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or System.Runtime.InteropServices.ExternalException)
        {
            RefreshDraft(Sk.Tr("未能送出，试排已保留","Transfer failed. Draft kept."));
        }
    }
}

public partial class SettingsWindow
{
    internal bool ReceiveDraft(StudioTransfer item)
    {
        if(AppSettings.Simulation || !IsEnabled || item.Source!=StudioTransfer.Revision() ||
            _studioDraft!=null && !_studioDraft.Same(StudioApplied()) ||
            item.Layout.Length>BoardDocument.ImportMaxBytes || BoardDocument.ParseShareCode(item.Layout) is not {} parsed ||
            !BoardDocument.ValidateAll(parsed))
        {
            MessageBox.Show(this,Sk.Tr("工作台有未保存的改动、版式已更新或无法导入。已保留原内容，请检查后重新试排。",
                "The current layout changed or this draft is unavailable. Existing work was kept."),"Reverie");
            return false;
        }
        var profile=BoardCanvas.FromScreen(item.Width,item.Height).Profile;
        var current=StudioApplied();
        if(current.PresetValue!=parsed.PresetValue)return false;
        // Apply only the edited profile, leaving all other drafts and saved layouts intact.
        var next=current.Clone();
        next.Save(parsed.EditLayout(profile),profile);
        if(!BoardDocument.ValidateAll(next))return false;
        if (_pane!=SettingsPane.Studio && MessageBox.Show(this,Sk.Tr("要切换到版式工作台查看这份试排吗？当前页面尚未保存的输入可能丢失。",
            "Switch to Studio to review this draft? Unsaved input on the current page may be lost."),"Reverie",
            MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return false;
        _pane=SettingsPane.Studio;
        _studioScreen=profile.ToString();
        _studioDraft??=current;
        StudioEdit(next);
        _studioPageId=item.Page;
        _studioSelected=null;
        _studioNotice=Sk.Tr("来自模拟器，确认后点「应用到副屏」","From simulator. Review, then apply.");
        RebuildAll();
        return true;
    }
}
