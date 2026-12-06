using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml.Controls;

namespace WSNexus;

internal sealed record GroupNotice(string Account,string Group,string EventId,int CustomerId)
{
    internal string ListKey=>System.Text.Json.JsonSerializer.Serialize(new[]{Account,Group,EventId});
}

public sealed partial class OperationsPage
{
    internal event Action<string,string,int>? GroupRequested;
    internal event Action<GroupNotice>? NoticeEventRequested;
    private GroupNotice? overviewNoticeOrigin;
    internal void ReturnToNotices(GroupNotice notice)
    {
        var state=Store.Query("SELECT handled FROM member_notice WHERE account=$p0 AND group_id=$p1 AND event_id=$p2",
            notice.Account,notice.Group,notice.EventId).SingleOrDefault();
        requestedOverview=notice==overviewNoticeOrigin?OverviewQueue.Notices:null;
        try{CenterPageRequested?.Invoke(CenterPage.Find("通知",state?[0]=="1"?"已处理":"待处理"));}
        finally{requestedOverview=null;overviewNoticeOrigin=null;}
        var item=Items.Items.OfType<ActivityItem>().FirstOrDefault(r=>r.Key==notice.ListKey);
        Items.SelectedItem=item;
        if(item!=null){Items.ScrollIntoView(item);Items.Focus(Microsoft.UI.Xaml.FocusState.Programmatic);}
        else Notify("该提醒已不在当前筛选范围内。");
    }
    internal void FocusNotificationRecord(string key)=>SelectChatRecord(key);
    internal bool OpenGroupNotification(string account,string group,string key)
    {
        var row=Store.Query("SELECT customer_id FROM member_event JOIN member_notice USING(account,group_id,event_id) WHERE account=$p0 AND group_id=$p1 AND event_id=$p2",account,group,key).SingleOrDefault();
        if(row==null)return false;
        noticeFilter=new(account,group);
        ReturnToNotices(new(account,group,key,int.Parse(row[0])));
        return true;
    }
    internal bool OpenCrossJoin(string account,string group,string key)
    {
        var row=Store.Query("SELECT customer_id FROM cross_join_notice JOIN member_event USING(account,group_id,event_id) WHERE account=$p0 AND group_id=$p1 AND event_id=$p2",account,group,key).SingleOrDefault();
        if(row==null)return false;
        NoticeEventRequested?.Invoke(new(account,group,key,int.Parse(row[0])));
        return true;
    }
    internal void OpenPendingNotices()
    {
        noticeFilter=new();
        CenterPageRequested?.Invoke(CenterPage.Find("通知","待处理"));
    }
    private NoticeSelection noticeFilter=new();
    private readonly Dictionary<string,string[]> noticeKeys=new();
    private void Notices(List<ActivityItem> rows)
    {
        noticeKeys.Clear();
        var filter=overviewDetail==OverviewQueue.Notices?overview.Notices:noticeFilter;
        foreach(var r in Store.ReadQueue(CrmStore.NoticeQueue(tab=="已处理",filter)))
        {
            var key=new GroupNotice(r[0],r[1],r[2],int.Parse(r[7])).ListKey;noticeKeys[key]=r;
            var kind=r[8].Length>0?"跨群重复进群":r[3];
            var other=r[8].Length>0?"   已在群："+r[8]:"";
            rows.Add(new(key,kind+"  ·  "+(r[5]==""?r[6]:r[5]),r[0]+" / "+r[1]+"   "+r[4]+"   "+r[6]+other));
        }
        ActionButton("筛选",Symbol.Filter,async ()=>{
            var a=WorkspaceForms.Text("账号",filter.Account);var g=WorkspaceForms.Text("群组标识",filter.Group);
            var k=WorkspaceForms.Choice("类型","全部","进群","退群");k.SelectedItem=filter.Kind==""?"全部":filter.Kind;
            var d=WorkspaceForms.Text("UTC 日期（YYYY-MM-DD）",filter.Day);
            await WorkspaceForms.Form(this,"通知筛选","应用",()=>{
                var selection=new NoticeSelection(a.Text.Trim(),g.Text.Trim(),k.SelectedIndex==0?"":WorkspaceForms.Value(k),d.Text.Trim());
                if(overviewDetail==OverviewQueue.Notices)overview=overview with{Notices=selection};else noticeFilter=selection;
            },a,g,k,d);
        });
        if(rows.Count==0)return;
        if(tab!="已处理")ActionButton("标记处理",Symbol.Accept,()=>Done(()=>{var r=noticeKeys[Selected().Key];Store.HandleNotice(r[0],r[1],r[2]);}));
        if(tab!="已处理")ActionButton("确认列表内全部",Symbol.Accept,async ()=>{
            var keys=noticeKeys.Values.ToArray();
            await WorkspaceForms.Form(this,"确认当前列表的 "+keys.Length+" 条通知","确认",()=>Store.ConfirmNotices(keys));
        });
        ActionButton("查看群组事件",Symbol.Go,()=>Done(()=>{var key=noticeKeys[Selected().Key];
            var origin=new GroupNotice(key[0],key[1],key[2],int.Parse(key[7]));
            overviewNoticeOrigin=overviewDetail==OverviewQueue.Notices?origin:null;
            NoticeEventRequested?.Invoke(origin);}));
        ActionButton("打开成员主档",Symbol.Contact,()=>Done(()=>ListProfileRequested?.Invoke(int.Parse(noticeKeys[Selected().Key][7]),"返回群组提醒")));
    }
    private Task TrackMessage()=>GroupRegistration.Track(this,Account);
    private Task GroupSettings()=>GroupRegistration.Settings(this,Account,Selected().Key,Selected().Title);
    private void IdentityRows(List<ActivityItem> rows)
    {
        foreach(var r in Store.Query("""
            SELECT DISTINCT i.identity,m.phone,(SELECT group_concat(reported) FROM identity_conflict x WHERE x.account=i.account AND x.identity=i.identity)
            FROM identity_event i LEFT JOIN identity_map m ON m.account=i.account AND m.identity=i.identity WHERE i.account=$p0
            """,Account))
            rows.Add(new(r[0],r[0],r[2]!=""?"号码冲突 · 已关联 "+r[1]+" / 报告 "+r[2]:r[1]==""?"待核实号码":r[1]));
        ActionButton("核对号码",Symbol.Contact,async ()=>{
            var account=Account;
            await GroupRegistration.VerifyIdentity(this,account,Selected().Key,()=>{
                if(Account!=account || module!="专用 WS" || tab!="身份核对")throw new InvalidOperationException("请在原账号重新打开核对。");
            });
        });
    }
    private string? feedAccount,requestedFeedAccount;
    private void OpenAccountFeed(string account,string target)
    {
        requestedFeedAccount=account;
        try{CenterPageRequested?.Invoke(CenterPage.Find("采集任务",target));}
        finally{requestedFeedAccount=null;}
    }

