using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace WSNexus;

internal sealed record ChatLocation(string Account,string Phone,string? MessageId);
internal sealed record ChatPageLocation(ChatLocation Conversation,string Route,string Tab,string? Selected);

public sealed partial class OperationsPage
{
    private CancellationTokenSource? insightsRequest;
    internal Task InsightsReady {get;private set;}=Task.CompletedTask;

    private ChatLocation? CurrentChat()=>module=="普通 WS" && draftOwner is {} owner && Account==owner.Account &&
        Items.SelectedItem is ActivityItem message?new(owner.Account,owner.Phone,message.Key):null;

    private ChatLocation? ActiveEvidence()=>module=="AI 智能中心"?(Items.SelectedItem as ActivityItem)?.ReviewSource:CurrentChat();

    private async Task LoadChatActivity(ChatLocation chat)
    {
        using var request=new CancellationTokenSource();insightsRequest=request;
        ChatInsights.Visibility=Visibility.Visible;
        ChatMetrics.Text=chat.Account+" · 正在读取会话";
        ChatSummary.Text="";
        ChatSummary.Visibility=Visibility.Collapsed;
        ReviewChat.Content="补档审核";
        try
        {
            var row=await Task.Run(()=>Store.ChatActivity(chat.Account,chat.Phone,chat.MessageId!,request.Token),request.Token);
            if(request.IsCancellationRequested || ActiveEvidence()!=chat)return;
            ChatMetrics.Text=$"{chat.Account} · {row[0]} 条私聊 · 收件 {row[1]} · 发件 {row[2]}";
            string Stamp(string value)=>DateTimeOffset.TryParse(value,out var time)?time.ToLocalTime().ToString("MM-dd HH:mm"):"暂无";
            ChatMetrics.Text+="\n最近收件 "+Stamp(row[5])+" · 最近发件 "+Stamp(row[6]);
            if(row[7].Length>0)ChatMetrics.Text+="\n待核对字段 · "+row[7];
            ChatSummary.Text=row[4];
            ChatSummary.Visibility=row[4].Length>0?Visibility.Visible:Visibility.Collapsed;
            ReviewChat.Content="补档审核 · 待审 "+row[3];
        }
        catch(OperationCanceledException) when(request.IsCancellationRequested){}
        catch(Exception error){if(!request.IsCancellationRequested && ActiveEvidence()==chat)ChatMetrics.Text="会话分析读取失败 · "+error.GetBaseException().Message;}
        finally{if(ReferenceEquals(insightsRequest,request))insightsRequest=null;}
    }

    private int? CustomerFor(ChatLocation chat)
    {
        var match=Store.Query("SELECT id FROM current_customer WHERE phone=$p0",chat.Phone).SingleOrDefault();
        return match==null?null:int.Parse(match[0]);
    }
    private void ReviewChatClick(object sender,RoutedEventArgs e)
    {
        if(CurrentChat() is {} chat)VisitChatReview(chat,"待审核");
    }
    private void VisitChatReview(ChatLocation chat,string target)
    {
        requestedReview=chat;
        try{CenterPageRequested?.Invoke(CenterPage.Find("AI 智能中心",target));}
        finally{requestedReview=null;}
    }
    private void ViewChatTasks(object sender,RoutedEventArgs e)
    {
        if(chatCustomer.HasValue && CurrentChat() is {} chat)VisitChatTasks(chat,"待跟进");
    }
    private void VisitChatTasks(ChatLocation chat,string target)
    {
        requestedChatTasks=chat;
        try{CenterPageRequested?.Invoke(CenterPage.Find("跟进任务",target));}
        finally{requestedChatTasks=null;}
    }

    private async Task OpenChatProfile()
    {
        if(CurrentChat() is not {} chat)return;
        if(CustomerFor(chat) is int id){RequestChatProfile(id,chat);return;}
        if(await CreateChatCustomer(chat) is not null && CurrentChat()==chat)RestoreChat(chat);
    }
    private Task<int?> CreateChatCustomer(ChatLocation chat)=>WorkspaceForms.NewCustomer(this,chat.Phone,()=>{
        if((CurrentChat()!=chat && reviewScope!=chat) || !Store.CanOpenChat(chat.Account,chat.Phone))
            throw new InvalidOperationException("来源会话已变化，请重新打开建档。");
    });
    private void RequestChatProfile(int customer,ChatLocation chat)
    {
        var place=new ChatPageLocation(chat,module,tab,(Items.SelectedItem as ActivityItem)?.Key);
        var label=module switch {"AI 智能中心"=>"返回补档审核","跟进任务"=>"返回客户待办",_=>"返回来源私聊"};
        var origin=sourceReturn;
        ProfileWithReturnRequested?.Invoke(customer,label,chat.Account+" / "+chat.Phone,()=>{
            RestoreChatPage(place);
            if(origin is {} back && CurrentChat() is {} current && current.Account==back.Source.Account && current.Phone==back.Source.Phone){
                sourceReturn=back;Render(false);
            }
        });
    }

    private void SelectChatRecord(string? key)
    {
        if(key==null)return;
        var row=Items.Items.OfType<ActivityItem>().FirstOrDefault(r=>r.Key==key);
        Items.SelectedItem=row;
        if(row!=null){Items.ScrollIntoView(row);Items.Focus(FocusState.Programmatic);}
        else Notify("原记录已不在当前列表。");
    }
    private void RestoreChat(ChatLocation chat)
    {
        if(!Store.CanOpenChat(chat.Account,chat.Phone))
        {
            CenterPageRequested?.Invoke(CenterPage.Find("普通 WS","会话总览"));
            Notify("来源会话当前不可用。",true);return;
        }
        CenterPageRequested?.Invoke(CenterPage.Find("普通 WS","私聊记录"));
        OpenConversation(chat.Account,chat.Phone);
        SelectChatRecord(chat.MessageId);
    }
    internal void RestoreChatPage(ChatPageLocation place)
    {
        if(place.Route=="普通 WS"){RestoreChat(place.Conversation);return;}
        if(!Store.CanOpenChat(place.Conversation.Account,place.Conversation.Phone))
        {
            CenterPageRequested?.Invoke(CenterPage.Find("普通 WS","会话总览"));
            Notify("来源会话当前不可用。",true);
            return;
        }
        if(place.Route=="AI 智能中心")VisitChatReview(place.Conversation,place.Tab);
        else VisitChatTasks(place.Conversation,place.Tab);
        SelectChatRecord(place.Selected);
    }

    private void SwitchScopedChatAccount(string slot)
    {
        var origin=reviewScope??chatTaskScope;
        if(origin==null || Visibility!=Visibility.Visible || origin.Account=="普通 "+slot)return;
        // The account switch starts in the new inbox, without reusing another account's evidence or task selection.
        CenterPageRequested?.Invoke(CenterPage.Find("普通 WS","会话总览"));
        AccountPicker.SelectedItem=AccountPicker.Items.Contains("普通 "+slot)?"普通 "+slot:null;
    }
}
