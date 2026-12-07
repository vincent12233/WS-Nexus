using System;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Controls;

namespace WSNexus;

// A read receipt covers only the snapshot rendered in the foreground at the end of its list.
internal sealed class InboxReadViewport
{
    private readonly ListView list;
    private readonly Func<string,string,bool> ownsView;
    private readonly Action<string> report;
    // Private conversations clear locally and return the WhatsApp keys so the phone shows the same read state.
    private readonly Func<string,string,long,string[]>? readPrivate;
    private readonly Action<string,string,string[]>? receipt;
    private ScrollViewer? scroll;
    private (string Account,string Peer,long Through)? snapshot;
    private bool queued;
    // A COM-launched window can gain foreground after its last layout/activation callback.
    // Only keep this check alive while an already rendered unread snapshot is outstanding.
    private readonly Microsoft.UI.Xaml.DispatcherTimer pendingRead=new(){Interval=TimeSpan.FromMilliseconds(650)};

    internal InboxReadViewport(ListView list,Func<string,string,bool> ownsView,Action<string> report,
        Func<string,string,long,string[]>? readPrivate=null,Action<string,string,string[]>? receipt=null)
    {
        this.list=list;
        this.ownsView=ownsView;
        this.report=report;
        this.readPrivate=readPrivate;
        this.receipt=receipt;
        pendingRead.Tick+=(_,_)=>{
            if(!list.IsLoaded || snapshot==null){pendingRead.Stop();return;}
            // Re-discover the scroll container on every tick: a dropped low-priority callback must not
            // leave the snapshot waiting forever with no viewer attached.
            CheckAfterLayout();
        };
        list.Loaded+=(_,_)=>{if(snapshot!=null){pendingRead.Start();CheckAfterLayout();}};
        list.Unloaded+=(_,_)=>{
            if(scroll!=null)scroll.ViewChanged-=Scrolled;
            scroll=null;
            Forget();
        };
    }

    internal bool AtEnd=>list.IsLoaded && list.ActualHeight>0 && scroll is {ViewportHeight:>0}
        && scroll.ScrollableHeight-scroll.VerticalOffset<=2;
    // Read state shown in check failures; it explains why a receipt did not clear the unread count.
    internal string DebugState=>$"loaded={list.IsLoaded} height={list.ActualHeight:F0} items={list.Items.Count} "+
        $"active={App.ChatWindowActive} scroll={(scroll==null?"none":$"vh={scroll.ViewportHeight:F0} sh={scroll.ScrollableHeight:F0} off={scroll.VerticalOffset:F0}")} "+
        $"through={(snapshot==null?"none":snapshot.Value.Through.ToString())} queued={queued}";

    private void Forget()
    {
        if(snapshot!=null)list.LayoutUpdated-=LayoutReady;
        snapshot=null;
        pendingRead.Stop();
    }

    internal void Rendered(string account,string peer,long through)
    {
        if(through<=0)Forget();
        else{
            if(snapshot==null)list.LayoutUpdated+=LayoutReady;
            snapshot=(account,peer,through);
            if(list.IsLoaded && !pendingRead.IsEnabled)pendingRead.Start();
        }
        CheckAfterLayout();
    }

    private void LayoutReady(object? sender,object args)
    {
        if(snapshot is {} seen && ownsView(seen.Account,seen.Peer) && (scroll==null || AtEnd))CheckAfterLayout();
    }

    private void CheckAfterLayout()
    {
        if(queued || (snapshot==null && scroll!=null))return;
        queued=list.DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low,()=>{
            queued=false;
            if(!list.IsLoaded)return;
            var current=CustomerCenter.FindScroll(list);
            if(scroll!=current){
                if(scroll!=null)scroll.ViewChanged-=Scrolled;
                scroll=current;
                if(scroll!=null)scroll.ViewChanged+=Scrolled;
            }
            ReadVisible();
        });
    }
    private void Scrolled(object? sender,ScrollViewerViewChangedEventArgs args)
    {
        if(!args.IsIntermediate)ReadVisible();
    }

    private void ReadVisible()
    {
        if(snapshot is not {} seen || !AtEnd || !ownsView(seen.Account,seen.Peer))return;
        Forget();
        try{
            if(readPrivate==null){CrmStore.Current.ReadThrough(seen.Account,seen.Peer,seen.Through);return;}
            var keys=readPrivate(seen.Account,seen.Peer,seen.Through);
            if(keys.Length>0)receipt?.Invoke(seen.Account,seen.Peer,keys);
        }
        catch(Microsoft.Data.Sqlite.SqliteException e){report("未读数量暂时无法更新 · "+e.Message);}
    }
}