    private void FeedJobs(List<ActivityItem> rows)
    {
        if(feedAccount!=null)
        {
            Summary.Text="接收账号 · "+feedAccount;
            ActionButton("全部账号",Symbol.AllApps,()=>Done(()=>{feedAccount=null;adminAccount=null;if(overviewDetail==OverviewQueue.Feed)overview=overview with{FeedAccount=null};}));
        }
        if(adminAccount is {} owner){
            AccountReturnCommands(owner);
            if(tab=="接收失败"){ShowFailedBatches(rows,owner);return;}
            ActionButton("失败批次与原因",Symbol.ReportHacked,()=>Done(()=>OpenAccountSection(owner,"接收失败")));
            if(tab=="接收范围")Summary.Text=ReceiveScope(owner);
        }
        if(tab is "接收范围" or "接收失败")
        {
            foreach(var r in Store.ReadQueue(CrmStore.FeedQueue(tab=="接收失败",feedAccount)))
                rows.Add(new(r[0],r[0]+"  ·  "+r[3],r[1]+"  "+r[2]+"  "+r[4]));
            if(rows.Count==0)return;
            ActionButton("查看接收批次",Symbol.List,()=>Done(()=>{if(adminAccount is {} account)OpenAccountSection(account,"处理批次");else OpenAccountFeed(Selected().Key,"处理批次");}));
            AccountFeedCommands();
            ActionButton("暂停",Symbol.Pause,()=>Done(()=>Store.FeedState(Selected().Key,"已暂停")));
            RetryFeed(()=>Selected().Key);
        }
        else
        {
            if(feedAccount!=null)Summary.Text=feedAccount+"  ·  "+Store.FeedCoverage(feedAccount);
            foreach(var r in Store.Query("SELECT account,digest,at,received,added,earliest,latest FROM ingest_file WHERE $p0 IS NULL OR account=$p0 ORDER BY at DESC,account,digest",feedAccount))
                rows.Add(new(System.Text.Json.JsonSerializer.Serialize(r[..2]),r[0]+" · 接收 "+r[3]+" / 新增或更新 "+r[4]+" / 跳过 "+(int.Parse(r[3])-int.Parse(r[4])),
                    r[2]+"  ·  数据区间 "+r[5]+" — "+r[6]+"\n批次 "+r[1]));
        }
    }
}

