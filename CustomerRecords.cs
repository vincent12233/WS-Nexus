using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace WSNexus;

internal sealed record PendingVisit(long TaskId,int CustomerId,string Title,string Due);

public sealed partial class CustomerCenter
{
    // Each page fits inside the existing detail scroll viewer, including in stacked layout.
    internal event Action<string,string>? ThirdChatRequested;
    private const int RecordsPerPage=6;
    private sealed record CustomerRecord(string Title,string Detail,Entry? Entry=null,long? TaskId=null,string? ChatAccount=null);
    private CancellationTokenSource? recordsRequest;
    private int recordsPage;
    internal Task RecordsReady {get;private set;}=Task.CompletedTask;

    private PendingVisit? pendingVisit;
    private Action? returnAfterVisit;

    internal void SetPendingVisit(PendingVisit? visit=null,Action? restore=null)
    {
        pendingVisit=visit;
        returnAfterVisit=restore;
        VisitOrigin.Visibility=visit==null?Visibility.Collapsed:Visibility.Visible;
        if(visit==null)return;
        VisitOriginLabel.Text=visit.Title;
        VisitOriginDate.Text="待办 #"+visit.TaskId+" · 到期 "+visit.Due;
    }

    private async Task<bool> SaveProfileVisit(int customer,long? task=null)
    {
        var source=pendingVisit;
        if(source?.CustomerId==customer)task??=source.TaskId;
        bool saved=await WorkspaceForms.FollowUp(this,customer,task);
        if(saved && source!=null && ReferenceEquals(source,pendingVisit) && source.CustomerId==customer && task==source.TaskId)
            returnAfterVisit?.Invoke();
        return saved;
    }

