using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel.DataTransfer;

namespace WSNexus;

public sealed class AssistantNameConverter : Microsoft.UI.Xaml.Data.IValueConverter
{
    internal System.Collections.Generic.Dictionary<string,string> Names {get;set;}=new();
    public object Convert(object value,Type targetType,object parameter,string language)=>
        value is string key && Names.TryGetValue(key,out var label)?label:value;
    public object ConvertBack(object value,Type targetType,object parameter,string language)=>throw new NotSupportedException();
}

public sealed partial class OperationsPage
{
    private bool loadingDraft;
    private (string Account,string Phone)? draftOwner;
    private CancellationTokenSource? pendingModel;
    private int directoryTheme;
    internal void ApplyStyle(int style)
    {
        directoryTheme=style;
        ReportDirectory?.ApplyStyle(style);
        WorkSurface.Background=(ThemeId)style==ThemeId.GradientTheme
            ?(Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["NexusCanvasGradientBrush"]
            :CustomerCenter.Brush(CustomerCenter.Palettes[style].Canvas);
        Heading.FontSize=style==1?30:style==2?24:27;
        LayoutReader();
    }
    private bool WideChat => ReadingGrid.ActualWidth>=850;
    private void ReadingGridSizeChanged(object sender,SizeChangedEventArgs args)=>LayoutReader();

    private void LayoutReader()
    {
        if(ContactCard==null || InlineContactHost==null || Reader==null)return;
        bool visible=Reader.Visibility==Visibility.Visible;
        bool chat=module=="普通 WS" && tab=="私聊记录";
        bool wideChat=chat && WideChat && chatChoices.Length>0;
        bool side=!wideChat && ActualWidth>=800;
        ChatRailColumn.Width=new GridLength(wideChat?Math.Clamp(ReadingGrid.ActualWidth*.19,190,280):0);
        ContactColumn.Width=new GridLength(wideChat && !contactCollapsed && visible?190:0);
        ChatRail.Visibility=wideChat?Visibility.Visible:Visibility.Collapsed;
        Conversation.Visibility=module=="普通 WS" && tab!="会话总览" && !wideChat && chatChoices.Length>0?Visibility.Visible:Visibility.Collapsed;
        ContactToggle.Visibility=chat && visible?Visibility.Visible:Visibility.Collapsed;
        if(chat){
            var host=wideChat?SideContactHost:InlineContactHost;
            if(ContactCard.Parent is Panel previous && previous!=host){
                previous.Children.Remove(ContactCard);
                host.Children.Add(ContactCard);
            }
            bool expanded=wideChat?!contactCollapsed:inlineContactOpen;
            ContactToggle.Content=expanded?"收起客户资料":"查看客户资料";
        }
        InlineContact.Visibility=chat && visible && !wideChat && inlineContactOpen?Visibility.Visible:Visibility.Collapsed;
        LocalDraftNote.Visibility=module=="普通 WS"?Visibility.Visible:Visibility.Collapsed;
        ContactPane.Visibility=ContactColumn.Width.Value>0?Visibility.Visible:Visibility.Collapsed;
        ReaderColumn.Width=new GridLength(visible&&side?1.1:0,GridUnitType.Star);
        ReaderRow.Height=new GridLength(visible&&!side?1.7:0,GridUnitType.Star);
        Grid.SetRow(Reader,side?0:1);Grid.SetColumn(Reader,side?2:1);
    }
    private bool contactCollapsed,inlineContactOpen;
    private int? chatCustomer;
    private ActivityItem[] chatChoices=[];
    private void ToggleContact(object sender,RoutedEventArgs e)
    {
        if(WideChat)contactCollapsed=!contactCollapsed;
        else inlineContactOpen=!inlineContactOpen;
        LayoutReader();
    }
    private async void InspectChatProfile(object sender,RoutedEventArgs e)
    {
        try{await OpenChatProfile();}catch(Exception error){Notify(error.GetBaseException().Message,true);}
    }
    private async void PlanChatFollow(object sender,RoutedEventArgs e)
    {
        if(CurrentChat() is not {} chat || chatCustomer is not int id)return;
        try{
            await WorkspaceForms.NewTask(this,id,fixedCustomer:true);
            if(CurrentChat()==chat)ShowContact(chat.Phone);
        }catch(Exception error){Notify(error.GetBaseException().Message,true);}
    }
    private void SearchChats(object sender,TextChangedEventArgs e)=>FilterChats();
    private void FilterChats()
    {
        var key=ChatSearch.Text.Trim();
        ChatList.ItemsSource=chatChoices.Where(x=>x.Title.Contains(key,StringComparison.OrdinalIgnoreCase)||x.Key.Contains(key)).ToArray();
        ChatList.SelectedItem=chatChoices.FirstOrDefault(x=>x.Key==SelectedPhone);
    }
    private void ShowRecordEmpty()
    {
        RecordEmpty.Visibility=Visibility.Visible;
        RecordEmptyTitle.Text=tab=="待关联"?"当前范围没有待关联记录":"当前范围没有私聊记录";
        RecordEmptyHint.Text="用上方的多账号收件箱收发消息，或在此录入、导入本地记录。";
        if(tab=="待关联")return;
        var assistants=((AssistantNameConverter)Resources["RecordAssistantNames"]).Names;
        foreach(var row in Store.OtherInboxActivity(Account)){
            var owner=row[0];
            if(!assistants.TryGetValue(owner,out var name))continue;
            if(RecordAccountLinks.Children.Count==0)
                RecordAccountLinks.Children.Add(new TextBlock{Text="当前私聊分区中有记录的其他账号",Style=(Style)Application.Current.Resources["WorkspaceCaption"]});
            var button=new Button{Content=$"{name}    ·    {row[1]} 个会话    ·    {row[2]} 条消息",HorizontalAlignment=HorizontalAlignment.Stretch,
                HorizontalContentAlignment=HorizontalAlignment.Left};
            button.Click+=(_,_)=>AccountPicker.SelectedItem=owner;
            RecordAccountLinks.Children.Add(button);
        }
    }

    private void SelectChat(object sender,SelectionChangedEventArgs e)
    {
        if(!configuring && module=="普通 WS" && ChatList.SelectedItem is ActivityItem row)Conversation.SelectedItem=row.Key;
    }
    private void ShowContact(string phone)
    {
        var who=Store.Query("""
            SELECT id,name,phone,city,vip,active,(SELECT COUNT(*) FROM task WHERE customer_id=c.id AND done=0)
            FROM current_customer c WHERE phone=$p0
            """,phone).FirstOrDefault();
        chatCustomer=who==null?null:int.Parse(who[0]);
        ChatProfile.Content=who==null?"为此号码建档":"打开客户主档";
        ChatVisit.IsEnabled=ChatFollow.IsEnabled=ChatTasks.IsEnabled=who!=null;
        ContactFacts.Text=who==null?"此号码尚未关联主档":string.Join(Environment.NewLine,new[]{who[1],who[2],who[3],who[4]=="1"?"VIP":"",who[5]=="1"?"热聊":"","主档待办 "+who[6]+" 项"}.Where(x=>x.Length>0));
    }
    internal void SuspendWorkspace()
    {
        CancelTaskRead();reportRead?.Cancel();analysisRequest?.Cancel();insightsRequest?.Cancel();pendingModel?.Cancel();assistantRequest?.Cancel();
        ReportDirectory?.LeaveDirectory();ReportDirectory?.CloseAvatarViewer();
    }

    internal void LeaveWorkspace(){ClosePrivateDesk();SuspendWorkspace();CloseReportDirectory();}
    private void RecordSelected(object sender,SelectionChangedEventArgs args){pendingModel?.Cancel();SyncBusinessSelection();ShowReader();}
    private void ShowReader()
    {
        insightsRequest?.Cancel();
        ChatInsights.Visibility=Visibility.Collapsed;
        loadingDraft=true;draftOwner=null;
        try
        {
            var item=Items.SelectedItem as ActivityItem;
            bool chat=module=="普通 WS" && tab!="会话总览",group=module=="专用 WS";
            bool review=module=="AI 智能中心";
            Reader.Visibility=item!=null&&(chat||group||review)?Visibility.Visible:Visibility.Collapsed;
            ReviewChat.Visibility=chat?Visibility.Visible:Visibility.Collapsed;
            CopyTranslation.Tag=null;CopyTranslation.IsEnabled=false;
            ReplyDraft.Visibility=CopyDraft.Visibility=CopyTranslation.Visibility=chat?Visibility.Visible:Visibility.Collapsed;
            if(review && item!=null){
                ReaderTitle.Text="来源私聊";
                SourceText.Text="来源消息当前不可用";ResultText.Text="";
                if(item.ReviewSource is {} source){
                    ReaderTitle.Text=source.Account+"  /  "+source.Phone;
                    SourceText.Text=item.SourceBody;
                    ShowTranslation(source);CopyTranslation.Visibility=Visibility.Visible;
                    InsightsReady=LoadChatActivity(source);
                }
                return;
            }
            if(item==null||(!chat&&!group))return;
            ReaderTitle.Text=item.Title;SourceText.Text=item.Detail;ResultText.Text="";
            if(chat)
            {
                var m=Store.Query("SELECT account,phone,body FROM message WHERE id=$p0 AND account=$p1",item.Key,Account).FirstOrDefault();
                if(m==null)return;
                ShowContact(m[1]);draftOwner=(m[0],m[1]);
                InsightsReady=LoadChatActivity(new(m[0],m[1],item.Key));
                SourceText.Text=m[2].Length==0?"原文已按保留范围清理":m[2];
                ShowTranslation(new(m[0],m[1],item.Key));
                ReplyDraft.Text=Store.Query("SELECT body FROM draft WHERE account=$p0 AND phone=$p1",m[0],m[1]).FirstOrDefault()?[0]??"";
            }
            else if(tab=="群目录")
            {
                ReaderTitle.Text=item.Title;
                SourceText.Text="成员与关系";
                ResultText.Text=string.Join("\n",Store.Query("SELECT c.name,c.phone,CASE m.present WHEN 1 THEN '在群' ELSE '已退出' END FROM member m JOIN reporting_customer c ON c.id=m.customer_id WHERE account=$p0 AND group_id=$p1 ORDER BY m.at DESC",Account,item.Key).Select(r=>string.Join("   ",r)));
            }
            else if(tab=="阅读统计")
            {
                var split=item.Key.Split('\u001f');
                if(split.Length==2)ResultText.Text=string.Join("\n",Store.Query("SELECT c.name,r.status,r.at FROM receipt r JOIN reporting_customer c ON c.id=r.customer_id WHERE account=$p0 AND group_id=$p1 AND message_id=$p2 ORDER BY at DESC",Account,split[0],split[1]).Select(r=>string.Join("  ",r)));
            }
        }
        finally{loadingDraft=false;LayoutReader();}
    }
    private void ShowTranslation(ChatLocation source)
    {
        var language=Store.Preference("language","简体中文");
        var result=Store.Query("SELECT answer,model FROM model_output WHERE message_id=$p0 AND action='翻译' AND language=$p1 ORDER BY rowid DESC LIMIT 1",source.MessageId,language);
        ResultText.Text=result.Length>0?language+(result[0][1]==""?" · 演示译文":" · 本机译文")+"\n"+result[0][0]:"译文 · "+language+" · 待翻译";
        CopyTranslation.IsEnabled=result.Length>0;CopyTranslation.Tag=result.FirstOrDefault()?[0];
    }
    private void DraftChanged(TextBox sender,TextBoxTextChangingEventArgs e)
    {
        if(!loadingDraft&&draftOwner is {} owner)Store.SaveDraft(owner.Account,owner.Phone,ReplyDraft.Text);
    }
    private void CopyDraftClick(object sender,RoutedEventArgs e)
    {
        var package=new DataPackage();package.SetText(ReplyDraft.Text);Clipboard.SetContent(package);Notify("已复制草稿。");
    }
    private void CopyTranslationClick(object sender,RoutedEventArgs e)
    {
        if(CopyTranslation.Tag is string translation){var data=new DataPackage();data.SetText(translation);Clipboard.SetContent(data);Notify("已复制译文。");}
    }
    private async Task ChooseLanguage()
    {
        var box=WorkspaceForms.Text("翻译目标语言",Store.Preference("language","简体中文"));
        await WorkspaceForms.Form(this,"翻译语言","保存",()=>{
            if(string.IsNullOrWhiteSpace(box.Text))throw new ArgumentException("请填写目标语言。");
            Store.SavePreference("language",box.Text.Trim());
        },box);
    }
    private async Task UseReply(string account,string phone,string answer)
    {
        var box=WorkspaceForms.Text("可编辑的回复建议",answer);box.AcceptsReturn=true;box.TextWrapping=TextWrapping.Wrap;
        await WorkspaceForms.Form(this,"回复建议 · "+phone,"写入草稿",()=>Store.SaveDraft(account,phone,box.Text),box);
    }

}

