using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;

namespace WSNexus;

public sealed partial class PrivateDesk : UserControl
{
    public sealed record Bubble(string Body,string Caption,HorizontalAlignment Alignment,string Day,string Account,string Phone,string Key,string Kind,string Name,string Mime)
    {
        public long MessageId {get;init;}
        public bool Pinned {get;init;}
        public string PinAction=>Pinned?"取消置顶":"置顶";
        public string PinGlyph=>Pinned?"\uE77A":"\uE718";
        public string Translation {get;init;}="";
        // Delivery state for my own bubbles: clock, one tick, two ticks, blue ticks, or a red retry.
        public string Status {get;init;}="";
        // Message-level state: a quoted reply, an edited or revoked body, a star, and reactions.
        public string ReplyAuthor {get;init;}="";
        public string ReplyText {get;init;}="";
        public bool Deleted {get;init;}
        public string DeletedScope {get;init;}="";
        public bool Edited {get;init;}
        public bool Starred {get;init;}
        public bool Forwarded {get;init;}
        public string Reactions {get;init;}="";
        public string MyReactions {get;init;}="";
        public bool Outgoing => Alignment==HorizontalAlignment.Right;
        public bool ShowTick => Outgoing;
        public bool ShowDoubleTick => Outgoing && Status is ChatStatus.Delivered or ChatStatus.Read;
        public bool CanRetry => Outgoing && Status==ChatStatus.Failed && !Deleted;
        public string TickGlyph => Status switch{ChatStatus.Sending=>"",ChatStatus.Failed=>"",_=>""};
        public Microsoft.UI.Xaml.Media.Brush TickBrush => (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources[
            Status==ChatStatus.Read?"NexusAccentBrush":Status==ChatStatus.Failed?"SystemFillColorCriticalBrush":"NexusSecondaryContentBrush"];
        public string DeletedLabel => DeletedScope=="所有设备"?"你已删除这条消息":"此消息已删除";
        public Visibility ShowQuote => ReplyText.Length>0 && !Deleted?Visibility.Visible:Visibility.Collapsed;
        public Visibility ShowBody => !Deleted && Body.Length>0?Visibility.Visible:Visibility.Collapsed;
        public Visibility ShowDeleted => Deleted?Visibility.Visible:Visibility.Collapsed;
        public Visibility ShowEdited => Edited && !Deleted?Visibility.Visible:Visibility.Collapsed;
        public Visibility ShowStarred => Starred?Visibility.Visible:Visibility.Collapsed;
        public Visibility ShowForwarded => Forwarded?Visibility.Visible:Visibility.Collapsed;
        public Visibility ShowReactions => Reactions.Length>0?Visibility.Visible:Visibility.Collapsed;
        public Visibility ShowCopy => !Deleted && Body.Length>0?Visibility.Visible:Visibility.Collapsed;
        public Visibility ShowAttachment => !Deleted && Kind.Length>0?Visibility.Visible:Visibility.Collapsed;
        public Visibility ShowDay=>Day.Length==0?Visibility.Collapsed:Visibility.Visible;
        public Microsoft.UI.Xaml.Media.Brush Background=>(Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources[
            Alignment==HorizontalAlignment.Right?"NexusSelectedSurfaceBrush":"NexusSurfaceBrush"];
    }
    private void DeskResized(object sender,SizeChangedEventArgs args)
    {
        ArrangeChannelBar(args.NewSize.Width);
        ArrangeDesk();
    }
    private void ArrangeChannelBar(double width)
    {
        if(ChannelCommands==null || InboxMode==null)return;
        bool compact=!IsGroupLane && width<1310;
        Grid.SetRow(ChannelCommands,compact?1:0);
        Grid.SetColumn(ChannelCommands,compact?0:2);
        Grid.SetColumnSpan(ChannelCommands,compact?3:1);
        ChannelCommands.Margin=new Thickness(0,compact?5:0,0,0);
    }
    private void CategoryGridLoaded(object sender,RoutedEventArgs args)=>SizeCategoryGrid();
    private void CategoryGridResized(object sender,SizeChangedEventArgs args)=>SizeCategoryGrid();
    private void SizeCategoryGrid()
    {
        if(CategoryFilter?.ItemsPanelRoot is not ItemsWrapGrid panel || CategoryFilter.ActualWidth<=0)return;
        var width=CategoryFilter.ActualWidth;
        var columns=Math.Clamp((int)(width/66),3,5);
        panel.ItemWidth=Math.Floor(width/columns);
    }
    private const string CategoryPreference="inbox.categories.open";
    private void ApplyCategoryPanel(bool open)
    {
        CategoryFilter.Visibility=open?Visibility.Visible:Visibility.Collapsed;
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(CategoryToggle,open?"收起客户分类":"展开客户分类");
        CategoryChevron.Glyph=open?"\uE70E":"\uE70D";
    }
    private void CategoryToggleClick(object sender,RoutedEventArgs args)
    {
        bool open=CategoryFilter.Visibility!=Visibility.Visible;
        ApplyCategoryPanel(open);
        try{CrmStore.Current.SavePreference(CategoryPreference,open?"1":"0");}
        catch(Exception){Error("分类面板已切换，偏好未能保存。");}
    }

    private void SearchChanged(object sender,TextChangedEventArgs args)
    {
        if(active && !updating)ApplyThreads(current==null?null:(current.Account,current.Phone));
    }
    private void InboxViewChanged(object sender,SelectionChangedEventArgs args)
    {
        if(active && !updating)ApplyThreads(current==null?null:(current.Account,current.Phone));
    }
    private void NewChatClick(object sender,RoutedEventArgs e)
    {
        NewPanel.Visibility=NewPanel.Visibility==Visibility.Visible?Visibility.Collapsed:Visibility.Visible;
        if(NewPanel.Visibility==Visibility.Visible)Peer.Focus(FocusState.Programmatic);
    }
    private void StartContact(object sender,RoutedEventArgs args)
    {
        NewPanel.Visibility=Visibility.Visible;
        Peer.Focus(FocusState.Programmatic);
    }

    private void InviteFriend(object sender,RoutedEventArgs args)=>
        CopyChatText("来 WhatsApp 和我聊天：https://www.whatsapp.com/download","邀请文字和下载链接已复制，可分享给好友。");

    private async void SyncClick(object sender,RoutedEventArgs e)=>await SyncAccount();
    private async Task SyncAccount()
    {
        if(Account.Length==0 || CrmStore.DemoMode)return;
        var owner=Account;
        if(!CrmStore.Current.AccountHistory(owner) || !CrmStore.Current.AutoPrivate(owner)){
            var dialog=new ContentDialog{XamlRoot=XamlRoot,Title="同步 "+Assistant(owner)+" 的一对一会话？",
                Content="将设备提供的一对一会话和可用文字历史保存到本机，此后每次连接会自动同步，并持续接收新私聊。",
                PrimaryButtonText="开启自动同步",CloseButtonText="取消",DefaultButton=ContentDialogButton.Close};
            if(await dialog.ShowAsync()!=ContentDialogResult.Primary || Account!=owner)return;
        }
        try{await BridgeGateway.Private(owner).SyncDirectory();if(active && Account==owner){AutoDiscover.IsChecked=true;RenderControls();}}
        catch(Exception ex){if(active && Account==owner)Error(ex.Message);}
    }
    private async void WelcomeClick(object sender,RoutedEventArgs e)
    {
        if(Account.Length==0){await EditAssistant(null);return;}
        if(BridgeGateway.Private(Account).State=="online")await SyncAccount();
        else StartLogin();
    }
    private CrmStore.DeskThread? current;
    private bool conversationDismissed;
    private bool updating,active;
    private int limit=80;
    private string findQuery="";
    private int renderVersion;
    private void FindClick(object sender,RoutedEventArgs args)
    {
        if(!active || updating)return;
        bool open=FindToggle.IsChecked==true;
        FindBar.Visibility=open?Visibility.Visible:Visibility.Collapsed;
        if(open){FindTerm.Focus(FocusState.Programmatic);return;}
        FindTerm.Text="";ApplyFind();
    }
    private void FindKeyDown(object sender,Microsoft.UI.Xaml.Input.KeyRoutedEventArgs args)
    {
        if(args.Key==Windows.System.VirtualKey.Enter){args.Handled=true;ApplyFind();}
    }
    private void RunFindClick(object sender,RoutedEventArgs args)=>ApplyFind();
    private void ApplyFind(){
        var query=FindTerm.Text.Trim();
        if(query!=findQuery)Timeline.ItemsSource=null;
        findQuery=query;limit=80;RenderTimeline();
    }

    private readonly DispatcherTimer refreshTimer=new(){Interval=TimeSpan.FromMilliseconds(160)};
    private byte[]? currentQr;
    private readonly Dictionary<(string Account,string Phone),string> drafts=new();
    private readonly DispatcherTimer saveTimer=new(){Interval=TimeSpan.FromMilliseconds(650)};
    internal void SaveBeforeClose(){
        FlushDrafts();
        GroupDesk.ShutDown();
    }
    private void FlushDrafts()
    {
        saveTimer.Stop();
        bool changed=drafts.Count>0;
        foreach(var pair in drafts.ToArray()){
            try{
                CrmStore.Current.SaveDraft(pair.Key.Account,pair.Key.Phone,pair.Value);drafts.Remove(pair.Key);
                // Mirror the stored preview until the background reload lands, so the draft filter never flickers.
                var preview=pair.Value.Trim();if(preview.Length>70)preview=preview[..70];
                threadCache=threadCache.Select(x=>x.Account==pair.Key.Account && x.Phone==pair.Key.Phone?x with{DraftPreview=preview}:x).ToArray();
            }
            catch(Exception){Error("此账号的草稿未保存。");}
        }
        if(active && changed)ReloadThreads(false);
    }
    private readonly HashSet<(string,string)> sending=new();
    internal event Action? Back;
    internal event Action<CenterPage,string>? RecordsRequested;
    internal void SetBackLabel(string label)
    {
        ToolTipService.SetToolTip(InboxBack,label);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(InboxBack,label);
    }
    private bool ThirdPrivate=>InboxMode.SelectedIndex==3;
    private bool IsGroupLane=>InboxMode.SelectedIndex is 1 or 2;
    private string LastPrivateOwner=>ThirdPrivate?"inbox.third.last":"inbox.assistant.last";
    private string PrivateRole=>ThirdPrivate?"三方":"助理";
    private string Account=>(Accounts.SelectedItem as CrmStore.AssistantAccount)?.Key??"";
    private Dictionary<string,string> assistantNames=new();
    private string Assistant(string key)=>assistantNames.GetValueOrDefault(key,key);
    private void LoadAssistants(string owner)
    {
        var all=CrmStore.Current.AssistantAccounts();
        AccountTone.Register(all.Select(a=>a.Key));
        var choices=all.Where(a=>a.ThirdParty==ThirdPrivate).ToArray();
        assistantNames=choices.ToDictionary(x=>x.Key,x=>x.Label);
        Accounts.ItemsSource=choices;
        Accounts.SelectedItem=choices.FirstOrDefault(x=>x.Key==owner)??choices.FirstOrDefault();
    }

    private async void AddAssistant(object sender,RoutedEventArgs args)=>await EditAssistant(null);
    private async void RenameAssistant(object sender,RoutedEventArgs args)
    {
        if(Account.Length>0)await EditAssistant(Account);
    }
    private async Task EditAssistant(string? existing)
    {
        var field=new TextBox{Header=PrivateRole+"名称",MaxLength=48,Text=existing==null?"":Assistant(existing)};
        var selected=existing;
        var thread=current;
        if(!await WorkspaceForms.Form(this,existing==null?"添加"+PrivateRole+"账号":"设置账号名称",existing==null?"创建账号":"保存姓名",()=>{
            if(!active || (existing!=null && existing!=Account))throw new InvalidOperationException("当前账号已变更。");
            selected=CrmStore.Current.SaveAssistantName(existing,field.Text,ThirdPrivate);
        },field) || !active || selected==null)return;
        updating=true;
        try{LoadAssistants(selected);}finally{updating=false;}
        RememberAssistant();
        RefreshThreads(existing!=null && thread!=null?(thread.Account,thread.Phone):null);
        RefreshProfile();RenderControls();
        if(existing==null)StartLogin();
    }
    private async void RemoveAssistant(object sender,RoutedEventArgs args)
    {
        var owner=Account;
        if(!active || owner.Length==0)return;
        var label=Assistant(owner);
        var dialog=new ContentDialog{
            XamlRoot=XamlRoot,RequestedTheme=ActualTheme,Title="移除"+PrivateRole+"账号「"+label+"」？",
            Content="将断开此账号并从工作台移除。聊天记录和草稿保存在本机，可在系统管理的账号管理中重新启用。",
            PrimaryButtonText="移除账号",CloseButtonText="取消",DefaultButton=ContentDialogButton.Close
        };
        if(await dialog.ShowAsync()!=ContentDialogResult.Primary || !active || Account!=owner)return;
        if(sending.Any(k=>k.Item1==owner)){Error("此账号正在发送消息，请在发送结束后移除。");return;}
        try{
            if(current?.Account==owner)RememberDraft();
            var pending=drafts.Where(d=>d.Key.Account==owner).ToArray();
            foreach(var draft in pending)CrmStore.Current.SaveDraft(owner,draft.Key.Phone,draft.Value);
            CrmStore.Current.SetAccountEnabled(owner,false);
            foreach(var draft in pending)drafts.Remove(draft.Key);
            current=null;StopChatTranslation();
            BridgeGateway.Private(owner).Stop();
            updating=true;
            try{LoadAssistants("");}finally{updating=false;}
            RememberAssistant();RefreshThreads(null);RenderControls();
            Feedback.Severity=InfoBarSeverity.Success;Feedback.Message="已移除账号「"+label+"」。";Feedback.ShowBriefly();
        }catch(Exception ex){Error("移除账号时遇到问题："+ex.Message);}
    }

    private readonly DispatcherTimer categoryTimer=new(){Interval=TimeSpan.FromSeconds(2)};
    private CrmStore.InboxChanges? categoryChanges;
    public sealed class ChatCategory(string? key) : INotifyPropertyChanged
    {
        public string? Key { get; }=key;
        public string Label=>Key??"不限";
        public int Count { get; private set; }
        // Empty categories stay in place (positions are muscle memory) but recede visually.
        public double Emphasis=>Count>0 || Key==null?1:.5;
        public event PropertyChangedEventHandler? PropertyChanged;
        internal void UpdateCount(int count)
        {
            if(Count==count)return;
            Count=count;
            PropertyChanged?.Invoke(this,new(nameof(Count)));
            PropertyChanged?.Invoke(this,new(nameof(Emphasis)));
        }
        public override string ToString()=>$"{Label}，{Count} 个会话";
    }

    private readonly ChatCategory[] categoryOptions=[new(null),..CrmStore.ChatCategories.Select(key=>new ChatCategory(key))];
    private bool categoryRefreshPending;

    private readonly InboxReadViewport readViewport;
    public PrivateDesk(){
        InitializeComponent();
        readViewport=new(Timeline,PrivateViewOwns,Error,
            (account,peer,through)=>CrmStore.Current.ReadPrivateThrough(account,peer,through),
            (account,peer,keys)=>{ _ = BridgeGateway.Private(account).MarkRead(peer,keys); });
        foreach(var page in CenterPage.All.Where(p=>p.Route=="普通 WS")){
            var item=new MenuFlyoutItem{Text=page.Tab};
            item.Click+=(_,_)=>{if(active && !IsGroupLane && Account.Length>0)RecordsRequested?.Invoke(page,Account);};
            RecordMenu.Items.Add(item);
        }
        composer=new ChatComposerKeys(Draft,SendDraft);
        CategoryFilter.ItemsSource=categoryOptions;
        CategoryFilter.SelectedIndex=0;
        categoryTimer.Tick+=(_,_)=>{
            if(!active || updating || categoryChanges==null)return;
            try{
                categoryRefreshPending |= categoryChanges.HasChanges();
                if(categoryRefreshPending){
                    categoryRefreshPending=false;
                    RefreshProfile();
                    ReloadThreads(false,true);
                }
            }catch(Microsoft.Data.Sqlite.SqliteException ex) when(ex.SqliteErrorCode is 5 or 6){ /* Refresh after the writer releases its lock. */ }
        };
        saveTimer.Tick+=(_,_)=>FlushDrafts();Unloaded+=(_,_)=>Leave();
        refreshTimer.Tick+=(_,_)=>{refreshTimer.Stop();if(active)ReloadThreads();};
    }
    internal void Enter(string account,(string Account,string Phone)? selected=null,bool useSourceAccount=false)
    {
        if(!active){
            ReadDeskLayout();
            ApplyCategoryPanel(CrmStore.Current.Preference(CategoryPreference,"1")=="1");
            WsDeviceSession.PrivateStateChanged+=RenderControls;
            WsDeviceSession.PrivateStateChanged+=QueueRowPortraits;
            WsDeviceSession.PrivateDataChanged+=DataChanged;
            LocalChatChannel.MessageChanged+=LocalMessageChanged;
            LocalChatChannel.TypingChanged+=LocalTyping;
            InlineChatTranslation.Saved+=TranslationSaved;
            active=true;
            categoryChanges=new(CrmStore.Current);categoryTimer.Start();
        }
        updating=true;
        if(selected!=null || useSourceAccount)InboxMode.SelectedIndex=CrmStore.Current.IsThirdParty(selected?.Account??account)?3:0;
        LoadAssistants(selected?.Account??(useSourceAccount?account:CrmStore.Current.Preference(LastPrivateOwner,account)));
        updating=false;
        ChatAreaChanged?.Invoke(true);

        PresentInbox();RefreshThreads(selected);
        RenderControls();RefreshProfile();QueueRowPortraits();
        // Collected history is enough: analyze the other conversations without opening each one.
        StartDialogueSweep();
        // The device bridge resumes itself; a configured WAHA endpoint connects when its desk opens.
        var bridge=BridgeGateway.Private(Account);
        if(bridge.Kind==BridgeKind.Waha && !bridge.Busy && bridge.HasSavedSession() &&
            CrmStore.Current.Preference("ws.paused/"+Account,"0")!="1")bridge.Start();
    }
    internal string InboxTitle=>InboxMode.SelectedIndex switch{1=>"客服群聊",2=>"VIP 群聊",3=>"三方私聊",_=>"助理私聊"};
    private bool PrivateViewOwns(string account,string peer)=>active && App.ChatWindowActive && !IsGroupLane &&
        current?.Account==account && current?.Phone==peer && findQuery.Length==0 && PinsView.IsChecked!=true;
    internal bool IsReading(string account,string peer)=>IsGroupLane
        ?active && GroupDesk.IsReading(account,peer):PrivateViewOwns(account,peer) && readViewport.AtEnd;
    internal string ReadDebug=>readViewport.DebugState;
    internal void ReadVisible(){
        if(!active || !App.ChatWindowActive)return;
        if(IsGroupLane)GroupDesk.ReadVisible();
        else if(current is {Through:>0})RenderTimeline();
    }
    internal void OpenPeer(string account,string peer){
        if(!CrmStore.Current.CanOpenInboxPeer(account,peer))return;
        if(CrmStore.IsGroupInbox(account)){
            InboxMode.SelectedIndex=CrmStore.VipSeat(account)?2:1;
            GroupDesk.Open(account);
            GroupDesk.OpenPeer(peer);
        }else{
            InboxMode.SelectedIndex=CrmStore.Current.IsThirdParty(account)?3:0;Search.Text="";CategoryFilter.SelectedIndex=0;InboxView.SelectedIndex=0;
            findQuery=FindTerm.Text="";FindToggle.IsChecked=false;FindBar.Visibility=Visibility.Collapsed;
            PinsView.IsChecked=false;limit=80;Timeline.ItemsSource=null;
            RefreshThreads((account,peer));
            if(Threads.SelectedItem!=null)Threads.ScrollIntoView(Threads.SelectedItem);
        }
    }
    internal void UpdateUnread(CrmStore.UnreadCount[] counts){
        void Set(int channel,InfoBadge badge,int count){
            badge.Value=count;badge.Visibility=count>0?Visibility.Visible:Visibility.Collapsed;
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetHelpText((ListBoxItem)InboxMode.Items[channel],
                count>0?$"{count} 条未读消息":"没有未读消息");
        }
        var third=CrmStore.Current.AssistantAccounts().Where(a=>a.ThirdParty).Select(a=>a.Key).ToHashSet();
        Set(0,PrivateUnread,counts.Where(c=>!CrmStore.IsGroupInbox(c.Account) && !third.Contains(c.Account)).Sum(c=>c.Count));
        Set(3,ThirdUnread,counts.Where(c=>third.Contains(c.Account)).Sum(c=>c.Count));
        Set(1,SupportUnread,counts.Where(c=>CrmStore.IsGroupInbox(c.Account) && !CrmStore.VipSeat(c.Account)).Sum(c=>c.Count));
        Set(2,VipUnread,counts.Where(c=>CrmStore.VipSeat(c.Account)).Sum(c=>c.Count));
        if(!active)return;
        if(IsGroupLane)GroupDesk.RefreshUnread();
        else DataChanged("","");
    }
    private void SwitchChannel(Microsoft.UI.Xaml.Input.KeyboardAccelerator sender,Microsoft.UI.Xaml.Input.KeyboardAcceleratorInvokedEventArgs args){
        if(!active || composer.Composing || GroupDesk.Composing)return;
        InboxMode.SelectedIndex=(int)sender.Key-(int)Windows.System.VirtualKey.Number1;
        args.Handled=true;
    }
    private void InboxModeChanged(object sender,SelectionChangedEventArgs args){
        if(!active || updating || GroupDesk==null)return;
        RememberDraft();
        Peer.Text="";NewPanel.Visibility=Visibility.Collapsed;
        SetThread(null);
        updating=true;
        try{LoadAssistants(CrmStore.Current.Preference(LastPrivateOwner,""));}finally{updating=false;}
        PresentInbox();
        if(!IsGroupLane)RefreshThreads(null);
        ChatAreaChanged?.Invoke(true);
    }
    private void PresentInbox(){
        ArrangeChannelBar(Shell.ActualWidth);
        bool groups=IsGroupLane;
        PrivateRecordsMenu.Visibility=groups?Visibility.Collapsed:Visibility.Visible;
        AddPrivateOwner.Content="添加"+PrivateRole;
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(AddPrivateOwner,"添加"+PrivateRole+"账号");
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(Accounts,"当前"+PrivateRole+"账号");
        PrivateBody.Visibility=PrivateAccountBar.Visibility=PrivateConnectionBar.Visibility=PrivateTools.Visibility=
            groups?Visibility.Collapsed:Visibility.Visible;
        GroupDesk.Visibility=groups?Visibility.Visible:Visibility.Collapsed;
        if(groups)GroupDesk.Open(CrmStore.Current.CurrentGroupSeat(InboxMode.SelectedIndex==1?CrmStore.SupportInbox:CrmStore.VipInbox));
        else {GroupDesk.ClosePane();ReadVisible();}
    }
    internal void Leave()
    {
        if(!active)return;
        GroupDesk.ClosePane();
        ClearReply();ExitMultiSelect();
        ChatAreaChanged?.Invoke(false);
        StopChatTranslation();
        profileGeneration++;profileOwner=profilePhone=null;contactOriginal=null;portraitViewer?.Close();
        categoryTimer.Stop();categoryChanges?.Dispose();categoryChanges=null;
        RememberDraft();active=false;renderVersion++;threadLoad++;FlushDrafts();refreshTimer.Stop();sweepCancel?.Cancel();WsDeviceSession.PrivateStateChanged-=RenderControls;WsDeviceSession.PrivateDataChanged-=DataChanged;LocalChatChannel.MessageChanged-=LocalMessageChanged;LocalChatChannel.TypingChanged-=LocalTyping;
        WsDeviceSession.PrivateStateChanged-=QueueRowPortraits;
        InlineChatTranslation.Saved-=TranslationSaved;
        ResetRowPortraits();
        currentQr=null;Qr.Source=null;Pairing.Visibility=Visibility.Collapsed;
    }
    private void BackClick(object sender,RoutedEventArgs e)=>Back?.Invoke();
    private void EscapeChat(Microsoft.UI.Xaml.Input.KeyboardAccelerator sender,Microsoft.UI.Xaml.Input.KeyboardAcceleratorInvokedEventArgs args)
    {
        if(!active || Visibility!=Visibility.Visible || composer.Composing || GroupDesk.Composing || XamlRoot==null)return;
        if(Microsoft.UI.Xaml.Media.VisualTreeHelper.GetOpenPopupsForXamlRoot(XamlRoot)
            .Any(p=>p.IsOpen && p.Child is not ToolTip))return;
        args.Handled=true;
        if(IsGroupLane){GroupDesk.Deselect();return;}
        if(multiSelect){ExitMultiSelect();return;}
        if(replyKey.Length>0){ClearReply();return;}
        if(current==null)return;
        conversationDismissed=true;
        updating=true;
        try{Threads.SelectedItem=null;}finally{updating=false;}
        SetThread(null);
        FlushDrafts();
        Search.Focus(FocusState.Programmatic);
    }
    private void DataChanged(string account,string phone)
    {
        if(active && !IsGroupLane && (account.Length==0 || assistantNames.ContainsKey(account)) && !refreshTimer.IsEnabled)refreshTimer.Start();
    }
    private void LocalTyping(string account,string phone,bool typing)
    {
        if(!active || IsGroupLane)return;
        UpdateTyping();
    }
    // A delivery tick changes no preview, so the open conversation redraws itself explicitly.
    private void LocalMessageChanged(string account,string phone)
    {
        if(!active || IsGroupLane){return;}
        if(current!=null && current.Account==account && current.Phone==phone)RenderTimeline();
        DataChanged(account,phone);
    }
    private void UpdateTyping()
    {
        bool typing=current!=null && LocalChatChannel.IsTyping(current.Account,current.Phone);
        TypingState.Text=typing?"对方正在输入…":"";
        TypingState.Visibility=typing?Visibility.Visible:Visibility.Collapsed;
    }
    private CrmStore.DeskThread[] threadCache=[];
    private int threadLoad;
    // Navigation that must select a row at once reads the rail synchronously.
    private void RefreshThreads((string Account,string Phone)? select,bool refreshMessages=true,bool onlyWhenChanged=false)
    {
        if(IsGroupLane)return;
        threadLoad++;
        threadCache=CrmStore.Current.PrivateThreads(ThirdPrivate);
        ApplyThreads(select,refreshMessages,onlyWhenChanged);
    }
    // Data changes re-read the rail off the UI thread; at 3000+ conversations the query takes tens of milliseconds.
    // A newer load or navigation supersedes an older one, and the selection is taken when the result lands.
    private async void ReloadThreads(bool refreshMessages=true,bool onlyWhenChanged=false)
    {
        if(!active || IsGroupLane)return;
        int ticket=++threadLoad;bool third=ThirdPrivate;var store=CrmStore.Current;
        CrmStore.DeskThread[] rows;
        try{rows=await Task.Run(()=>store.PrivateThreads(third));}
        catch(Microsoft.Data.Sqlite.SqliteException ex) when(ex.SqliteErrorCode is 5 or 6){categoryRefreshPending=true;return;}
        catch(Exception){if(active && ticket==threadLoad)Error("会话列表暂未更新，稍后会自动重试。");categoryRefreshPending=true;return;}
        if(!active || ticket!=threadLoad || IsGroupLane || third!=ThirdPrivate || !ReferenceEquals(store,CrmStore.Current))return;
        threadCache=rows;
        ApplyThreads(current==null?null:(current.Account,current.Phone),refreshMessages,onlyWhenChanged);
        VerifySendIssues();
        StartDialogueSweep();
    }
    // Search, filters and account choice only re-filter the cached rail.
    private void ApplyThreads((string Account,string Phone)? select,bool refreshMessages=true,bool onlyWhenChanged=false)
    {
        if(IsGroupLane)return;
        var search=Search.Text.Trim();
        var scoped=threadCache.Select(x=>x with {Assistant=Assistant(x.Account),SendWarning=sendIssues.ContainsKey((x.Account,x.Phone))})
            .Select(x=>drafts.TryGetValue((x.Account,x.Phone),out var pending)?x with {DraftPreview=pending}:x)
            .Where(x=>InboxView.SelectedIndex switch{1=>x.NeedsReply,2=>x.HasDraft,_=>true})
            .Where(x=>search.Length==0 || x.Title.Contains(search,StringComparison.CurrentCultureIgnoreCase) ||
                x.Phone.Contains(search,StringComparison.Ordinal) || x.Assistant.Contains(search,StringComparison.CurrentCultureIgnoreCase));
        var category=(CategoryFilter.SelectedItem as ChatCategory)?.Key;
        var counts=new Dictionary<string,int>(StringComparer.Ordinal);
        var matches=new List<CrmStore.DeskThread>();
        int total=0;
        foreach(var thread in scoped){
            total++;
            bool include=category==null;
            foreach(var label in thread.Categories){
                counts[label]=counts.GetValueOrDefault(label)+1;
                if(label==category)include=true;
            }
            if(include)matches.Add(thread);
        }
        foreach(var option in categoryOptions)
            option.UpdateCount(option.Key is null?total:counts.GetValueOrDefault(option.Key));
        var chosen=CategoryFilter.SelectedItem as ChatCategory??categoryOptions[0];
        CategoryToggleLabel.Text="分类 · "+chosen.Label+" "+chosen.Count;
        var visible=matches.ToArray();
        var existing=Threads.ItemsSource as System.Collections.ObjectModel.ObservableCollection<CrmStore.DeskThread>;
        if(onlyWhenChanged && existing!=null && existing.SequenceEqual(visible))return;
        ThreadCount.Text=visible.Length.ToString();
        EmptyRail.Text=category!=null?$"当前筛选下没有「{category}」会话":search.Length>0?"没有匹配的会话":InboxView.SelectedIndex switch{1=>"没有待回复的会话",2=>"没有已保存的草稿",_=>"暂无会话"};
        EmptyRail.Visibility=visible.Length==0?Visibility.Visible:Visibility.Collapsed;
        updating=true;
        if(existing!=null && existing.Count==visible.Length &&
            existing.Select(x=>(x.Account,x.Phone)).SequenceEqual(visible.Select(x=>(x.Account,x.Phone)))){
            for(int i=0;i<visible.Length;i++){
                if(existing[i]!=visible[i])existing[i]=visible[i];
                else visible[i]=existing[i];
            }
        }else Threads.ItemsSource=new System.Collections.ObjectModel.ObservableCollection<CrmStore.DeskThread>(visible);
        Threads.SelectedItem=select is {} key?visible.FirstOrDefault(x=>x.Account==key.Account && x.Phone==key.Phone):
            conversationDismissed?null:visible.FirstOrDefault(x=>x.Account==Account);
        updating=false;
        var selected=Threads.SelectedItem as CrmStore.DeskThread;
        bool previewTranslated=current!=null && selected!=null && current.PreviewMessageId==selected.PreviewMessageId &&
            current.Translation!=selected.Translation;
        // Any writer (device, background receiver, import) that adds a message to the open conversation redraws it.
        bool newTail=current!=null && selected!=null && current.Account==selected.Account && current.Phone==selected.Phone &&
            (current.PreviewMessageId!=selected.PreviewMessageId || current.At!=selected.At);
        SetThread(selected,refreshMessages || previewTranslated || newTail);
    }
    private void AccountSelected(object sender,SelectionChangedEventArgs e)
    {
        if(active && !updating){
            RememberAssistant();
            Feedback.IsOpen=false;ApplyThreads(null);
        }
    }
    private void RememberAssistant()
    {
        if(Account.Length==0)return;
        try{CrmStore.Current.SavePreference(LastPrivateOwner,Account);}
        catch(Microsoft.Data.Sqlite.SqliteException){Error("当前助理已切换，下次打开时可能需要重新选择。");}
    }
    private void ThreadSelected(object sender,SelectionChangedEventArgs e)
    {
        if(active && !updating)SetThread(Threads.SelectedItem as CrmStore.DeskThread);
    }
    private void SetThread(CrmStore.DeskThread? item,bool refreshMessages=true)
    {
        if(item!=null && (IsGroupLane || !assistantNames.ContainsKey(item.Account)))return;
        if(item!=null)conversationDismissed=false;
        bool same=current!=null && item!=null && current.Account==item.Account && current.Phone==item.Phone;

        if(!same && current!=null)RememberDraft();
        updating=true;current=item;
        if(!same){
            dialogueCancel?.Cancel();dialogueKey="";
            ClearReply();ExitMultiSelect();
            StopChatTranslation();draftTranslation=null;PinsView.IsChecked=false;PinsView.Visibility=Visibility.Collapsed;
            limit=80;findQuery="";FindTerm.Text="";FindToggle.IsChecked=false;FindBar.Visibility=Visibility.Collapsed;
            Draft.Text=item==null?"":drafts.TryGetValue((item.Account,item.Phone),out var draft)?draft:
                CrmStore.Current.Query("SELECT body FROM draft WHERE account=$p0 AND phone=$p1",item.Account,item.Phone).FirstOrDefault()?[0]??"";
        }
        if(item!=null && Account!=item.Account){
            Accounts.SelectedItem=Accounts.Items.OfType<CrmStore.AssistantAccount>().FirstOrDefault(a=>a.Key==item.Account);
            RememberAssistant();
        }
        CustomerLabels.Text=item?.CategoryLabel??"";
        CustomerLabels.Visibility=CustomerLabels.Text.Length>0?Visibility.Visible:Visibility.Collapsed;
        updating=false;AutoDiscover.IsChecked=Account.Length>0 && CrmStore.Current.AutoPrivate(Account);
        if(item!=null)_ = BridgeGateway.Private(item.Account).RetryReads(item.Phone);
        if(!same || profileOwner!=item?.Account || profilePhone!=item?.Phone)RefreshProfile();
        if(!same)Timeline.ItemsSource=null;
        if(!same || refreshMessages)RenderTimeline();
        UpdateTyping();
        ShowSendNotice();
        RenderControls();
    }
    private async void RenderTimeline()
    {
        int version=++renderVersion;
        MatchStatus.Visibility=Visibility.Collapsed;
        if(current==null){Timeline.ItemsSource=null;Title.Text="选择或打开一个会话";ComposerOwner.Text=HeaderPhone.Text="";HeaderPhone.Visibility=Visibility.Collapsed;Older.IsEnabled=false;return;}
        var thread=current;
        HeaderPhone.Text=thread.Phone;
        HeaderPhone.Visibility=thread.Title==thread.Phone?Visibility.Collapsed:Visibility.Visible;
        Title.Text=thread.Title;ChatPhoto.Initials=thread.Initial;ChatPhoto.DisplayName=thread.Title;
        var tone=AccountTone.For(thread.Account);
        OwnerDot.Fill=ComposerDot.Fill=OwnerChip.BorderBrush=tone;OwnerLabel.Text=thread.Assistant;
        ComposerOwner.Text=thread.Assistant+" 发送给 "+(thread.Title==thread.Phone?thread.Phone:thread.Title+" · "+thread.Phone);
        bool searching=findQuery.Length>0;
        var query=findQuery;int count=limit+1;bool pinsOnly=PinsView.IsChecked==true;
        try{
            var pins=await Task.Run(()=>CrmStore.Current.PrivatePinSummary(thread.Account,thread.Phone));
            if(!active || version!=renderVersion)return;
            if(pins.Count==0){pinsOnly=false;PinsView.IsChecked=false;}
            PinsView.Visibility=pins.Count>0?Visibility.Visible:Visibility.Collapsed;
            PinsView.Content=pinsOnly?$"返回全部消息  ·  已置顶 {pins.Count} 条":$"已置顶 {pins.Count} 条  ·  {pins.Preview}";
        }catch(Exception){if(active && version==renderVersion)Error("暂时无法读取置顶消息。");return;}
        CrmStore.DeskMessage[] rows;
        if(searching){
            EmptyTimeline.Visibility=Older.Visibility=Visibility.Collapsed;
            MatchStatus.Text="正在查找…";MatchStatus.Visibility=Visibility.Visible;
            try{rows=await Task.Run(()=>CrmStore.Current.FindPrivateMessages(thread.Account,thread.Phone,query,count,pinsOnly));}
            catch(Exception){if(active && version==renderVersion)MatchStatus.Text="查找失败，请重试。";return;}
            if(!active || version!=renderVersion)return;
            MatchStatus.Text="匹配记录 · "+Math.Min(rows.Length,limit)+(rows.Length>limit?"＋":"");
        }else{
            try{rows=await Task.Run(()=>CrmStore.Current.PrivateTimeline(thread.Account,thread.Phone,count,pinsOnly));}
            catch(Exception){if(active && version==renderVersion)Error("读取本地聊天记录失败。");return;}
            if(!active || version!=renderVersion)return;
        }
        Older.Content=searching?"更多匹配记录":"更早记录";
        EmptyTimeline.Visibility=rows.Length==0?Visibility.Visible:Visibility.Collapsed;
        EmptyTimelineLabel.Text=searching?"没有找到包含此关键词的消息":"此会话暂无本地文字";
        Older.IsEnabled=rows.Length>limit;Older.Visibility=Older.IsEnabled?Visibility.Visible:Visibility.Collapsed;
        DateTime? lastDate=null;
        // Quotes are read once for the whole window so an edit or deletion of the original shows through.
        var quotes=CrmStore.Current.ReplyPreviews(thread.Account,thread.Phone,
            rows.Where(r=>r.ReplyTo.Length>0).Select(r=>r.ReplyTo).Distinct().ToArray());
        var bubbles=rows.TakeLast(limit).Select(row=>{
            var at=DateTimeOffset.Parse(row.At).LocalDateTime;
            var day=lastDate==at.Date?"":at.Date==DateTime.Today?"今天":at.ToString("yyyy-MM-dd");
            lastDate=at.Date;
            bool outgoing=row.Direction=="发件";
            bool quoted=row.ReplyTo.Length>0;
            quotes.TryGetValue(row.ReplyTo,out var quote);
            return new Bubble(row.Body,(outgoing?"我":"对方")+" · "+at.ToString("HH:mm"),
                outgoing?HorizontalAlignment.Right:HorizontalAlignment.Left,day,thread.Account,thread.Phone,row.Key,row.Kind,row.Name,row.Mime){
                MessageId=row.Id,Pinned=row.Pinned,Translation=row.Translation,Status=row.Status,
                ReplyAuthor=quoted?quote.Author:"",ReplyText=quoted?(quote.Text.Length>0?quote.Text:"原消息不可用"):"",
                Deleted=row.Deleted,DeletedScope=row.DeletedScope,Edited=row.Edited,
                Starred=row.Starred,Forwarded=row.Forwarded,Reactions=row.Reactions,MyReactions=row.MyReactions};
        }).ToArray();
        bool followLatest=Timeline.ItemsSource==null;
        if(Timeline.ItemsSource is System.Collections.ObjectModel.ObservableCollection<Bubble> previous){
            if(previous.SequenceEqual(bubbles)){
                if(!searching && !pinsOnly)QueueDialogueAnalysis(thread);
                readViewport.Rendered(thread.Account,thread.Phone,!searching && !pinsOnly && bubbles.Length>0?thread.Through:0);
                return;
            }
            bool newTail=previous.Count==0 || (bubbles.Length>0 && previous[^1].MessageId!=bubbles[^1].MessageId);
            var scroller=newTail?CustomerCenter.FindScroll(Timeline):null;
            followLatest=previous.Count==0 || (newTail && !searching && !pinsOnly && scroller!=null &&
                scroller.ScrollableHeight-scroller.VerticalOffset<=2);
            int overlap=Math.Min(previous.Count,bubbles.Length);
            for(int i=0;i<overlap;i++)
                if(previous[i]!=bubbles[i])previous[i]=bubbles[i];
            while(previous.Count>bubbles.Length)previous.RemoveAt(previous.Count-1);
            for(int i=overlap;i<bubbles.Length;i++)previous.Add(bubbles[i]);
        }else Timeline.ItemsSource=new System.Collections.ObjectModel.ObservableCollection<Bubble>(bubbles);
        if(!searching && !pinsOnly)QueueDialogueAnalysis(thread);
        readViewport.Rendered(thread.Account,thread.Phone,!searching && !pinsOnly && bubbles.Length>0?thread.Through:0);
        if(followLatest && limit==80 && bubbles.Length>0)Timeline.ScrollIntoView(bubbles[^1]);
    }
    private async void RenderControls()
    {
        if(!active)return;
        PrivateRecordsMenu.IsEnabled=!IsGroupLane && Account.Length>0;
        var device=BridgeGateway.Private(Account);
        var state=device.State switch{
            "online"=>"已连接","paired"=>"手机已确认，正在建立连接","qr"=>"等待扫码","starting" or "connecting"=>"正在连接","reconnecting"=>"正在重连",
            "identity-conflict"=>"登录号码与已有账号绑定冲突。请切回原账号，或为新号码添加独立账号。","identity-unknown"=>"无法核对登录账号，已暂停收录","revoked"=>"手机已解除关联","busy"=>"设备被其他窗口占用","restricted"=>"账号不可用","runtime-missing"=>"登录组件缺失",
            "unconfigured"=>"WAHA 接入未配置，请在接入设置填写地址","unauthorized"=>"WAHA 服务拒绝了 API Key，请检查接入设置",
            "store-error"=>"无法打开本地加密会话","replaced"=>"连接被另一设备会话替代","session-error"=>"登录会话异常","failed"=>"连接中断",_=>"未连接"};
        Connection.Text=Assistant(Account)+" · "+state;
        AutoDiscover.IsEnabled=Account.Length>0 && !CrmStore.DemoMode;
        LoginButton.IsEnabled=Account.Length>0 && !device.Busy && !CrmStore.DemoMode;
        Disconnect.IsEnabled=device.Busy;
        ReceiveAttachments.IsEnabled=AutoDiscover.IsEnabled;
        ReceiveAttachments.IsChecked=Account.Length>0 && CrmStore.Current.ReceiveMediaEnabled(Account);
        bool online=OnlineOverride?.Invoke(Account)??device.State=="online";
        // A synthetic workspace answers locally, so its composer stays usable without a paired phone.
        bool local=LocalChatChannel.Enabled;
        bool ready=current!=null && Account==current.Account && (online || local);
        Reconnect.Visibility=current!=null && !device.Busy && !CrmStore.DemoMode && !online && !local?Visibility.Visible:Visibility.Collapsed;
        Reconnect.Content=device.HasSavedSession()?"恢复连接":"扫码登录";
        bool inFlight=current!=null && sending.Contains((current.Account,current.Phone));
        Attach.IsEnabled=ready && online && !inFlight;
        UpdateChatTools();
        Send.IsEnabled=ready && !draftBlocked && translationRequest==null && !string.IsNullOrWhiteSpace(Draft.Text) && !inFlight;
        SendLabel.Text=draftBlocked?"含中文":inFlight?"发送中…":"发送";
        // Say why sending is unavailable where the user is typing, not only in the header pill.
        ComposerState.Text=current==null?"":inFlight?"· 正在等待 WhatsApp 确认":
            !online?(local?"· 本地演示会话":CrmStore.DemoMode?"· 演示数据，不会真实发送":"· "+state+"，草稿已自动保存"):
            draftBlocked?"· 含中文，此账号禁止发送中文，可先翻译":
            translationRequest!=null?"· 正在翻译草稿":"";
        Draft.IsEnabled=current!=null;History.IsEnabled=ready && online;
        var history=current==null?"":device.History(current.Phone);
        HistoryState.Text=current!=null && current.Preview.Length>0 && history=="等待设备提供此会话的消息"
            ?"一对一私聊 · 已有本地记录":history;
        UpdateProfileConnection(device.State);
        var qr=device.Image;
        Pairing.Visibility=qr==null?Visibility.Collapsed:Visibility.Visible;
        ChatArea.Visibility=qr==null && current!=null?Visibility.Visible:Visibility.Collapsed;
        bool closed=qr==null && current==null && conversationDismissed && Account.Length>0;
        ClosedConversation.Visibility=closed?Visibility.Visible:Visibility.Collapsed;
        Welcome.Visibility=qr==null && current==null && !closed?Visibility.Visible:Visibility.Collapsed;
        bool autoSync=AutoDiscover.IsChecked==true && CrmStore.Current.AccountHistory(Account);
        SyncLabel.Text=autoSync?"立即同步":"开启会话自动同步";
        SyncSummary.Text=device.DirectoryCounts;
        SyncStatus.Text=string.Join(" · ",new[]{device.ArchiveStatus,device.ChatSyncStatus}.Where(s=>s.Length>0));
        Dot.Opacity=device.State=="online"?1:.4;
        SyncList.IsEnabled=!CrmStore.DemoMode && Account.Length>0;
        WelcomeTitle.Text=device.State=="online"?Assistant(Account)+" 已连接":Assistant(Account)+" · "+state;
        WelcomeHint.Text=device.State!="online"?"连接后，可在这里查看和回复此账号的私聊。":
            device.ChatSyncStatus.Length>0?device.ChatSyncStatus:
            Threads.Items.Count>0?"从左侧选择会话，查看消息或继续聊天。":"同步手机已有的一对一会话，或使用左侧的加号发起聊天。";
        WelcomeAction.Content=device.State=="online"?SyncLabel.Text:device.HasSavedSession()?"恢复连接":"扫码登录";
        WelcomeAction.IsEnabled=!CrmStore.DemoMode && Account.Length>0 && (device.State=="online" || !device.Busy);
        RemoveAssistantButton.IsEnabled=Account.Length>0;
        if(Account.Length==0){
            Connection.Text="未选择账号";WelcomeTitle.Text="添加"+PrivateRole+"账号";WelcomeHint.Text="输入账号名称，登录后即可开始聊天。";
            WelcomeAction.Content="添加"+PrivateRole;WelcomeAction.IsEnabled=true;
        }
        PairTitle.Text=Assistant(Account)+" · 扫码登录";
        if(ReferenceEquals(currentQr,qr))return;
        currentQr=qr;Qr.Source=null;
        if(qr==null)return;
        try{
            using var bytes=new MemoryStream(qr);using var stream=bytes.AsRandomAccessStream();
            var bitmap=new BitmapImage();await bitmap.SetSourceAsync(stream);
            if(active && ReferenceEquals(currentQr,qr))Qr.Source=bitmap;
        }catch{if(active && ReferenceEquals(currentQr,qr))Error("二维码显示失败，请重新登录。");}
    }
    internal void StartLogin(){if(Account.Length>0 && !CrmStore.DemoMode)BridgeGateway.Private(Account).Start();}
    private void ConnectClick(object sender,RoutedEventArgs e)=>StartLogin();
    private void DisconnectClick(object sender,RoutedEventArgs e)=>BridgeGateway.Private(Account).Pause();
    private async void DiscoveryClick(object sender,RoutedEventArgs e)
    {
        bool enabled=AutoDiscover.IsChecked==true;var owner=Account;
        if(enabled){
            var dialog=new ContentDialog{XamlRoot=XamlRoot,Title="自动收录 "+Assistant(owner)+" 的新私聊",
                Content="此账号收到或发出的新一对一文字会话将自动进入本机加密消息库。",
                PrimaryButtonText="启用",CloseButtonText="取消",DefaultButton=ContentDialogButton.Close};
            if(await dialog.ShowAsync()!=ContentDialogResult.Primary){AutoDiscover.IsChecked=false;RenderControls();return;}
        }
        try{await BridgeGateway.Private(owner).SetDiscovery(enabled);}catch(Exception ex){Error(ex.Message);}
        RenderControls();
    }
    private async void AddClick(object sender,RoutedEventArgs e)
    {
        try{
            var owner=Account;var phone=CrmStore.Normalize(Peer.Text);
            await BridgeGateway.Private(owner).AddPeer(phone);
            if(active && Account==owner){Peer.Text="";CategoryFilter.SelectedIndex=0;InboxView.SelectedIndex=0;NewPanel.Visibility=Visibility.Collapsed;Search.Text="";Feedback.IsOpen=false;RefreshThreads((owner,phone));}
        }catch(Exception ex){Error(ex.Message);}
    }
    private void PhrasesClick(object sender,RoutedEventArgs args)
    {
        if(current is not {} thread)return;
        var menu=new MenuFlyout();
        var phrases=CrmStore.Current.ReplyPhrases(thread.Account);
        var remove=new MenuFlyoutSubItem{Text="移除短语"};
        foreach(var phrase in phrases){
            var label=phrase.Body.ReplaceLineEndings(" ");
            if(label.Length>40)label=label[..40]+"…";
            var insert=new MenuFlyoutItem{Text=label};
            ToolTipService.SetToolTip(insert,phrase.Body);
            insert.Click+=(_,_)=>{
                if(current?.Account!=thread.Account || current.Phone!=thread.Phone)return;
                int start=Draft.SelectionStart;
                Draft.SelectedText=phrase.Body;
                Draft.SelectionStart=Math.Min(start+phrase.Body.Length,Draft.Text.Length);
                Draft.SelectionLength=0;Draft.Focus(FocusState.Programmatic);
            };
            menu.Items.Add(insert);
            var delete=new MenuFlyoutItem{Text=label};
            delete.Click+=(_,_)=>{
                if(current?.Account==thread.Account)CrmStore.Current.RemoveReplyPhrase(thread.Account,phrase.Key);
            };
            remove.Items.Add(delete);
        }
        if(phrases.Length>0){menu.Items.Add(new MenuFlyoutSeparator());menu.Items.Add(remove);}
        var add=new MenuFlyoutItem{Text="新增常用回复…"};
        add.Click+=async (_,_)=>{
            if(current?.Account!=thread.Account)return;
            var box=new TextBox{PlaceholderText="输入可重复使用的回复",MaxLength=1000,AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,MinWidth=280};
            var dialog=new ContentDialog{XamlRoot=XamlRoot,Title=thread.Assistant+" · 新增常用回复",Content=box,PrimaryButtonText="保存",CloseButtonText="取消",IsPrimaryButtonEnabled=false};
            box.TextChanged+=(_,_)=>dialog.IsPrimaryButtonEnabled=!string.IsNullOrWhiteSpace(box.Text);
            if(await dialog.ShowAsync()==ContentDialogResult.Primary && current?.Account==thread.Account){
                try{CrmStore.Current.AddReplyPhrase(thread.Account,box.Text);}
                catch(Exception ex){Error(ex.Message);}
            }
        };
        menu.Items.Add(add);
        Microsoft.UI.Xaml.Controls.Primitives.FlyoutBase.SetAttachedFlyout(Phrases,menu);
        menu.ShowAt(Phrases);
    }
    private void RememberDraft()
    {
        if(current==null)return;
        drafts[(current.Account,current.Phone)]=Draft.Text;
        saveTimer.Stop();saveTimer.Start();
    }
    private void DraftChanged(object sender,TextChangedEventArgs e)
    {
        if(!active || updating || current==null)return;
        RememberDraft();RenderControls();
    }
    private readonly ChatComposerKeys composer;
    private async void SendClick(object sender,RoutedEventArgs e)=>await SendDraft();
    private async Task SendDraft()
    {
        if(draftBlocked){Error("草稿含中文，当前助理已开启禁止发送中文。可以先翻译草稿。");return;}
        if(!active || IsGroupLane || current==null || Account!=current.Account || !assistantNames.ContainsKey(Account) || !Send.IsEnabled)return;
        var key=(current.Account,current.Phone);string body=Draft.Text;string contact=current.Title;
        if(!sending.Add(key))return;
        Feedback.IsOpen=false;RenderControls();
        string textId=WsDeviceSession.NewTextId();
        try{
            // The bubble appears at once, so a slow bridge or a refused send still shows what happened.
            CrmStore.Current.BeginOutgoingText(key.Account,key.Phone,textId,body);
            if(replyKey.Length>0){
                CrmStore.Current.SetMessageReply(key.Account,key.Phone,textId,replyKey);
                ClearReply();
            }
            RenderTimeline();
            if(LocalChatChannel.Enabled){
                LocalChatChannel.Accept(key.Account,key.Phone,textId);
                ClearDelivered(key,body);ResolveSend(key);
            }else{
                await (SendOverride?.Invoke(key.Account,key.Phone,body)??BridgeGateway.Private(key.Account).SendText(key.Phone,body,textId));
                CrmStore.Current.AdvanceMessageStatus(key.Account,key.Phone,textId,ChatStatus.Sent);
                ClearDelivered(key,body);ResolveSend(key);
            }
        }catch(SendNotDeliveredException ex){
            CrmStore.Current.AdvanceMessageStatus(key.Account,key.Phone,textId,ChatStatus.Failed);
            ReportSendFailure(key,contact,body,ex,media:false);
        }catch(SendUnconfirmedException ex){
            // It may have arrived; the clock stays until the device echo settles it.
            ReportSendFailure(key,contact,body,ex,media:false);
        }catch(ArgumentException ex){
            CrmStore.Current.DiscardOutgoingText(key.Account,key.Phone,textId);
            ReportSendFailure(key,contact,body,ex,media:false);
        }catch(Exception ex){
            CrmStore.Current.AdvanceMessageStatus(key.Account,key.Phone,textId,ChatStatus.Failed);
            ReportSendFailure(key,contact,body,ex,media:false);
        }
        finally{sending.Remove(key);RenderControls();RenderTimeline();}
    }
    private async void HistoryClick(object sender,RoutedEventArgs e)
    {
        try{if(current!=null)await BridgeGateway.Private(Account).RequestHistory(current.Phone);}catch(Exception ex){Error(ex.Message);}
    }
    private void OlderClick(object sender,RoutedEventArgs e){limit+=80;RenderTimeline();}
    private void CopyContactNumber(object sender,RoutedEventArgs e)
    {
        if(current!=null && active)CopyChatText(current.Phone,"号码已复制");
    }
    private async void RetryBubble(object sender,RoutedEventArgs e)
    {
        if(sender is not Button {DataContext:Bubble bubble} || bubble.Status!=ChatStatus.Failed)return;
        var owner=(bubble.Account,bubble.Phone);
        if(!active || current==null || current.Account!=bubble.Account || current.Phone!=bubble.Phone)return;
        if(!sending.Add(owner))return;
        // The bubble carries the stored source id; the transport keys on the bare message id.
        string key=bubble.Key.StartsWith("WS-CHAT/",StringComparison.Ordinal)?bubble.Key[8..]:bubble.Key;
        try{
            CrmStore.Current.AdvanceMessageStatus(bubble.Account,bubble.Phone,key,ChatStatus.Sending);
            RenderTimeline();RenderControls();
            if(LocalChatChannel.Enabled){
                LocalChatChannel.Accept(bubble.Account,bubble.Phone,key);
            }else{
                await BridgeGateway.Private(bubble.Account).SendText(bubble.Phone,bubble.Body,key);
                CrmStore.Current.AdvanceMessageStatus(bubble.Account,bubble.Phone,key,ChatStatus.Sent);
            }
            ResolveSend(owner);
        }catch(Exception ex){
            CrmStore.Current.AdvanceMessageStatus(bubble.Account,bubble.Phone,key,ChatStatus.Failed);
            ReportSendFailure(owner,current?.Title??bubble.Phone,bubble.Body,ex,media:false);
        }finally{sending.Remove(owner);RenderControls();RenderTimeline();}
    }
    private static readonly string[] ReactionChoices={"👍","❤️","😂","😮","😢","🙏"};
    private string replyKey="";
    private bool multiSelect;
    private void BubbleContextRequested(UIElement sender,Microsoft.UI.Xaml.Input.ContextRequestedEventArgs args)
    {
        if(sender is not FrameworkElement {DataContext:Bubble bubble})return;
        var menu=new MenuFlyout();PopulateBubbleMenu(menu,bubble);
        var options=new Microsoft.UI.Xaml.Controls.Primitives.FlyoutShowOptions();
        if(args.TryGetPosition(sender,out var point))options.Position=point;
        args.Handled=true;
        menu.ShowAt(sender,options);
    }
    private void MoreBubble(object sender,RoutedEventArgs e)
    {
        if(sender is not Button {DataContext:Bubble bubble} anchor)return;
        var menu=new MenuFlyout();PopulateBubbleMenu(menu,bubble);menu.ShowAt(anchor);
    }
    private void PopulateBubbleMenu(MenuFlyout menu,Bubble bubble)
    {
        menu.Items.Clear();
        bool mine=bubble.Outgoing;
        // Rewriting or revoking a message needs the phone to accept it; a real session cannot yet forward that.
        bool rewrite=LocalChatChannel.Enabled && !bubble.Deleted;
        void Add(string text,string glyph,Action? action=null,bool enabled=true,string? why=null)
        {
            var item=new MenuFlyoutItem{Text=text,IsEnabled=enabled};
            if(glyph.Length>0)item.Icon=new FontIcon{Glyph=glyph};
            if(!enabled && why!=null)ToolTipService.SetToolTip(item,why);
            if(action!=null)item.Click+=(_,_)=>action();
            menu.Items.Add(item);
        }
        if(!bubble.Deleted){
            Add("回复","",()=>BeginReply(bubble));
            Add("转发","",()=>_=ForwardTexts(new[]{bubble.Body}),bubble.Body.Length>0,"这条消息没有可转发的文字");
            Add(bubble.Starred?"取消星标":"星标","",()=>ToggleStar(bubble));
            Add("复制文字","",()=>CopyChatText(bubble.Body,"消息已复制"),bubble.Body.Length>0);
            var reactions=new MenuFlyoutSubItem{Text="表情回应"};
            foreach(var emoji in ReactionChoices){
                string chosen=emoji;
                var item=new MenuFlyoutItem{Text=chosen};
                item.Click+=(_,_)=>React(bubble,chosen);
                reactions.Items.Add(item);
            }
            menu.Items.Add(reactions);
        }
        if(mine && !bubble.Deleted){
            menu.Items.Add(new MenuFlyoutSeparator());
            Add("编辑","",()=>_=EditBubble(bubble),rewrite,rewrite?null:"真实会话暂不支持编辑");
        }
        menu.Items.Add(new MenuFlyoutSeparator());
        Add("仅在本机删除","",()=>DeleteBubble(bubble,false));
        if(mine && !bubble.Deleted)
            Add("对所有设备删除","",()=>DeleteBubble(bubble,true),rewrite,rewrite?null:"真实会话暂不支持撤回");
        if(!multiSelect){
            menu.Items.Add(new MenuFlyoutSeparator());
            Add("选择消息","",EnterMultiSelect);
        }
    }
    private void BeginReply(Bubble bubble)
    {
        if(!active || current==null || current.Account!=bubble.Account || current.Phone!=bubble.Phone || bubble.Deleted)return;
        replyKey=bubble.Key;
        ReplyBannerAuthor.Text="回复 "+(bubble.Outgoing?"我":"对方");
        ReplyBannerText.Text=bubble.Body.Length>120?bubble.Body[..120]+"…":bubble.Body;
        ReplyBanner.Visibility=Visibility.Visible;
        Draft.Focus(FocusState.Programmatic);
    }
    private void CancelReply(object sender,RoutedEventArgs e)=>ClearReply();
    private void ClearReply()
    {
        replyKey="";
        ReplyBannerAuthor.Text=ReplyBannerText.Text="";
        ReplyBanner.Visibility=Visibility.Collapsed;
    }
    private void ToggleStar(Bubble bubble)
    {
        if(!active || current==null || current.Account!=bubble.Account || current.Phone!=bubble.Phone)return;
        try{
            CrmStore.Current.SetMessageStar(bubble.Account,bubble.Phone,bubble.Key,!bubble.Starred);
            RenderTimeline();
            Feedback.Severity=InfoBarSeverity.Success;Feedback.Message=bubble.Starred?"已取消星标":"已加星标";Feedback.ShowBriefly();
        }catch(Exception ex){Error(ex.Message);}
    }
    private void React(Bubble bubble,string emoji)
    {
        if(!active || current==null || current.Account!=bubble.Account || current.Phone!=bubble.Phone)return;
        try{
            bool added=CrmStore.Current.ToggleReaction(bubble.Account,bubble.Phone,bubble.Key,emoji);
            RenderTimeline();
            Feedback.Severity=InfoBarSeverity.Success;Feedback.Message=added?"已添加回应 "+emoji:"已移除回应 "+emoji;Feedback.ShowBriefly();
        }catch(Exception ex){Error(ex.Message);}
    }
    private void DeleteBubble(Bubble bubble,bool everyone)
    {
        if(!active || current==null || current.Account!=bubble.Account || current.Phone!=bubble.Phone)return;
        try{
            CrmStore.Current.DeleteMessage(bubble.Account,bubble.Phone,bubble.Key,everyone);
            if(replyKey==bubble.Key)ClearReply();
            RenderTimeline();ReloadThreads(false);
            Feedback.Severity=InfoBarSeverity.Success;Feedback.Message=everyone?"已对所有设备删除这条消息":"已在本机删除这条消息";Feedback.ShowBriefly();
        }catch(Exception ex){Error(ex.Message);}
    }
    private async Task EditBubble(Bubble bubble)
    {
        if(!active || current==null || current.Account!=bubble.Account || current.Phone!=bubble.Phone)return;
        var box=new TextBox{Text=bubble.Body,AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,MaxLength=16000,MinWidth=320,Height=140};
        var dialog=new ContentDialog{XamlRoot=XamlRoot,Title="编辑消息",Content=box,PrimaryButtonText="保存",CloseButtonText="取消",DefaultButton=ContentDialogButton.Primary};
        if(await dialog.ShowAsync()!=ContentDialogResult.Primary)return;
        if(!active || current==null || current.Account!=bubble.Account || current.Phone!=bubble.Phone)return;
        try{
            CrmStore.Current.EditMessage(bubble.Account,bubble.Phone,bubble.Key,box.Text);
            if(replyKey==bubble.Key)ReplyBannerText.Text=box.Text.Length>120?box.Text[..120]+"…":box.Text;
            RenderTimeline();ReloadThreads(false);
            Feedback.Severity=InfoBarSeverity.Success;Feedback.Message="消息已更新";Feedback.ShowBriefly();
        }catch(Exception ex){Error(ex.Message);}
    }
    // Forwarding copies the text into another conversation as a new outgoing message, marked as forwarded.
    private async Task ForwardTexts(string[] texts)
    {
        if(!active || current==null || texts.Length==0)return;
        var targets=threadCache.Where(t=>assistantNames.ContainsKey(t.Account)).ToArray();
        if(targets.Length==0){Error("暂无可转发的会话。");return;}
        var picker=new ComboBox{MinWidth=320,ItemsSource=targets.Select(t=>t.Title+" · "+Assistant(t.Account)+" · "+t.Phone).ToArray(),SelectedIndex=0};
        var dialog=new ContentDialog{XamlRoot=XamlRoot,Title=texts.Length==1?"转发消息":"转发 "+texts.Length+" 条消息",
            Content=picker,PrimaryButtonText="发送",CloseButtonText="取消",DefaultButton=ContentDialogButton.Primary};
        if(await dialog.ShowAsync()!=ContentDialogResult.Primary || !active || picker.SelectedIndex<0)return;
        var target=targets[picker.SelectedIndex];
        int done=0;
        foreach(var text in texts)if(await DeliverForward(target,text))done++;
        if(done>0){
            Feedback.Severity=InfoBarSeverity.Success;Feedback.Message=$"已转发 {done} 条消息到 {target.Title}";Feedback.ShowBriefly();
        }
    }
    private async Task<bool> DeliverForward(CrmStore.DeskThread target,string body)
    {
        if(string.IsNullOrWhiteSpace(body))return false;
        var device=BridgeGateway.Private(target.Account);
        if(!LocalChatChannel.Enabled && device.State!="online"){
            Error(Assistant(target.Account)+" 未连接，无法转发到 "+target.Title+"。");return false;
        }
        string id=WsDeviceSession.NewTextId();
        try{
            CrmStore.Current.BeginOutgoingText(target.Account,target.Phone,id,body);
            CrmStore.Current.SetMessageForwarded(target.Account,target.Phone,id);
            if(LocalChatChannel.Enabled)LocalChatChannel.Accept(target.Account,target.Phone,id);
            else{
                await device.SendText(target.Phone,body,id);
                CrmStore.Current.AdvanceMessageStatus(target.Account,target.Phone,id,ChatStatus.Sent);
            }
            if(active && current!=null && current.Account==target.Account && current.Phone==target.Phone)RenderTimeline();
            return true;
        }catch(Exception ex){
            CrmStore.Current.AdvanceMessageStatus(target.Account,target.Phone,id,ChatStatus.Failed);
            Error("转发到 "+target.Title+" 失败："+ex.Message);return false;
        }
    }
    private Bubble[] SelectedBubbles=>Timeline.SelectedItems.OfType<Bubble>().ToArray();
    private void EnterMultiSelect()
    {
        if(!active || current==null)return;
        multiSelect=true;
        Timeline.SelectionMode=ListViewSelectionMode.Multiple;
        Timeline.SelectionChanged-=MultiSelectionChanged;
        Timeline.SelectionChanged+=MultiSelectionChanged;
        MultiBar.Visibility=Visibility.Visible;
        UpdateMultiCount();
    }
    private void UpdateMultiCount()=>MultiCount.Text=Timeline.SelectedItems.Count==0?"点选要操作的消息":$"已选择 {Timeline.SelectedItems.Count} 条";
    private void MultiSelectionChanged(object sender,SelectionChangedEventArgs e){if(multiSelect)UpdateMultiCount();}
    private void ExitMultiSelect()
    {
        if(!multiSelect)return;
        multiSelect=false;
        Timeline.SelectionChanged-=MultiSelectionChanged;
        Timeline.SelectedItems.Clear();
        Timeline.SelectionMode=ListViewSelectionMode.None;
        MultiBar.Visibility=Visibility.Collapsed;
    }
    private void CancelMultiSelect(object sender,RoutedEventArgs e)=>ExitMultiSelect();
    private void CopySelected(object sender,RoutedEventArgs e)
    {
        var texts=SelectedBubbles.Where(b=>!b.Deleted && b.Body.Length>0).Select(b=>b.Body).ToArray();
        if(texts.Length==0){Error("所选消息没有可复制的文字。");return;}
        CopyChatText(string.Join("\n\n",texts),texts.Length==1?"消息已复制":$"已复制 {texts.Length} 条消息");
    }
    private async void DeleteSelected(object sender,RoutedEventArgs e)
    {
        var chosen=SelectedBubbles;
        if(chosen.Length==0){Error("请先选择消息。");return;}
        var dialog=new ContentDialog{XamlRoot=XamlRoot,Title=$"在本机删除 {chosen.Length} 条消息？",
            Content="这些消息只会从本机隐藏，对方的聊天记录不受影响。",
            PrimaryButtonText="删除",CloseButtonText="取消",DefaultButton=ContentDialogButton.Close};
        if(await dialog.ShowAsync()!=ContentDialogResult.Primary || !active || current==null)return;
        var thread=current;int done=0,failed=0;
        foreach(var bubble in chosen){
            try{CrmStore.Current.DeleteMessage(thread.Account,thread.Phone,bubble.Key,false);done++;}
            catch(Exception){failed++;}
        }
        ExitMultiSelect();RenderTimeline();ReloadThreads(false);
        if(failed>0)Error($"已在本机删除 {done} 条消息，{failed} 条未能删除。");
        else{Feedback.Severity=InfoBarSeverity.Success;Feedback.Message=$"已在本机删除 {done} 条消息";Feedback.ShowBriefly();}
    }
    private async void ForwardSelected(object sender,RoutedEventArgs e)
    {
        var texts=SelectedBubbles.Where(b=>!b.Deleted && b.Body.Length>0).Select(b=>b.Body).ToArray();
        if(texts.Length==0){Error("所选消息没有可转发的文字。");return;}
        await ForwardTexts(texts);
        if(active)ExitMultiSelect();
    }
    private void CopyBubble(object sender,RoutedEventArgs e)
    {
        if(sender is Button {DataContext:Bubble bubble} && active && current?.Account==bubble.Account && current.Phone==bubble.Phone)
            CopyChatText(bubble.Body,"消息已复制");
    }
    private void CopyChatText(string value,string confirmation)
    {
        if(value.Length==0)return;
        try{
            var content=new Windows.ApplicationModel.DataTransfer.DataPackage();
            content.SetText(value);
            Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(content);
            Feedback.Severity=InfoBarSeverity.Success;Feedback.Message=confirmation;Feedback.ShowBriefly();
        }catch(Exception){Error("剪贴板暂不可用，请重试。");}
    }
    private void Error(string message){Feedback.Severity=InfoBarSeverity.Warning;Feedback.Message=message;Feedback.ShowBriefly();}
}
