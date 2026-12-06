using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace WSNexus;

// Send outcomes per conversation. A failure is kept with the conversation that sent it, so switching away
// neither hides the problem nor attaches it to another contact.
public sealed partial class PrivateDesk
{
    private sealed record SendIssue(string Body,string? MessageKey,bool Unsent,bool Media,string Title,string Detail);
    private readonly Dictionary<(string Account,string Phone),SendIssue> sendIssues=new();
    private bool showingNotice;

    // Test seams for the native checks: the workbench is otherwise driven only by a live device session.
    internal static Func<string,string,string,Task>? SendOverride;
    internal static Func<string,bool>? OnlineOverride;

    private bool Owns((string Account,string Phone) key)=>active && current?.Account==key.Account && current.Phone==key.Phone;

    private void ReportSendFailure((string Account,string Phone) key,string contact,string body,Exception error,bool media)
    {
        string who=Assistant(key.Account)+" → "+contact;
        if(error is ArgumentException){Error(Owns(key)?error.Message:who+"："+error.Message);return;}
        bool unsent=error is SendNotDeliveredException or InvalidOperationException;
        string what=media?"附件":"消息";
        var issue=unsent
            ?new SendIssue(body,null,true,media,what+"未发出",
                media?"WhatsApp 未收到这个附件，可以重新选择并发送。":"WhatsApp 未收到这条消息，草稿已保留，可直接重新发送。")
            :new SendIssue(body,(error as SendUnconfirmedException)?.MessageKey,false,media,"发送结果未确认",
                "WhatsApp 可能已收到"+(media?"这个附件":"这条消息")+"。"+(media?"":"草稿已保留。")+"设备回传后会自动核对；重新发送前请先查看聊天记录，避免重复。");
        sendIssues[key]=issue;
        if(Owns(key))ShowSendNotice();
        else Error(who+"："+issue.Title+(media?"":"，草稿已保留")+"。");
        if(active)ApplyThreads(current==null?null:(current.Account,current.Phone),false);
    }

    private void ResolveSend((string Account,string Phone) key)
    {
        if(!sendIssues.Remove(key))return;
        if(Owns(key))ShowSendNotice();
        if(active)ApplyThreads(current==null?null:(current.Account,current.Phone),false);
    }

    // Removes the sent text from the draft store, unless the user has typed something new meanwhile.
    private void ClearDelivered((string Account,string Phone) key,string body)
    {
        if(body.Length==0)return;
        if(!drafts.TryGetValue(key,out var latest) || latest==body){
            try{CrmStore.Current.ClearSentDraft(key.Account,key.Phone,body);drafts.Remove(key);}
            catch(Exception){Error("消息已发送，草稿未能清除，可手动删除。");}
        }
        if(Owns(key) && Draft.Text==body)Draft.Text="";
    }

    private void ShowSendNotice()
    {
        showingNotice=true;
        try{
            if(current!=null && sendIssues.TryGetValue((current.Account,current.Phone),out var issue)){
                SendNotice.Severity=issue.Unsent?InfoBarSeverity.Error:InfoBarSeverity.Warning;
                SendNotice.Title=issue.Title;SendNotice.Message=issue.Detail;
                SendNoticeAction.Content=issue.Unsent && !issue.Media?"重新发送":"我已核对";
                SendNotice.IsOpen=true;
            }else SendNotice.IsOpen=false;
        }finally{showingNotice=false;}
    }

    private void SendNoticeClosed(InfoBar sender,InfoBarClosedEventArgs args)
    {
        if(showingNotice || current==null || args.Reason!=InfoBarCloseReason.CloseButton)return;
        ResolveSend((current.Account,current.Phone));
    }

    private async void SendNoticeActionClick(object sender,RoutedEventArgs args)
    {
        if(current==null || !sendIssues.TryGetValue((current.Account,current.Phone),out var issue))return;
        if(issue.Unsent && !issue.Media){
            if(!Send.IsEnabled){Error("账号恢复连接后即可重新发送，草稿已保留。");return;}
            await SendDraft();
        }else ResolveSend((current.Account,current.Phone));
    }

    // An unconfirmed send is settled by the device echo: the text is stored under the id this client generated.
    private async void VerifySendIssues()
    {
        var pending=sendIssues.Where(x=>x.Value.MessageKey!=null).ToArray();
        if(pending.Length==0)return;
        var store=CrmStore.Current;
        bool changed=false;
        foreach(var (key,issue) in pending){
            bool delivered;
            try{delivered=await Task.Run(()=>store.HasSentPrivateMessage(key.Account,key.Phone,issue.MessageKey!));}
            catch(Exception){continue;}
            if(!delivered || !active || !ReferenceEquals(store,CrmStore.Current) ||
               !sendIssues.TryGetValue(key,out var still) || !ReferenceEquals(still,issue))continue;
            sendIssues.Remove(key);changed=true;
            ClearDelivered(key,issue.Body);
            Feedback.Severity=InfoBarSeverity.Success;
            Feedback.Message=Assistant(key.Account)+"：已在聊天记录中核对到刚才的"+(issue.Media?"附件":"消息")+"，无需重新发送。";
            Feedback.ShowBriefly();
        }
        if(changed && active){ShowSendNotice();ApplyThreads(current==null?null:(current.Account,current.Phone),false);}
    }

    private void TranslationSaved(string account,string phone,long id)
    {
        if(!active || IsGroupLane)return;
        if(current?.Account==account && current.Phone==phone && Timeline.Items.OfType<Bubble>().Any(b=>b.MessageId==id))RenderTimeline();
        ReloadThreads(false);
    }

    private async void TranslateRow(object sender,RoutedEventArgs args)
    {
        if(!active || sender is not FrameworkElement start)return;
        DependencyObject? node=start;
        while(node!=null && !(node is Grid {DataContext:CrmStore.DeskThread} row && row.ColumnDefinitions.Count==3))node=VisualTreeHelper.GetParent(node);
        if(node is Grid root && Find<InlineChatTranslation>(root) is {CanTranslate:true} inline)await inline.Translate();
    }

    private void ShowBubbleActions(object sender,RoutedEventArgs args)=>SetBubbleActions(sender,1);
    private void HideBubbleActions(object sender,RoutedEventArgs args)=>SetBubbleActions(sender,0);
    private static void SetBubbleActions(object sender,double opacity)
    {
        if(sender is DependencyObject root && Find<StackPanel>(root,p=>p.Name=="BubbleActions") is {} actions)actions.Opacity=opacity;
    }

    private static T? Find<T>(DependencyObject root,Func<T,bool>? match=null) where T:DependencyObject
    {
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++){
            var child=VisualTreeHelper.GetChild(root,i);
            if(child is T hit && (match==null || match(hit)))return hit;
            if(Find(child,match) is {} deeper)return deeper;
        }
        return null;
    }
}
