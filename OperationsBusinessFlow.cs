using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace WSNexus;

public sealed partial class OperationsPage
{
    private Entry? taskEntry,requestedTaskEntry;
    private string? journalReturn;
    private AppBarButton? taskOriginal,taskHistory;

    private Entry VisibleEntry(string reference)
    {
        if(Store.FindEntry(reference) is {} entry && Store.Query("SELECT id FROM reporting_customer WHERE id=$p0",entry.CustomerId).Length>0)return entry;
        throw new InvalidOperationException("这笔登记已无法查看，请刷新。");
    }
    private Entry SelectedTaskEntry()=>VisibleEntry(Selected().EntryReference??throw new InvalidOperationException("这条跟进属于客户，没有关联原单。"));

    internal void SelectBusinessEntry(string reference)
    {
        if(Items.Items.OfType<ActivityItem>().FirstOrDefault(r=>r.Key==reference) is {} row){Items.SelectedItem=row;return;}
        ReturnToJournal(reference);
    }

    private void OpenEntryTasks(Entry entry)
    {
        requestedTaskEntry=entry;
        try{CenterPageRequested?.Invoke(CenterPage.Find("跟进任务","待跟进"));}
        finally{requestedTaskEntry=null;}
    }
    private void ReturnToJournal(string reference)
    {
        journalReturn=reference;
        try{CenterPageRequested?.Invoke(CenterPage.Find("数据中心","业务流水"));}
        finally{journalReturn=null;}
    }
    private Task PlanEntryTask(Entry entry)=>WorkspaceForms.NewTask(this,entry.CustomerId,fixedCustomer:true,reference:entry.Reference);

    private void SyncBusinessSelection()
    {
        var row=Items.SelectedItem as ActivityItem;
        if(taskOriginal!=null)taskOriginal.IsEnabled=row?.EntryReference!=null;
        if(taskHistory!=null)taskHistory.IsEnabled=row?.EntryReference!=null;
        if(linkRunEntry!=null)linkRunEntry.IsEnabled=SelectedRun() is {Done:false,Reference:null};
        if(module=="数据中心" && tab=="业务流水" && center=="业务管理" && row!=null){
            ContextHeading.Text="当前原单";
            ContextMetric.Text=row.Title.Split("  ·  ")[0];
            ContextFacts.Text=row.Title+"\n"+row.Detail;
        }
    }

    private async Task ShowEntryHistory(Entry entry)
    {
        const int size=8;
        var records=new StackPanel{Spacing=12};
        var previous=new Button{Content="上一页"};
        var next=new Button{Content="下一页"};
        var count=new TextBlock{VerticalAlignment=VerticalAlignment.Center};
        var pages=new StackPanel{Orientation=Orientation.Horizontal,Spacing=8};
        pages.Children.Add(previous);pages.Children.Add(count);pages.Children.Add(next);
        var content=new StackPanel{Spacing=10};
        content.Children.Add(new TextBlock{Text=LedgerCatalog.Name(entry.Section)+" · "+entry.Detail+"\n"+entry.Reference,IsTextSelectionEnabled=true,TextWrapping=TextWrapping.Wrap});
        content.Children.Add(new ScrollViewer{Content=records,MaxHeight=330});
        content.Children.Add(pages);
        int page=0;
        async Task Load(int index)
        {
            previous.IsEnabled=next.IsEnabled=false;
            var rows=await Task.Run(()=>Store.EntryHistory(entry,index,size));
            records.Children.Clear();
            foreach(var r in rows.Take(size)){
                var time=DateTimeOffset.TryParse(r[0],out var when)?when.ToLocalTime().ToString("yyyy-MM-dd HH:mm"):r[0];
                var item=new StackPanel{Spacing=3};
                item.Children.Add(new TextBlock{Text=r[1]+" · "+time,FontWeight=Microsoft.UI.Text.FontWeights.SemiBold});
                string detail=r[2];
                if(detail.StartsWith(entry.Reference+" / ",StringComparison.Ordinal))detail=detail[(entry.Reference.Length+3)..];
                item.Children.Add(new TextBlock{Text=detail,TextWrapping=TextWrapping.Wrap,IsTextSelectionEnabled=true});
                records.Children.Add(item);
            }
            if(rows.Length==0)records.Children.Add(new TextBlock{Text="此单暂无登记变更或回访记录。"});
            page=index;count.Text="第 "+(page+1)+" 页";
            previous.IsEnabled=page>0;next.IsEnabled=rows.Length>size;
            pages.Visibility=page>0||next.IsEnabled?Visibility.Visible:Visibility.Collapsed;
        }
        async void Move(object sender,RoutedEventArgs args)
        {
            try{await Load(page+(ReferenceEquals(sender,next)?1:-1));}
            catch(Exception ex){count.Text="读取失败 · "+ex.GetBaseException().Message;previous.IsEnabled=page>0;next.IsEnabled=true;}
        }
        previous.Click+=Move;next.Click+=Move;
        await Load(0);
        var dialog=new ContentDialog{XamlRoot=XamlRoot,RequestedTheme=ActualTheme,Title="本单历程",Content=content,
            PrimaryButtonText="登记本单回访",CloseButtonText="关闭"};
        if(await dialog.ShowAsync()==ContentDialogResult.Primary)
            await WorkspaceForms.FollowUp(this,entry.CustomerId,reference:entry.Reference);
    }
}
