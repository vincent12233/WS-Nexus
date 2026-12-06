using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace WSNexus;

public sealed partial class GroupInboxDesk : UserControl
{
    private sealed record Room(string Id,string Name,string Token,int Unread,long Through,bool HasDraft){
        public string SyncLabel=>(HasDraft?"草稿 · ":"")+(Token.Length>0?"同步已开启":"尚未启用");
        public bool SendWarning{get;init;}
        public override string ToString()=>Unread>0?$"{Name}，{Unread} 条未读，{SyncLabel}":$"{Name}，{SyncLabel}";
    }
    // One rendered group message. InlineChatTranslation binds to this, so the translated text stays under the
    // original after scrolling, switching groups or reopening the desk.
    public sealed record Line{
        public string Account{get;init;}="";public string GroupId{get;init;}="";public string Author{get;init;}="";
        public string Id{get;init;}="";public string Caption{get;init;}="";public string Text{get;init;}="";
        public string Translation{get;init;}="";public HorizontalAlignment Alignment{get;init;}
        public Microsoft.UI.Xaml.Media.Brush Surface=>(Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources[
            Alignment==HorizontalAlignment.Right?"NexusSelectedSurfaceBrush":"NexusSurfaceBrush"];
    }
    // A group message that may not have reached WhatsApp. It belongs to the group, not the visible pane, so the
    // row keeps its marker and the notice follows the user back to that group.
    private sealed record SendIssue(string Name,string Body,string? Key,bool Unsent);
    private readonly Dictionary<(string,string),SendIssue> issues=new();
    // Test seams: a native check drives sends without a connected device.
    internal static Func<string,string,string,Task<string>>? SendOverride;
    internal static bool? OnlineOverride;
    private sealed record HistoryView(string Group,string Query,CrmStore.GroupCursor? Page,CrmStore.GroupCursor?[] Previous);
    private readonly Dictionary<string,HistoryView> historyByAccount=new();
    private readonly Dictionary<string,string> selected=new(), filters=new();
    private readonly Dictionary<(string,string),string> dirtyDrafts=new();
    private readonly DispatcherTimer saveDrafts=new(){Interval=TimeSpan.FromMilliseconds(450)};
    private bool restoringDraft,shuttingDown;
    private string term="";
    private System.Threading.CancellationTokenSource? lookup;
    private readonly HashSet<(string,string)> pending=new();
    private Room[] rooms=[];
    private Room? room;
    private WsDeviceSession? device;
    private string account="";
    private bool rendering,changingWatch;
    private byte[]? shownQr;
    private readonly ChatComposerKeys composer;
    internal bool Composing=>composer.Composing;
    private readonly InboxReadViewport readViewport;
    public GroupInboxDesk(){InitializeComponent();readViewport=new(Messages,GroupViewOwns,Warn);composer=new ChatComposerKeys(Draft,SendDraft);
        saveDrafts.Tick+=(_,_)=>FlushGroupDrafts();Unloaded+=(_,_)=>FlushGroupDrafts();}

