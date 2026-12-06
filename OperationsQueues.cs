using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace WSNexus;

public sealed partial class OperationsPage
{
    private readonly Dictionary<string,string> memberScope=new();
    private static string TodayKey => DateTime.Today.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);

    private void OpenSection(string route,string section)
    {
        lastTab[route]=section;
        if(module==route) Display(route);
        else ModuleRequested?.Invoke(route);
    }

    private static readonly string[] TaskPeriods=["已逾期","今天到期","后续跟进","已完成"];
    private (int? Period,string? Day) taskScope,requestedTaskScope;

    private void OpenTasks(int? period,string? day)
    {
        requestedTaskScope=(period,day);
        try{CenterPageRequested?.Invoke(CenterPage.Find("跟进任务",period==3?"已完成":"待跟进"));}
        finally{requestedTaskScope=default;}
    }

    internal event Action<PendingVisit,bool,string,Action<bool>>? TaskProfileRequested;
    private void OpenTaskProfile(PendingVisit visit,bool finished)
    {
        var page=CenterPage.Find(module,tab);
        var range=taskScope;
        var entry=taskEntry;
        var chat=chatTaskScope;
        var run=taskRun;
        var queue=overviewDetail;
        var filters=overview;
        int index=Items.SelectedIndex;
        var label=tab=="已到期"?"返回到期待办":"返回跟进名单";
        var savedView=taskView;
        void Restore(bool saved)
        {
            requestedTaskView=savedView;requestedTaskSelection=(visit.TaskId.ToString(),index);
            requestedTaskScope=range;requestedTaskEntry=entry;requestedChatTasks=chat;requestedRun=run;
            requestedOverview=queue;
            if(queue.HasValue)overview=filters;
            try{CenterPageRequested?.Invoke(page);}
            finally{requestedTaskView=null;requestedTaskSelection=null;requestedTaskScope=default;requestedTaskEntry=null;requestedChatTasks=null;requestedRun=null;requestedOverview=null;}
            if(queue.HasValue)OverviewDetailOpened?.Invoke();
            if(saved)Notify("已保存回访并完成待办 · "+visit.Title);
        }
        TaskProfileRequested?.Invoke(visit,finished,label,Restore);
    }

    private void TaskAgenda(List<ActivityItem> rows)
    {
        Summary.Text="逾期待办和未来七天的安排，按工作区本地日期汇总";
        string today=TodayKey;
        foreach(var r in Store.Query("""
            SELECT CASE WHEN period=0 THEN '' ELSE due END day,COUNT(*),COUNT(DISTINCT customer_id)
            FROM (
            """+CrmStore.TaskWorkload+"""
            ) WHERE done=0 AND due<date($p0,'+7 days') GROUP BY day ORDER BY day
            """,today))
            rows.Add(new(r[0],r[0]==""?"已逾期":r[0]==today?"今天 · "+today:r[0],r[1]+" 项任务 · "+r[2]+" 位客户"));
        if(rows.Count>0)ActionButton("查看对应任务",Symbol.Forward,()=>Done(()=>{
            string day=Selected().Key;
            OpenTasks(day.Length==0?0:null,day.Length==0?null:day);
        }));
    }

    private readonly DataTemplate defaultRecordTemplate;
    private ChatLocation? requestedReview,reviewScope,requestedChatTasks,chatTaskScope;
    private int inboxPage;
    private const int InboxPageSize=50;

    private void InboxFilterChanged(object sender,SelectionChangedEventArgs e)
    {
        inboxPage=0;
        if(!configuring && module=="普通 WS" && tab=="会话总览")Render();
    }
    private void InboxListKeyDown(object sender,Microsoft.UI.Xaml.Input.KeyRoutedEventArgs e)
    {
        if(e.Key==Windows.System.VirtualKey.Enter && module=="AI 智能中心" && Items.SelectedItem is ActivityItem {ReviewSource:not null}){
            e.Handled=true;
            try{OpenReviewSource();}catch(InvalidOperationException ex){Notify(ex.Message,true);}
            return;
        }
        if(e.Key!=Windows.System.VirtualKey.Enter || module!="普通 WS" || tab!="会话总览" ||
            Items.SelectedItem is not ActivityItem row)return;
        e.Handled=true;
        OpenConversation(Account,row.Key);
        Items.Focus(FocusState.Keyboard);
    }

    private void RecoverInbox(object sender,RoutedEventArgs e)
    {
        if(module!="普通 WS" || tab!="会话总览")return;
        if(InboxFilter.SelectedIndex>0){InboxFilter.SelectedIndex=0;InboxFilter.Focus(FocusState.Keyboard);}
        else OpenAccountFeed(Account,"接收范围");
    }

    private void OpenConversationReview()
    {
        VisitChatReview(new(Account,Selected().Key,null),"待审核");
    }
    private void ConversationOverview(List<ActivityItem> rows)
    {
        var account=Account;
        if(account.Length==0){Summary.Text="请先在账号管理启用普通 WS 账号。";return;}
        var conversations=Store.InboxConversations(account,InboxFilter.SelectedIndex,inboxPage,InboxPageSize);
        if(inboxPage>0 && conversations.Length==0)
        {
            inboxPage=0;
            conversations=Store.InboxConversations(account,InboxFilter.SelectedIndex,inboxPage,InboxPageSize);
        }
        foreach(var c in conversations.Take(InboxPageSize))
        {
            string title=c[1].Length>0?c[1]+"  ·  "+c[0]:c[0];
            var markers=new List<string>{c[2]+" 条消息"};
            if(c[7]=="0")markers.Add("未关联主档");
            if(c[6]!="0")markers.Add("待补档审核 "+c[6]+" 项");
            if(c[5]=="1")markers.Add("有草稿");
            string lastMessage=DateTimeOffset.TryParse(c[3],out var when)?when.ToLocalTime().ToString("yyyy-MM-dd HH:mm"):c[3];
            rows.Add(new(c[0],title,lastMessage+"  ·  "+c[4].ReplaceLineEndings(" ")){Status=string.Join("  ·  ",markers)});
        }
        Summary.Text=account+"  ·  "+Store.FeedCoverage(account);
        ActionButton("接收批次",Symbol.Download,()=>Done(()=>OpenAccountFeed(account,"处理批次")));
        if(rows.Count==0)
        {
            bool filtered=InboxFilter.SelectedIndex>0;
            InboxEmptyText.Text=filtered?"当前筛选下没有会话":"此账号尚无本地会话";
            InboxEmptyAction.Content=filtered?"显示全部会话":"设置本地接收目录";
            InboxEmpty.Visibility=Visibility.Visible;
        }
        if(rows.Count>0){
            ActionButton("打开会话",Symbol.Message,()=>Done(()=>OpenConversation(account,Selected().Key)));
            ActionButton("查看补档建议",Symbol.Edit,()=>Done(OpenConversationReview));
        }
        if(inboxPage>0)ActionButton("上一页",Symbol.Back,()=>Done(()=>inboxPage--));
        if(conversations.Length>InboxPageSize)ActionButton("下一页",Symbol.Forward,()=>Done(()=>inboxPage++));
        if(inboxPage>0 || conversations.Length>InboxPageSize)Summary.Text+="  ·  第 "+(inboxPage+1)+" 页";
    }

    private async Task RescheduleSelectedTask()
    {
        var item=Selected();
        var info=Store.Query("SELECT due FROM task WHERE id=$p0 AND done=0",item.Key).SingleOrDefault();
        if(info==null)throw new InvalidOperationException("任务已变化，请刷新。");
        var picker=new CalendarDatePicker{Header="跟进日期",Date=DateTime.ParseExact(info[0],"yyyy-MM-dd",CultureInfo.InvariantCulture)};
        await WorkspaceForms.Form(this,"调整日期 · "+item.Title,"保存",()=>Store.RescheduleTask(long.Parse(item.Key),info[0],
            picker.Date?.Date??throw new ArgumentException("请选择日期。")),picker);
    }
}