    private void UpdateRecordFlags(Customer customer)=>RecordFlags.Text=(customer.Active,customer.Vip) switch{
        (true,true)=>"热聊 · VIP",(true,false)=>"热聊",(false,true)=>"VIP",_=>""
    };
    internal void ShowFollowUpRecords()=>RecordArea.SelectedIndex=5;
    private void ChangeRecordArea(object sender,SelectionChangedEventArgs e)
    {
        recordsPage=0;
        RefreshCustomerRecords();
    }
    private void PageRecords(object sender,RoutedEventArgs e)
    {
        recordsPage=Math.Max(0,recordsPage+(ReferenceEquals(sender,RecordNext)?1:-1));
        RefreshCustomerRecords();
    }
    private void RefreshCustomerRecords()
    {
        recordsRequest?.Cancel();
        if(RecordArea==null || RecordBody==null)return;
        int area=RecordArea.SelectedIndex;
        ArchiveBody.Visibility=area<=0?Visibility.Visible:Visibility.Collapsed;
        RecordBody.Visibility=area>0?Visibility.Visible:Visibility.Collapsed;
        if(area<=0 || !DetailsOpen || editing is not int owner)return;
        RecordsReady=LoadCustomerRecords(owner,area,recordsPage);
    }
    private static (CustomerRecord[] Rows,bool More,int Page) ReadCustomerRecords(int owner,int area,int page,CancellationToken token)
    {
        var store=CrmStore.Current;
        if(area==6){
            var rows=store.Query(token,"""
                SELECT title,detail,stamp,account FROM (
                    SELECT h.action title,h.detail detail,h.at stamp,h.id seq,NULL account FROM history h JOIN reporting_customer c ON c.id=h.customer_id WHERE c.id=$p0 AND h.action='三方跟进'
                    UNION ALL SELECT coalesce(p.value,m.account)||' · '||m.direction,m.body,m.at,m.id,m.account FROM message m JOIN reporting_customer c ON c.phone=m.phone
                    JOIN preference lane ON lane.name='ws.third/'||m.account AND lane.value='1' LEFT JOIN preference p ON p.name='ws.assistant/'||m.account
                    WHERE c.id=$p0 AND NOT EXISTS(SELECT 1 FROM disabled_account d WHERE d.name=m.account))
                ORDER BY stamp DESC,seq DESC LIMIT $p1 OFFSET $p2
                """,owner,RecordsPerPage+1,(long)page*RecordsPerPage);
            return (rows.Take(RecordsPerPage).Select(r=>new CustomerRecord(r[0],DateTimeOffset.Parse(r[2]).ToLocalTime().ToString("yyyy-MM-dd HH:mm")+" · "+r[1],ChatAccount:r[3].Length>0?r[3]:null)).ToArray(),rows.Length>RecordsPerPage,page);
        }
        if(area==5)
        {
            // Open tasks first, then completed tasks and recorded visits in descending date order.
            var data=store.Query(token,"""
                SELECT kind,key,title,detail,stamp FROM (
                    SELECT CASE t.done WHEN 0 THEN 0 ELSE 2 END kind,t.id key,t.title title,
                        CASE t.done WHEN 0 THEN '待跟进' ELSE '已完成' END || COALESCE(' · '||l.ref,'') detail,t.due stamp
                    FROM task t JOIN current_customer c ON c.id=t.customer_id LEFT JOIN task_entry l ON l.task_id=t.id WHERE c.id=$p0
                    UNION ALL SELECT 1,h.id,'回访记录',h.detail || COALESCE(' · '||l.ref,''),h.at FROM history h JOIN current_customer c ON c.id=h.customer_id LEFT JOIN history_entry l ON l.history_id=h.id
                        WHERE c.id=$p0 AND h.action='回访记录')
                ORDER BY (kind<>0),CASE WHEN kind=0 THEN stamp END,stamp DESC,kind,key DESC LIMIT $p1 OFFSET $p2
                """,owner,RecordsPerPage+1,(long)page*RecordsPerPage);
            var records=data.Take(RecordsPerPage).Select(r=>{
                string stamp=r[0]=="1" && DateTimeOffset.TryParse(r[4],out var date)?date.ToLocalTime().ToString("yyyy-MM-dd HH:mm"):r[4];
                return new CustomerRecord(r[2],stamp+" · "+r[3],TaskId:r[0]=="0"?long.Parse(r[1]):null);
            }).ToArray();
            return (records,data.Length>RecordsPerPage,page);
        }
        var category=(Section)(area+2);
        var dataPage=store.ReadDirectory(category,"",0,0,page,RecordsPerPage,token,customerId:owner);
        var entries=dataPage.Rows.Select(row=>{
            var e=row.Entry!;
            var amount=e.AmountMinor is long minor?$" · {e.Currency} {minor/100m:N2}":"";
            return new CustomerRecord(e.Detail.Length==0?e.Reference:e.Detail,
                e.Date+" · "+e.Status+amount+"\n"+e.Reference,e);
        }).ToArray();
        return (entries,(dataPage.Index+1)*RecordsPerPage<dataPage.Total,dataPage.Index);
    }
    private async Task LoadCustomerRecords(int owner,int area,int page)
    {
        using var request=new CancellationTokenSource();
        recordsRequest=request;
        RecordItems.Children.Clear();
        RecordCount.Text="正在读取…";
        RecordAdd.Visibility=RecordPages.Visibility=Visibility.Collapsed;
        try
        {
            var result=await Task.Run(()=>ReadCustomerRecords(owner,area,page,request.Token),request.Token);
            if(request.IsCancellationRequested || editing!=owner || RecordArea.SelectedIndex!=area || !DetailsOpen)return;
            if(result.Page>0 && result.Rows.Length==0){recordsPage=0;await LoadCustomerRecords(owner,area,0);return;}
            recordsPage=result.Page;
            foreach(var record in result.Rows)
            {
                var panel=new StackPanel{Spacing=3};
                panel.Children.Add(new TextBlock{Text=record.Title,Style=(Style)Application.Current.Resources["NexusPanelTitle"],TextWrapping=TextWrapping.Wrap,IsTextSelectionEnabled=true});
                panel.Children.Add(new TextBlock{Text=record.Detail,TextWrapping=TextWrapping.Wrap,IsTextSelectionEnabled=true});
                if(record.ChatAccount is string account && original is {} person && CrmStore.Current.CanOpenChat(account,person.Number)){
                    var open=new Button{Content="打开三方私聊"};
                    open.Click+=(_,_)=>{if(editing==owner && CrmStore.Current.CanOpenChat(account,person.Number))ThirdChatRequested?.Invoke(account,person.Number);};
                    panel.Children.Add(open);
                }
                if(record.Entry!=null || record.TaskId!=null)
                {
                    var action=new Button{Content=record.Entry!=null?"查看与编辑登记":"登记此次回访",Tag=record};
                    AutomationProperties.SetName(action,action.Content+" · "+(record.Entry?.Reference??record.Title));
                    action.Click+=async (_,_)=>await EditCustomerRecord(owner,area,record);
                    panel.Children.Add(action);
                }
                RecordItems.Children.Add(panel);
            }
            RecordCount.Text=result.Rows.Length==0?"此客户暂无"+RecordArea.SelectedItem+"。":
                $"第 {recordsPage+1} 页 · 本页 {result.Rows.Length} 条";
            RecordPrev.IsEnabled=recordsPage>0;RecordNext.IsEnabled=result.More;
            RecordPages.Visibility=recordsPage>0 || result.More?Visibility.Visible:Visibility.Collapsed;
            RecordAdd.Content=area==6?"记录三方跟进":area==5?"登记回访":"新增"+LedgerCatalog.Name((Section)(area+2))+"登记";
            RecordAdd.Visibility=(area is 2 or 3) && result.Rows.Length>0?Visibility.Collapsed:Visibility.Visible;
        }
        catch(Exception) when(request.IsCancellationRequested){}
        catch(Exception error){RecordCount.Text="记录读取失败 · "+error.GetBaseException().Message;}
        finally{if(ReferenceEquals(recordsRequest,request))recordsRequest=null;}
    }
    private async void AddCustomerRecord(object sender,RoutedEventArgs e)
    {
        if(editing is int owner && RecordArea.SelectedIndex>0)await EditCustomerRecord(owner,RecordArea.SelectedIndex,null);
    }
    private async Task EditCustomerRecord(int owner,int area,CustomerRecord? record)
    {
        if(editing!=owner || RecordArea.SelectedIndex!=area || !DetailsOpen)return;
        try
        {
            if(area==6){
                var accounts=CrmStore.Current.AssistantAccounts().Where(a=>a.ThirdParty).ToArray();
                if(accounts.Length==0){await WorkspaceForms.Notice(this,"请先在消息工作台的三方私聊中添加账号。");return;}
                var picker=new ComboBox{Header="跟进账号",ItemsSource=accounts,SelectedIndex=0,DisplayMemberPath="Label"};
                var notes=new TextBox{Header="跟进记录",AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,MaxLength=2000};
                if(await WorkspaceForms.Form(this,"记录三方跟进","保存",()=>{
                    if(editing!=owner)throw new InvalidOperationException("当前客户已变更。");
                    CrmStore.Current.AddThirdFollowUp(owner,((CrmStore.AssistantAccount)picker.SelectedItem).Key,notes.Text);
                },picker,notes)){recordsPage=0;RefreshCustomerRecords();}
                return;
            }
            bool saved=area==5?await SaveProfileVisit(owner,record?.TaskId):
                record?.Entry is {} entry?await WorkspaceForms.EditEntryStatus(this,entry):
                await WorkspaceForms.EditCustomerLedger(this,owner,(Section)(area+2));
            if(!saved || Visibility!=Visibility.Visible || editing!=owner || RecordArea.SelectedIndex!=area)return;
            // Adding starts at the top; editing an existing record keeps the page the user came from.
            if(record==null)recordsPage=0;
            if(selectedEntry!=null && record?.Entry?.Reference==selectedEntry.Reference)
                selectedEntry=CrmStore.Current.FindEntry(selectedEntry.Reference);
            if(area==5)ShowLastFollowUp(owner);
            RefreshDirectory();
        }
        catch(Exception error){await WorkspaceForms.Notice(this,error.GetBaseException().Message);}
    }
}