    internal void Open(string name){
        if(account==name && device!=null)return;
        ClosePane();
        account=name;
        string design=CrmStore.VipSeat(name)?"VipChat":"SupportChat";
        RoleIcon.Design=WelcomeIcon.Design=design;
        RoleTile.Style=WelcomeTile.Style=ModuleMark.ToneStyle(design,"Tile");
        AccountTone.RegisterMore([name]);
        SeatDot.Background=AccountTone.For(name);
        Heading.Text=name;
        try{
            CrmStore.Current.EnsureGroupInbox(name);
            var role=CrmStore.VipSeat(name)?CrmStore.VipInbox:CrmStore.SupportInbox;
            if(CrmStore.Current.Preference("ws.group.seat/"+role,role)!=name)CrmStore.Current.SavePreference("ws.group.seat/"+role,name);
            device=WsDeviceSession.ForGroupInbox(name);
            device.Changed+=DeviceChanged;
            device.GroupTextChanged+=MessageChanged;
            rendering=true;FindGroup.Text=filters.GetValueOrDefault(account,"");rendering=false;
            RefreshRooms();
        }catch(Exception ex){Pair.IsEnabled=Refresh.IsEnabled=false;Warn(ex.Message);}
    }
    private async void SwitchSeat(object sender,RoutedEventArgs args){
        string original=account;
        if(device==null || original.Length==0)return;
        try{
            var role=CrmStore.VipSeat(original)?CrmStore.VipInbox:CrmStore.SupportInbox;
            var store=CrmStore.Current;
            var picker=new ComboBox{Header="已保存的账号",ItemsSource=store.GroupSeats(role),SelectedItem=original,HorizontalAlignment=HorizontalAlignment.Stretch};
            var dialog=new ContentDialog{XamlRoot=XamlRoot,Title="切换"+role,Content=picker,PrimaryButtonText="切换",SecondaryButtonText="新增账号并扫码",CloseButtonText="取消"};
            var choice=await dialog.ShowAsync();
            if(account!=original || choice==ContentDialogResult.None)return;
            if(choice==ContentDialogResult.Secondary){Open(store.NewDeviceSeat(role));device?.ConnectInbox();}
            else if(picker.SelectedItem is string saved){Open(saved);}
        }catch(Exception ex){Warn(ex.Message);}
    }
    internal void ClosePane(){
        lookup?.Cancel();
        if(account.Length>0){
            if(room!=null)historyByAccount[account]=new(room.Id,term,before,historyPages.ToArray());
            else historyByAccount.Remove(account);
            FlushGroupDrafts();
            filters[account]=FindGroup.Text;
        }
        if(device!=null){device.Changed-=DeviceChanged;device.GroupTextChanged-=MessageChanged;}
        device=null;account="";room=null;rooms=[];shownQr=null;changingWatch=false;
        rendering=true;Rooms.ItemsSource=null;Messages.ItemsSource=null;Draft.Text="";rendering=false;
        QrImage.Source=null;QrImage.Visibility=Conversation.Visibility=Visibility.Collapsed;Welcome.Visibility=Visibility.Visible;
        Status.Text=WelcomeText.Text="";Feedback.IsOpen=false;
    }
    internal void Deselect(){Rooms.SelectedItem=null;}
    internal void ShutDown(){
        shuttingDown=true;lookup?.Cancel();
        if(device!=null){device.Changed-=DeviceChanged;device.GroupTextChanged-=MessageChanged;}
        FlushGroupDrafts();
    }
    internal void FlushGroupDrafts(){
        saveDrafts.Stop();
        if(dirtyDrafts.Count==0)return;
        foreach(var (key,text) in dirtyDrafts.ToArray()){
            try{CrmStore.Current.SaveGroupDraft(key.Item1,key.Item2,text);dirtyDrafts.Remove(key);}
            catch(Exception){Warn("群草稿尚未保存，请检查本地工作区。");return;}
        }
        if(!shuttingDown && device!=null && IsLoaded)DeviceChanged();
    }
    private void Warn(string value){Feedback.Message=value;Feedback.IsOpen=true;}
    private void DeviceChanged(){if(device==null)return;try{RefreshRooms();}catch(Exception e){Warn(e.Message);}}
    private void RefreshRooms(){
        var next=CrmStore.Current.InboxGroups(account)
            .Select(x=>new Room(x[0],x[1],x[2],int.Parse(x[3]),long.Parse(x[4]),x[5]=="1"){SendWarning=issues.ContainsKey((account,x[0]))}).ToArray();
        if(!rooms.SequenceEqual(next) || Rooms.ItemsSource==null){rooms=next;ApplyFilter();}
        RenderState();
    }
    private void FilterChanged(object sender,TextChangedEventArgs e){if(!rendering && device!=null)ApplyFilter();}
    private void ApplyFilter(){
        var visible=rooms.Where(r=>r.Name.Contains(FindGroup.Text,StringComparison.OrdinalIgnoreCase) ||
            r.Id.Contains(FindGroup.Text,StringComparison.OrdinalIgnoreCase)).ToArray();
        string? wanted=selected.GetValueOrDefault(account);
        rendering=true;Rooms.ItemsSource=visible;Rooms.SelectedItem=visible.FirstOrDefault(r=>r.Id==wanted);rendering=false;
        ListTitle.Text=$"群组 · {visible.Length}";
        SelectRoom(Rooms.SelectedItem as Room);
    }
    private void RoomSelected(object sender,SelectionChangedEventArgs e){
        if(rendering || device==null)return;
        if(Rooms.SelectedItem is Room next)selected[account]=next.Id;else selected.Remove(account);
        SelectRoom(Rooms.SelectedItem as Room);
    }
    private void SelectRoom(Room? next){
        bool changed=room?.Id!=next?.Id;
        bool newMessages=room?.Through!=next?.Through;
        if(changed && dirtyDrafts.Count>0){saveDrafts.Stop();saveDrafts.Start();}
        room=next;
        if(changed || next==null){
            before=oldest=null;historyPages.Clear();
            ResetLookup();Messages.ItemsSource=null;HistoryBar.Visibility=EmptyRoom.Visibility=Visibility.Collapsed;
            if(next!=null && historyByAccount.Remove(account,out var saved) && saved.Group==next.Id){
                term=FindText.Text=saved.Query;
                before=saved.Page;
                foreach(var cursor in saved.Previous.Reverse())historyPages.Push(cursor);
                ExitFind.Visibility=term.Length>0?Visibility.Visible:Visibility.Collapsed;
            }
            restoringDraft=true;
            try{Draft.Text=next==null?"":dirtyDrafts.TryGetValue((account,next.Id),out var cached)?cached:CrmStore.Current.GroupDraft(account,next.Id);}
            finally{restoringDraft=false;}
            LoadMessages();
        }
        else if(newMessages && term.Length==0 && before==null)LoadMessages();
        RenderState();
    }
    internal bool IsReading(string owner,string peer)=>GroupViewOwns(owner,peer) && readViewport.AtEnd;
    private bool GroupViewOwns(string owner,string peer)=>term.Length==0 && before==null && account==owner && room?.Id==peer && device?.Image==null && App.ChatWindowActive;
    internal void RefreshUnread(){if(device!=null)DeviceChanged();}
    internal void ReadVisible(){if(room!=null && room.Through>0)LoadMessages();}
    internal void OpenPeer(string jid){
        historyByAccount.Remove(account);
        ResetLookup();before=null;historyPages.Clear();selected[account]=jid;FindGroup.Text="";ApplyFilter();
        Messages.ItemsSource=null;LoadMessages();
        if(Rooms.SelectedItem!=null)Rooms.ScrollIntoView(Rooms.SelectedItem);
    }
    private void MessageChanged(string jid){
        if(room?.Id==jid && term.Length==0 && before==null){try{LoadMessages();}catch(Exception e){Warn(e.Message);}}
    }
    private readonly Stack<CrmStore.GroupCursor?> historyPages=new();
    private CrmStore.GroupCursor? before,oldest;
    private void PageHistory(object sender,RoutedEventArgs e){
        if(room==null)return;
        if(ReferenceEquals(sender,Earlier) && oldest!=null){historyPages.Push(before);before=oldest;}
        else if(ReferenceEquals(sender,Later) && historyPages.Count>0)before=historyPages.Pop();
        else if(ReferenceEquals(sender,Latest)){historyPages.Clear();before=null;}
        else return;
        Messages.ItemsSource=null;LoadMessages();
    }
    private void ResetLookup(){
        lookup?.Cancel();term="";FindText.Text="";ExitFind.Visibility=Visibility.Collapsed;
    }
    private void SearchHistory(AutoSuggestBox sender,AutoSuggestBoxQuerySubmittedEventArgs e){
        term=e.QueryText.Trim();before=null;historyPages.Clear();Messages.ItemsSource=null;
        ExitFind.Visibility=term.Length>0?Visibility.Visible:Visibility.Collapsed;
        LoadMessages();
    }
    private void ExitSearch(object sender,RoutedEventArgs e){
        ResetLookup();before=null;historyPages.Clear();Messages.ItemsSource=null;LoadMessages();
    }
    private (string,string) displayedRoom;
    private async void LoadMessages(){
        lookup?.Cancel();
        if(shuttingDown)return;
        if(room==null){Messages.ItemsSource=null;return;}
        var request=new System.Threading.CancellationTokenSource();
        lookup=request;
        var owner=account;var target=room;var cursor=before;var query=term;
        string[][] page;
        try{
            page=await Task.Run(()=>CrmStore.Current.RecentGroupTexts(owner,target.Id,cursor,query,request.Token),request.Token);
            if(request.IsCancellationRequested || room?.Id!=target.Id || account!=owner)return;
        }catch(OperationCanceledException){return;}
        catch(Exception){if(!request.IsCancellationRequested)Warn("读取群消息失败，请重试。");return;}
        finally{if(lookup==request)lookup=null;request.Dispose();}
        var rows=page.Take(CrmStore.GroupPageSize).Reverse().ToArray();
        oldest=rows.Length==0?null:new(long.Parse(rows[0][2]),rows[0][4],rows[0][0]);
        Earlier.IsEnabled=page.Length>CrmStore.GroupPageSize;
        HistoryBar.Visibility=before!=null || Earlier.IsEnabled?Visibility.Visible:Visibility.Collapsed;
        Latest.Visibility=Later.Visibility=before!=null?Visibility.Visible:Visibility.Collapsed;
        var lines=rows.Select(x=>new Line{
            Account=owner,GroupId=target.Id,Author=x[0],Id=x[4],Translation=x[5],
            Caption=x[0].Split('@')[0]+" · "+DateTimeOffset.FromUnixTimeSeconds(long.Parse(x[2])).LocalDateTime.ToString("MM-dd HH:mm"),
            Text=x[1],Alignment=x[3]=="1"?HorizontalAlignment.Right:HorizontalAlignment.Left}).ToArray();
        var previous=Messages.ItemsSource as Line[];
        bool sameRoom=displayedRoom==(account,room.Id);
        if(!sameRoom || previous==null || !previous.SequenceEqual(lines)){
            var scroll=CustomerCenter.FindScroll(Messages);
            bool follow=!sameRoom || previous==null || previous.Length==0 || scroll==null || scroll.ScrollableHeight-scroll.VerticalOffset<=2;
            double offset=scroll?.VerticalOffset??0;
            displayedRoom=(account,room.Id);Messages.ItemsSource=lines;
            if(lines.Length>0 && follow)Messages.ScrollIntoView(before==null?lines[^1]:lines[0]);
            else if(!follow)scroll?.ChangeView(null,offset,null,true);
        }
        EmptyRoom.Text=query.Length>0?"本群没有匹配的消息。":room.Token.Length>0?"已开启同步，等待此群的新消息。":"启用此群后，可在这里接收和回复群消息。";
        EmptyRoom.Visibility=lines.Length==0?Visibility.Visible:Visibility.Collapsed;
        readViewport.Rendered(owner,target.Id,query.Length==0 && cursor==null && lines.Length>0?target.Through:0);
    }
    private void RenderState(){
        // The send notice follows the visible group even when no device session is attached.
        ShowSendNotice();
        if(device==null)return;
        bool online=device.State=="online", qr=device.Image!=null;
        Status.Text=device.State switch{"online"=>string.Join(" · ",new[]{"已连接",device.DirectoryStatus,device.ArchiveStatus}.Where(s=>s.Length>0)),"starting" or "connecting"=>"正在连接",
            "paired"=>"手机已确认，正在建立连接","qr"=>"等待扫码","reconnecting"=>"正在重新连接","busy"=>"此账号已在另一窗口使用","idle"=>"未连接",
            "identity-conflict"=>"登录号码与现有绑定冲突。换新号码请点「切换账号 → 新增账号并扫码」。","identity-unknown"=>"无法核对登录账号，已暂停收录","revoked"=>"手机已解除关联","runtime-missing"=>"缺少本地连接组件","session-error"=>"登录信息失效，请重新关联设备","store-error"=>"无法读取本机登录信息","restricted"=>"当前账号无连接权限","replaced"=>"连接已被其他设备替代",_=>"连接已断开，可点恢复连接"};
        Pair.Content=device.Busy?"断开连接":device.HasSavedSession()?"恢复连接":"扫码登录";
        Pair.IsEnabled=true;Refresh.IsEnabled=online;
        WelcomeTitle.Text=qr?"关联群账号":!online && rooms.Length==0?"连接"+Heading.Text:"选择要查看的群";
        WelcomeText.Text=qr?"在手机 WhatsApp 的「关联设备」中扫描此码。":
            !online && rooms.Length==0?"登录此专席账号后，这里会显示它已加入的群。":
            CrmStore.VipSeat(account)?"选择一个群，再开启 VIP 群同步。已关联的在群客户会进入客户运营中心的 VIP 名单。":"选择客服群，查看并回复群消息。";
        Welcome.Visibility=room==null || qr?Visibility.Visible:Visibility.Collapsed;
        Conversation.Visibility=room!=null && !qr?Visibility.Visible:Visibility.Collapsed;
        QrImage.Visibility=qr?Visibility.Visible:Visibility.Collapsed;
        if(shownQr!=device.Image){shownQr=device.Image;_ = DisplayQr(shownQr);}
        if(room==null)return;
        RoomName.Text=room.Name;
        SendContext.Text="发送身份 · "+Heading.Text+"   /   "+room.Name;
        bool enabled=room.Token.Length>0;
        RoomScope.Text=room.Id+" · "+(enabled?device.GroupWatchStatus(room.Id):"尚未启用");
        Watch.Content=enabled?"停止此群同步":CrmStore.VipSeat(account)?"启用 VIP 群同步":"启用客服群聊";
        Watch.IsEnabled=!changingWatch && online;
        Draft.IsEnabled=enabled;UpdateSend();
    }
    private async Task DisplayQr(byte[]? bytes){
        if(bytes==null){QrImage.Source=null;return;}
        try{var image=await ChatAttachmentView.Picture(bytes,320);if(bytes==shownQr)QrImage.Source=image;}
        catch(Exception e){if(bytes==shownQr)Warn(e.Message);}
    }
    private void DraftChanged(object sender,TextChangedEventArgs e){
        if(Send!=null)UpdateSend();
        if(room==null || restoringDraft || rendering)return;
        dirtyDrafts[(account,room.Id)]=Draft.Text;saveDrafts.Stop();saveDrafts.Start();
    }
    private void UpdateSend()=>Send.IsEnabled=OnlineOverride==true || (OnlineOverride==null && device?.State=="online") &&
        room is {Token.Length:>0} && !string.IsNullOrWhiteSpace(Draft.Text) && !pending.Contains((account,room.Id));
    private void PairClick(object sender,RoutedEventArgs args){
        try{if(device?.Busy==true)device.PauseInbox();else device?.ConnectInbox();}catch(Exception e){Warn(e.Message);}
    }
    private async void RefreshClick(object sender,RoutedEventArgs args){
        var session=device;if(session==null)return;
        try{await session.RefreshGroups();}catch(Exception e){if(session==device)Warn(e.Message);}
    }
    private async void WatchClick(object sender,RoutedEventArgs args){
        var session=device;var target=room;if(session==null || target==null)return;
        changingWatch=true;RenderState();
        try{await session.ApplyWatch(target.Id,target.Token.Length==0);}
        catch(Exception e){if(session==device)Warn(e.Message);}
        finally{if(session==device){changingWatch=false;DeviceChanged();}}
    }
    private async void SendClick(object sender,RoutedEventArgs args)=>await SendDraft();
    private async Task SendDraft(){
        var target=room;var session=device;
        if(target==null || !Send.IsEnabled || (session==null && SendOverride==null))return;
        var key=(account,target.Id);var text=Draft.Text;
        FlushGroupDrafts();pending.Add(key);UpdateSend();
        try{
            string sent=SendOverride!=null?await SendOverride(key.account,key.Id,text)
                :await session!.SendGroupText(target.Id,target.Token,text);
            issues.Remove(key);
            if(key==(account,room?.Id)){if(Draft.Text==text)Draft.Text="";}
            else if(dirtyDrafts.GetValueOrDefault(key)==text)dirtyDrafts.Remove(key);
            CrmStore.Current.ClearSentGroupDraft(key.account,key.Id,text);
            if(device!=null)DeviceChanged();else RefreshRooms();
        }catch(Exception ex){
            // Report even after the user moved to another group, naming the group the text was meant for.
            string? sentId=ex is SendUnconfirmedException unconfirmed?unconfirmed.MessageKey:null;
            bool unsent=ex is SendNotDeliveredException or InvalidOperationException;
            issues[key]=new(target.Name,text,sentId,unsent);
            string where=key==(account,room?.Id)?"":"「"+target.Name+"」";
            Warn(ex switch{
                SendNotDeliveredException or InvalidOperationException=>where+"消息未发出，草稿已保留，可直接重新发送。",
                _=>where+"发送结果未确认，草稿已保留。请先核对群消息，避免重复发送。"});
        }
        finally{pending.Remove(key);UpdateSend();if(room!=null)ShowSendNotice();}
    }
    internal bool RowWarning(string jid)=>issues.ContainsKey((account,jid));
    // Closing the notice acknowledges the issue for the visible group; the row marker goes with it.
    private void SendNoticeClosed(InfoBar sender,InfoBarClosedEventArgs args){
        sendNoticeShown=false;
        if(room==null)return;
        if(issues.Remove((account,room.Id))){Feedback.ActionButton=null;RefreshRooms();}
    }
    private bool sendNoticeShown;
    internal void ShowSendNotice(){
        if(room==null || !issues.TryGetValue((account,room.Id),out var issue)){
            // The notice belongs to the group on screen; switching groups must not leave it behind.
            if(sendNoticeShown){sendNoticeShown=false;Feedback.ActionButton=null;Feedback.IsOpen=false;Feedback.Message="";}
            return;
        }
        sendNoticeShown=true;
        Feedback.Severity=issue.Unsent?InfoBarSeverity.Warning:InfoBarSeverity.Informational;
        Feedback.Message=issue.Unsent?"「"+issue.Name+"」消息未发出，草稿已保留。":"「"+issue.Name+"」发送结果未确认，请先核对群消息。";
        var action=new Button{Content=issue.Unsent?"重新发送":"我已核对"};
        action.Click+=(_,_)=>{if(issue.Unsent)RetryGroupSend(issue);else VerifyGroupSend(issue);};
        Feedback.ActionButton=action;
        Feedback.IsOpen=true;
    }
    private async void RetryGroupSend(SendIssue issue){
        if(room==null || issues.GetValueOrDefault((account,room.Id))!=issue)return;
        if(Draft.Text!=issue.Body)Draft.Text=issue.Body;
        await SendDraft();
        if(room!=null && !issues.ContainsKey((account,room.Id)))Feedback.Message="已重新发送。";
    }
    private async void VerifyGroupSend(SendIssue issue){
        if(room==null || issue.Key==null)return;
        var key=(account,room.Id);
        bool found=false;
        try{found=await Task.Run(()=>CrmStore.Current.GroupMessageSent(key.account,key.Id,issue.Key!));}
        catch(Exception){Warn("暂时无法读取群消息，请稍后再核对。");return;}
        if(room?.Id!=key.Id || account!=key.account)return;
        if(found){
            issues.Remove(key);
            if(Draft.Text==issue.Body){Draft.Text="";try{CrmStore.Current.ClearSentGroupDraft(key.account,key.Id,issue.Body);}catch(Exception){}}
            sendNoticeShown=false;
            Feedback.Severity=InfoBarSeverity.Success;Feedback.Message="已在群消息中核对到刚才的内容，无需重新发送。";
        }
        else Feedback.Message="仍未在群消息中找到刚才的内容，可以重新发送。";
        if(Feedback.ActionButton!=null)Feedback.ActionButton=null;
        RefreshRooms();
    }
}
