using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Windows.Storage;
using Windows.Storage.Pickers;

namespace WSNexus;

public sealed class GroupChoice(string id,string title,string caption,string activity="",int members=0) : System.ComponentModel.INotifyPropertyChanged
{
    public string Id {get;}=id;
    public string Title {get;}=title;
    public string Caption {get;}=caption;
    // Raw UTC stamp of the newest local record for this group; ordinal compare orders it.
    public string Activity {get;}=activity;
    public int Members {get;}=members;
    public string Channel {get;private set;}="";
    public string ChannelCaption=>Channel.Length==0?"设置渠道":"渠道 · "+Channel;
    internal void SetChannel(string value){
        Channel=value;
        PropertyChanged?.Invoke(this,new(nameof(ChannelCaption)));
    }
    public bool CanWatch {get;init;}
    public Visibility WatchVisibility=>CanWatch?Visibility.Visible:Visibility.Collapsed;
    public string WatchName=>"监控 "+Title;
    public bool Watching {get;private set;}
    public Visibility StatusVisibility=>Watching?Visibility.Visible:Visibility.Collapsed;
    public string WatchStatus {get;private set;}="";
    public int Attention {get;private set;}
    public int PendingNotices {get;private set;}
    public int PendingIdentities {get;private set;}
    public int Failures {get;private set;}
    public string AttentionLabel=>Attention>0?Attention+" 待处理":"";
    public string AttentionDetail=>Attention>0?$"待确认 {PendingNotices} · 待核对 {PendingIdentities} · 异常 {Failures}":"";
    public Visibility AttentionVisibility=>Attention>0?Visibility.Visible:Visibility.Collapsed;
    public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
    internal void UpdateAttention(int notices,int identities,int failures){
        int total=notices+identities+failures;
        if(Attention==total && PendingNotices==notices && PendingIdentities==identities && Failures==failures)return;
        Attention=total;PendingNotices=notices;PendingIdentities=identities;Failures=failures;
        PropertyChanged?.Invoke(this,new(nameof(Attention)));
        PropertyChanged?.Invoke(this,new(nameof(PendingNotices)));
        PropertyChanged?.Invoke(this,new(nameof(PendingIdentities)));
        PropertyChanged?.Invoke(this,new(nameof(Failures)));
        PropertyChanged?.Invoke(this,new(nameof(AttentionLabel)));
        PropertyChanged?.Invoke(this,new(nameof(AttentionDetail)));
        PropertyChanged?.Invoke(this,new(nameof(AttentionVisibility)));
    }
    internal void UpdateWatch(bool selected,string status){
        if(Watching!=selected){Watching=selected;PropertyChanged?.Invoke(this,new(nameof(Watching)));PropertyChanged?.Invoke(this,new(nameof(StatusVisibility)));}
        if(WatchStatus!=status){WatchStatus=status;PropertyChanged?.Invoke(this,new(nameof(WatchStatus)));}
    }
}
public sealed record GroupDetail(int CustomerId,string Title,string Detail,string Status,string Key="",string MemberName="",string EventId="",string RelatedAction="",string SectionTitle="",string Queue="",string Identity="")
{
    // Filled in on the UI thread by ApplyFilter: a row built off the UI thread cannot hold brushes or geometry.
    public string Marker {get;init;}="";
    public string MarkerLabel {get;init;}="";
    public string MarkerTone {get;init;}="";
    public string Badge {get;init;}="";
    public string BadgeTone {get;init;}="";
    public Microsoft.UI.Xaml.Media.Geometry? MarkerGeometry {get;init;}
    public Microsoft.UI.Xaml.Media.Brush? MarkerInk {get;init;}
    public Microsoft.UI.Xaml.Media.Brush? MarkerWash {get;init;}
    public Microsoft.UI.Xaml.Media.Brush? BadgeInk {get;init;}
    public Microsoft.UI.Xaml.Media.Brush? BadgeWash {get;init;}
    public Visibility ProfileVisibility=>CustomerId>0?Visibility.Visible:Visibility.Collapsed;
    public Visibility SectionVisibility=>SectionTitle.Length>0?Visibility.Visible:Visibility.Collapsed;
    public Visibility MarkerVisibility=>Marker.Length>0?Visibility.Visible:Visibility.Collapsed;
    public Visibility BadgeVisibility=>Badge.Length>0?Visibility.Visible:Visibility.Collapsed;
    public Visibility RelatedVisibility=>RelatedAction.Length>0 && (CustomerId>0 || Identity.Length>0 || Status=="等待回执")?Visibility.Visible:Visibility.Collapsed;
    public Visibility FilingVisibility=>Queue=="可建档"?Visibility.Visible:Visibility.Collapsed;
    public string RelatedLabel=>RelatedAction+" · "+(MemberName.Length>0?MemberName:Title);
    public string ProfileLabel=>"查看主档 · "+Title;
}

internal sealed record MemberScope(int Id,string Name,string Identity="");
internal sealed record GroupLocation(string Account,string Group,int Tab,string GroupSearch,string Search,int Status,
    int EventFilter,int TimeFilter,int ReadFilter,bool Descending,int Offset,string Tracking,MemberScope? Member,GroupDetail? Selected,GroupLocation? ReadOrigin,GroupNotice? NoticeOrigin);

public sealed partial class GroupWorkspace : UserControl
{
    private GroupChoice[] catalog=[];
    private GroupDetail[] records=[];
    private GroupDetail[] visibleRows=[];
    private CancellationTokenSource? accountQuery,detailQuery;
    private bool active,restoring;
    private MemberScope? memberScope;
    private GroupLocation? readOrigin;
    private GroupNotice? noticeOrigin;
    internal event Action<GroupNotice>? NoticesRequested;
    private System.Globalization.CultureInfo groupCulture=System.Globalization.CultureInfo.GetCultureInfo("zh-CN");
    internal string ReturnLabel=>T("ReturnGroup");
    private string T(string key)=>GroupText.GetString(key,groupCulture)??throw new InvalidOperationException("缺少群组资源 "+key);

    private int offset;
    private string drill="";
    private const int PageSize=50;
    internal int Tab {get; private set;}
    internal event Action? PageChanged;
    internal string CurrentPageTitle=>T(Tab switch{0=>"Roster",1=>"Events",3=>"Speech",_=>"Reads"});
    private string account="";
    internal string Account=>account;
    internal string Group=>(Groups.SelectedItem as GroupChoice)?.Id??"";
    internal Task ContentReady {get; private set;}=Task.CompletedTask;
    internal Func<CancellationToken,Task>? BeforePublish {get;set;}
    internal event Action<GroupLocation>? ProfileRequested;
    internal event Action<string>? AccountDisplayed;
    public GroupWorkspace()
    {
        InitializeComponent();
        StatusPicker.SelectedIndex=0;
        Loaded+=(_,_)=>{WsDeviceSession.MonitorLoginMoved+=FollowMonitorLogin;WsDeviceSession.MonitorChanged+=UpdateLoginButton;UpdateLoginButton();};
        Unloaded+=(_,_)=>{WsDeviceSession.MonitorLoginMoved-=FollowMonitorLogin;WsDeviceSession.MonitorChanged-=UpdateLoginButton;};
        Loaded+=(_,_)=>{if(WebGroupSession.Current is {} session){session.Changed+=WebStatusChanged;WebStatusChanged();}};
        Unloaded+=(_,_)=>{if(WebGroupSession.Current is {} session)session.Changed-=WebStatusChanged;};
        Loaded+=(_,_)=>CrmStore.Current.GroupSpeechReceived+=RefreshSpeech;
        Unloaded+=(_,_)=>{CrmStore.Current.GroupSpeechReceived-=RefreshSpeech;speechRefresh.Stop();};
        speechRefresh.Tick+=(_,_)=>{
            if(!IsLoaded || !active || Tab!=3 || offset!=0){speechRefresh.Stop();return;}
            if(!ContentReady.IsCompleted)return;
            speechRefresh.Stop();ContentReady=detailLoading=LoadDetails();
        };
        Loaded+=(_,_)=>CrmStore.Current.GroupDirectoryChanged+=CatalogChanged;
        Unloaded+=(_,_)=>CrmStore.Current.GroupDirectoryChanged-=CatalogChanged;
    }
    private readonly DispatcherTimer speechRefresh=new(){Interval=TimeSpan.FromMilliseconds(200)};
    private void RefreshSpeech(string account,string group,long seq)=>DispatcherQueue.TryEnqueue(()=>{
        if(IsLoaded && active && Tab==3 && Account==account && Group==group && offset==0 && !speechRefresh.IsEnabled)speechRefresh.Start();
    });
    internal async Task OpenSpeech(string account,string group,long seq)
    {
        await OpenGroup(account,group,3);
        if(!active || Account!=account || Group!=group || Tab!=3)return;
        offset=CrmStore.Current.SpeechOffset(account,group,seq,PageSize);
        await (ContentReady=detailLoading=LoadDetails());
        if(!active || Account!=account || Group!=group || Tab!=3)return;
        var row=Rows.Items.OfType<GroupDetail>().FirstOrDefault(r=>r.Key==seq.ToString());
        if(row!=null){Rows.SelectedItem=row;Rows.ScrollIntoView(row);}
    }
    private void WebStatusChanged()=>DispatcherQueue.TryEnqueue(()=>{if(IsLoaded)UpdateDirectorySource();});
    private int catalogRefreshVersion;
    internal void RefreshWhenReady()=>CatalogChanged(Account);
    private void CatalogChanged(string account)=>DispatcherQueue.TryEnqueue(async ()=>{
        if(!IsLoaded || !active || Account!=account)return;
        int version=++catalogRefreshVersion;
        // Navigation owns the target until its group, tab and selected row have been restored.
        while(!ContentReady.IsCompleted){
            await ContentReady;
            if(version!=catalogRefreshVersion || !IsLoaded || !active || Account!=account)return;
        }
        RefreshPulse();
        Refresh();
    });
    internal void Enter(string slot)
    {
        Leave();
        SimulateButton.Visibility=CrmQaWorkspace.Root!=null && CrmStore.DemoMode?Visibility.Visible:Visibility.Collapsed;
        SetGroupLanguage(CrmStore.Current.Preference("group.language","zh-CN"));
        var accounts=CrmStore.Current.MonitorAccounts();
        string preferred=CrmStore.Current.Preference("ws.monitor.active",slot);
        SetAccount(accounts.Contains(preferred)?preferred:accounts.Contains(slot)?slot:accounts.FirstOrDefault()??"");
        active=true;
        RefreshPulse();
        var view=SavedView(Account);
        ApplyView(view);
        ResumeMonitor();
        UpdateLoginButton();
        if(Account.Length>0)AccountDisplayed?.Invoke(Account);
        // Only a saved group restores its tab; an empty view must not reset a tab the caller selects next.
        if(view.Group.Length>0)ContentReady=LoadGroups(view.Group,true,view.Location(Account));
        else Refresh();
    }
    private static readonly System.Resources.ResourceManager GroupText=new("WSNexus.Resources.Group",typeof(GroupWorkspace).Assembly);
    private void SetGroupLanguage(string language)
    {
        groupCulture=System.Globalization.CultureInfo.GetCultureInfo(language=="en"?"en":"zh-CN");
        ClearMember.Content=T("ClearMember");BackToNotices.Content=T("BackToNotices");
        ConfirmNotice.Content=T("ConfirmNotice");VerifyIdentity.Content=T("VerifyIdentity");
        Roster.Content=T("Roster");Events.Content=T("Events");Reads.Content=T("Reads");Speech.Content=T("Speech");Search.PlaceholderText=T("Search");
        PageChanged?.Invoke();
        GroupSearch.PlaceholderText=T("GroupSearch");NextPage.Content=T("Next");PreviousPage.Content=T("Previous");
        GroupSettingsAction.Content=T("GroupSettings");MemberAction.Content=T("RegisterEvent");
        TrackAction.Content=T("RegisterTracking");ReceiptAction.Content=T("RegisterReceipt");
        UpdateReadBack();TargetsButton.Content=T("Targets");RetryEvent.Content=T("Retry");UpdateDirectorySource();
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(Search,T("Search"));
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(GroupSearch,T("GroupSearch"));
    }
    private void ChangeLanguage(object sender,RoutedEventArgs e)
    {
        string language=CrmStore.Current.Preference("group.language","zh-CN")=="en"?"zh-CN":"en";
        CrmStore.Current.SavePreference("group.language",language);SetGroupLanguage(language);ApplyFilter();
    }
    private async Task OpenNoticeCore(GroupNotice notice)
    {
        await OpenGroup(notice.Account,notice.Group,1);
        if(!active || Account!=notice.Account || Group!=notice.Group || Tab!=1)return;
        noticeOrigin=notice;
        BackToNotices.Visibility=Visibility.Visible;
        var row=Rows.Items.Cast<GroupDetail>().FirstOrDefault(r=>r.EventId==notice.EventId && r.CustomerId==notice.CustomerId);
        if(row==null){Rows.SelectedItem=null;Notice.Text="此通知对应的成员事件已不在当前名单中。";return;}
        Rows.SelectedItem=row;Rows.ScrollIntoView(row);Rows.Focus(FocusState.Programmatic);
    }
    internal Task OpenNotice(GroupNotice notice)=>ContentReady=OpenNoticeCore(notice);
    private void OpenNotices(object sender,RoutedEventArgs e)
    {
        if(noticeOrigin is {} origin && origin.Account==Account && origin.Group==Group)NoticesRequested?.Invoke(origin);
    }

    internal Task HandlingReady {get;private set;}=Task.CompletedTask;
    private async void HandleGroupItem(object sender,RoutedEventArgs e)
    {
        if(!HandlingReady.IsCompleted || sender is not Button action || Tab!=1 || !active || Rows.SelectedItem is not GroupDetail row)return;
        action.IsEnabled=false;
        try{await (HandlingReady=ProcessGroupItem(action,row));}
        finally{action.IsEnabled=true;}
    }
    private async Task ProcessGroupItem(Button action,GroupDetail row)
    {
        var account=Account;var group=Group;
        bool Current()=>active && Tab==1 && Account==account && Group==group;
        try
        {
            string result;
            if(action==RetryEvent && long.TryParse(row.Key,out var seq))
                result="重试结果 · "+await Task.Run(()=>CrmStore.Current.ProcessGroupEvent(seq));
            else if(action==ConfirmNotice && row.Queue=="待确认提醒"){
                await Task.Run(()=>CrmStore.Current.HandleNotice(account,group,row.EventId));
                result="已确认本条提醒";
            }
            else if(action==VerifyIdentity && row.Identity.Length>0){
                if(!await GroupRegistration.VerifyIdentity(this,account,row.Identity,()=>{
                    if(!Current())throw new InvalidOperationException("群组已切换，请重新核对。");
                }))return;
                result="来源身份已核对";
            }else return;
            if(Current()){
                await (ContentReady=LoadDetails(row,true));
                if(Current())Notice.Text=result+" · "+Notice.Text;
            }
        }
        catch(Exception error){if(Current())Notice.Text=error.GetBaseException().Message;}
    }
    internal Task OpenGroup(string account,string group,int tab)
    {
        SelectAccount(account);
        GroupSearch.Text="";Search.Text="";StatusPicker.SelectedIndex=0;
        SelectTab(tab);
        if(Account!=account){Notice.Text="此专用账号当前不可用。";return ContentReady;}
        return ContentReady=LoadGroups(group,exact:true);
    }
    internal void SelectAccount(string name)
    {
        SetAccount(name.Length>0 && CrmStore.Current.MonitorAccounts().Contains(name)?name:"");
    }
    internal void Leave()
    {
        if(active)RememberView(Account);
        active=false;catalogRefreshVersion++;
        accountQuery?.Cancel();detailQuery?.Cancel();
        ClearDetails();
        catalog=[];Groups.ItemsSource=null;
    }
    internal void Refresh()
    {
        RefreshPulse();
        if(active)ContentReady=LoadGroups(Group,location:Group.Length==0?null:Location(Rows.SelectedItem as GroupDetail));
    }
    private void RefreshPulse()
    {
        try
        {
            var pulse=CrmStore.Current.GroupPulse(Account,DateTime.Today);
            PulseJoins.Text=pulse.JoinsToday.ToString(CultureInfo.InvariantCulture);
            PulseLeaves.Text=pulse.LeavesToday.ToString(CultureInfo.InvariantCulture);
            PulseNotices.Text=pulse.PendingNotices.ToString(CultureInfo.InvariantCulture);
            PulseLive.Text=pulse.LiveRelations.ToString(CultureInfo.InvariantCulture);
        }
        catch(Exception){PulseJoins.Text=PulseLeaves.Text=PulseNotices.Text=PulseLive.Text="—";}
    }
    private void FollowMonitorLogin(string previous,string current){
        if(!active || Account!=previous)return;
        SetAccount(current);
    }
    private bool HasMonitor=>Account.Length>0 && !CrmStore.DemoMode;
    private void ResumeMonitor(){
        if(!HasMonitor)return;
        var session=WsDeviceSession.ForMonitor(Account);
        if(!session.Busy && CrmStore.Current.Preference("ws.paused/"+Account,"0")!="1" && session.HasSavedSession() && session.TryDirectoryScope(out var scope) && scope.Mode!="off")session.Start(Account);
    }
    // 群组监控只用一个专用 WS 登录：界面显示当前号，切号只来自登录或从提醒进入。
    private void ShowAccount()=>AccountLabel.Text=account.Length==0?"未登录专用 WS":account;
    private void SetAccount(string name)
    {
        if(account==name){ShowAccount();return;}
        if(active && account.Length>0)RememberView(account);
        account=name;ShowAccount();
        if(!active)return;
        var view=SavedView(Account);
        ApplyView(view);
        if(HasMonitor)CrmStore.Current.SavePreference("ws.monitor.active",Account);
        ResumeMonitor();UpdateLoginButton();
        AccountDisplayed?.Invoke(Account);
        RefreshPulse();
        ContentReady=LoadGroups(view.Group,view.Group.Length>0,view.Location(Account));
    }
    private sealed record GroupView(string Group,string GroupSearch,string Search,int Status,int EventFilter,int TimeFilter,int ReadFilter,
        bool Descending,int Tab,int Offset,string Drill)
    {
        internal GroupLocation Location(string account)=>new(account,Group,Tab,GroupSearch,Search,Status,EventFilter,TimeFilter,ReadFilter,
            Descending,Offset,Drill,null,null,null,null);
    }
    private static string ViewPreference(string account)=>"ws.group.view/"+account;
    private static GroupView EmptyView=>new("","","",0,0,0,0,false,0,0,"");
    private GroupView SavedView(string account)
    {
        if(account.Length==0)return EmptyView;
        try{
            return System.Text.Json.JsonSerializer.Deserialize<GroupView>(CrmStore.Current.Preference(ViewPreference(account),""))??EmptyView;
        }catch(System.Text.Json.JsonException){return EmptyView;}
    }
    private void RememberView(string account)
    {
        if(account.Length==0)return;
        try{
            CrmStore.Current.SavePreference(ViewPreference(account),System.Text.Json.JsonSerializer.Serialize(
                new GroupView(Group,GroupSearch.Text,Search.Text,StatusPicker.SelectedIndex,EventFilter.SelectedIndex,
                    TimeFilter.SelectedIndex,ReadFilter.SelectedIndex,SortRoster.IsChecked==true,Tab,offset,drill)));
        }catch(Microsoft.Data.Sqlite.SqliteException){}
    }
    private void ApplyView(GroupView view)
    {
        restoring=true;
        try{
            GroupSearch.Text=view.GroupSearch;Search.Text=view.Search;
            StatusPicker.SelectedIndex=view.Status>=0 && view.Status<StatusPicker.Items.Count?view.Status:0;
            SelectTab(view.Tab);
            EventFilter.SelectedIndex=Math.Max(0,Math.Min(view.EventFilter,EventFilter.Items.Count-1));
            TimeFilter.SelectedIndex=Math.Max(0,Math.Min(view.TimeFilter,TimeFilter.Items.Count-1));
            ReadFilter.SelectedIndex=Math.Max(0,Math.Min(view.ReadFilter,ReadFilter.Items.Count-1));
            SortRoster.IsChecked=view.Descending;
            offset=view.Offset;drill=view.Drill;
            AttentionOnly.IsChecked=Account.Length>0 && CrmStore.Current.Preference("ws.group.attention/"+Account,"")=="1";
            VipFilter.SelectedIndex=Account.Length>0
                && int.TryParse(CrmStore.Current.Preference("ws.group.vip/"+Account,""),NumberStyles.Integer,CultureInfo.InvariantCulture,out var vip)
                && vip>=0 && vip<VipFilter.Items.Count?vip:0;
            GroupSort.SelectedIndex=Account.Length>0
                && int.TryParse(CrmStore.Current.Preference("ws.group.sort/"+Account,""),NumberStyles.Integer,CultureInfo.InvariantCulture,out var sort)
                && sort>=0 && sort<GroupSort.Items.Count?sort:0;
        }finally{restoring=false;}
    }
    private async Task LoadGroups(string previous,bool exact=false,GroupLocation? location=null,bool focus=false)
    {
        accountQuery?.Cancel();detailQuery?.Cancel();
        using var query=new CancellationTokenSource();accountQuery=query;
        var account=Account;
        catalog=[];Groups.ItemsSource=null;ClearDetails();
        try
        {
            if(account.Length==0)return;
            var device=WsDeviceSession.ForMonitor(account);
            bool live=HasMonitor;
            var scope=live && device.TryDirectoryScope(out var currentScope)?currentScope:null;
            bool full=scope?.Mode=="all" && (device.HasSavedSession() || CrmStore.Current.Preference("ws.monitor.full/"+account,"")=="1");
            var data=await Task.Run(()=>CrmStore.Current.Groups(account,query.Token,full),query.Token);
            if(query.IsCancellationRequested||!active||Account!=account)return;
            if(scope?.Mode=="single" && device.HasSavedSession())
                data=data.Where(r=>scope.Jid.Length>0?r[0]==scope.Jid:r[3]==scope.Title).ToArray();
            var selected=live?CrmStore.Current.GroupWatches(account).Select(r=>r[0]).ToHashSet():[];
            var channels=live?CrmStore.Current.GroupChannels(account).ToDictionary(r=>r[0],r=>r[1]):new System.Collections.Generic.Dictionary<string,string>();
            catalog=data.Select(r=>{
                int members=int.TryParse(r[1],NumberStyles.Integer,CultureInfo.InvariantCulture,out var count)?count:0;
                string caption=r[2]=="0"?"暂无本地成员记录":members+" 人在群";
                caption+=r[4].Length==0?"  ·  暂无同步记录":"  ·  最近活动 "+Stamp(r[4]);
                var row=new GroupChoice(r[0],r[3],caption,r[4],members){
                    CanWatch=scope!=null && device.AllowsWatch(scope,r[0]) && CrmStore.RealGroupId(r[0])};
                row.UpdateAttention(int.Parse(r[5]),int.Parse(r[6]),int.Parse(r[7]));
                if(channels.TryGetValue(row.Id,out var channel))row.SetChannel(channel);
                bool watch=row.CanWatch && selected.Contains(row.Id);
                row.UpdateWatch(watch,watch?device.GroupWatchStatus(row.Id):"");
                return row;
            }).ToArray();
            UpdateWatchSummary();
            if(location==null)ShowGroups(previous,exact);
            else RestoreGroupRows(location,focus);
            if(Group.Length==0){
                Notice.Text=exact?"此账号下找不到所选群组。":"此账号下没有符合条件的群组。";
                if(!exact)UpdateDirectorySource();
            }
            else await detailLoading;
        }
        catch(Exception) when(query.IsCancellationRequested){}
        catch(Exception error){Notice.Text="群组读取失败 · "+error.Message;}
        finally{if(ReferenceEquals(accountQuery,query))accountQuery=null;}
    }
    internal Task Restore(GroupLocation location)
    {
        SelectAccount(location.Account);
        return ContentReady=LoadGroups(location.Group,true,location,true);
    }

    private void RestoreGroupRows(GroupLocation location,bool focus)
    {
        restoring=true;
        try
        {
            GroupSearch.Text=location.GroupSearch;
            ShowGroups(location.Group,true);
            SelectTab(location.Tab);
            Search.Text=location.Search;
            StatusPicker.SelectedIndex=location.Status;
            EventFilter.SelectedIndex=location.EventFilter;
            TimeFilter.SelectedIndex=Math.Max(0,Math.Min(location.TimeFilter,TimeFilter.Items.Count-1));
            ReadFilter.SelectedIndex=location.ReadFilter;
            SortRoster.IsChecked=location.Descending;
            memberScope=Group.Length>0?location.Member:null;
            readOrigin=Group.Length>0?location.ReadOrigin:null;
            noticeOrigin=Group.Length>0?location.NoticeOrigin:null;
            offset=location.Offset;
            drill=location.Tracking;
        }
        finally{restoring=false;}
        ContentReady=detailLoading=LoadDetails(location.Selected,focus);
    }
    private void ShowGroups(string previous,bool exact=false)
    {
        var value=lastGroupFilter=GroupSearch.Text.Trim();
        bool attention=AttentionOnly.IsChecked==true;
        var available=SortGroups(catalog.Where(g=>(g.Title.Contains(value,StringComparison.OrdinalIgnoreCase)||g.Id.Contains(value,StringComparison.OrdinalIgnoreCase))
            && (!attention || g.Attention>0)).ToArray());
        Groups.ItemsSource=available;
        Groups.SelectedItem=available.FirstOrDefault(g=>g.Id==previous)??(exact?null:available.FirstOrDefault());
    }
    // Groups without local activity stay at the bottom instead of sorting as if they were oldest.
    private GroupChoice[] SortGroups(GroupChoice[] items)=>GroupSort.SelectedIndex switch{
        1=>items.OrderBy(g=>g.Title,StringComparer.CurrentCulture).ToArray(),
        2=>items.OrderByDescending(g=>g.Members).ThenBy(g=>g.Title,StringComparer.CurrentCulture).ToArray(),
        3=>items.OrderByDescending(g=>g.Attention).ThenByDescending(g=>g.Activity,StringComparer.Ordinal).ThenBy(g=>g.Title,StringComparer.CurrentCulture).ToArray(),
        _=>items.OrderByDescending(g=>g.Activity,StringComparer.Ordinal).ThenBy(g=>g.Title,StringComparer.CurrentCulture).ToArray()};
    private void SortGroupList(object sender,SelectionChangedEventArgs e)
    {
        if(restoring)return;
        if(Account.Length>0)CrmStore.Current.SavePreference("ws.group.sort/"+Account,GroupSort.SelectedIndex.ToString(CultureInfo.InvariantCulture));
        if(active)ShowGroups(Group);
    }
    private void FilterGroups(object sender,TextChangedEventArgs e){if(active && !restoring && GroupSearch.Text.Trim()!=lastGroupFilter)ShowGroups(Group);}
    private void FilterAttention(object sender,RoutedEventArgs e)
    {
        if(restoring)return;
        if(Account.Length>0)CrmStore.Current.SavePreference("ws.group.attention/"+Account,AttentionOnly.IsChecked==true?"1":"0");
        if(active)ShowGroups(Group);
    }
    internal void SetAttentionOnly(bool value)
    {
        AttentionOnly.IsChecked=value;
        if(Account.Length>0)CrmStore.Current.SavePreference("ws.group.attention/"+Account,value?"1":"0");
        ShowGroups(Group);
    }
    private string lastGroupFilter="";
    private Task detailLoading=Task.CompletedTask;
    private void ChangeGroup(object sender,SelectionChangedEventArgs e)
    {
        if(!active || restoring)return;
        noticeOrigin=null;readOrigin=null;memberScope=null;offset=0;drill="";Search.Text="";StatusPicker.SelectedIndex=0;
        ContentReady=detailLoading=LoadDetails();
    }
    private void PickTab(object sender,RoutedEventArgs e)=>SelectTab(int.Parse((string)((FrameworkElement)sender).Tag));
    internal void SelectTab(int tab)
    {
        readOrigin=null;memberScope=null;offset=0;drill="";Tab=tab;Roster.IsChecked=tab==0;Events.IsChecked=tab==1;Reads.IsChecked=tab==2;Speech.IsChecked=tab==3;
        StatusPicker.Visibility=Profile.Visibility=tab==0?Visibility.Visible:Visibility.Collapsed;
        ReadFilter.Visibility=Visibility.Collapsed;EventFilter.Visibility=tab==1?Visibility.Visible:Visibility.Collapsed;
        TimeFilter.Visibility=EventFilter.Visibility;
        VipFilter.Visibility=tab==0?Visibility.Visible:Visibility.Collapsed;
        ReadBack.Visibility=Visibility.Collapsed;EventFilter.SelectedIndex=0;TimeFilter.SelectedIndex=0;ReadFilter.SelectedIndex=0;
        Pager.Visibility=tab==0?Visibility.Visible:Visibility.Collapsed;
        PageChanged?.Invoke();
        if(active && !restoring)ContentReady=detailLoading=LoadDetails();
    }
    private void ClearDetails()
    {
        ReadBack.Visibility=ReceiptHeading.Visibility=ReceiptCounts.Visibility=Visibility.Collapsed;
        BackToNotices.Visibility=VerifyIdentity.Visibility=ConfirmNotice.Visibility=RetryEvent.Visibility=Visibility.Collapsed;
        ClearMember.Visibility=Visibility.Collapsed;
        records=[];visibleRows=[];Rows.ItemsSource=null;Profile.IsEnabled=false;TargetsButton.Visibility=Visibility.Collapsed;PreviousPage.IsEnabled=false;NextPage.IsEnabled=false;
        ExportAction.IsEnabled=false;
        Context.Text=Account;GroupTitle.Text="未选择群组";Notice.Text="";
        RowsEmpty.Visibility=Visibility.Collapsed;
        UpdateRegistrationCommands();
        UpdateDetailPane(null);
    }
    private async Task LoadDetails(GroupDetail? select=null,bool focus=false)
    {
        detailQuery?.Cancel();
        using var query=new CancellationTokenSource();detailQuery=query;
        var account=Account;var group=Group;var tab=Tab;
        ClearDetails();
        try
        {
            if(!active||account.Length==0||Groups.SelectedItem is not GroupChoice choice){UpdateEmptyState(0);return;}
            Context.Text=account+"  /  "+group+(choice.Attention>0?"  ·  "+choice.Attention+" 项待处理":"");GroupTitle.Text=choice.Title;Notice.Text="正在读取…";
            var message=drill;string condition=Tab==1?EventFilter.SelectedItem as string??"":ReadFilter.SelectedItem as string??"";
            if(condition=="全部")condition="";var key=Search.Text.Trim();int status=StatusPicker.SelectedIndex,start=offset;bool descending=SortRoster.IsChecked==true;
            int timeFilter=Tab==1?TimeFilter.SelectedIndex:0;
            int vip=Tab==0?VipFilter.SelectedIndex:0;
            var memberId=memberScope?.Id??0;
            var identity=memberScope?.Identity??"";
            bool targets=tab==2 && message.Length>0;
            var (data,summary)=await Task.Run(()=>{
                var rows=ReadDetails(account,group,tab,query.Token,key,status,start,descending,message,condition,memberId,identity,timeFilter,vip);
                var tracking=targets?CrmStore.Current.TrackingSummary(account,group,query.Token,message).SingleOrDefault():null;
                return (rows,tracking);
            },query.Token);
            if(BeforePublish!=null)await BeforePublish(query.Token);
            if(query.IsCancellationRequested||!active||Account!=account||Group!=group||Tab!=tab)return;
            bool paged=tab is 0 or 3 ||tab==2&&message.Length>0;
            Pager.Visibility=paged?Visibility.Visible:Visibility.Collapsed;SortRoster.Visibility=tab==0?Visibility.Visible:Visibility.Collapsed;
            ReadFilter.Visibility=targets?Visibility.Visible:Visibility.Collapsed;
            BackToNotices.Visibility=noticeOrigin!=null?Visibility.Visible:Visibility.Collapsed;
            UpdateReadBack();
            if(targets)
            {
                ReceiptHeading.Text=summary==null || summary[1]==message?message:summary[1]+" · "+message;
                ReceiptHeading.Visibility=Visibility.Visible;
                ReceiptCounts.Text=summary==null?T("UnavailableTracking"):summary[2]=="等待回执"
                    ?string.Format(T("ReceiptCounts"),summary[9],summary[10],summary[11],summary[12],summary[8])
                    :summary[2];
                ReceiptCounts.Visibility=Visibility.Visible;
            }
            PreviousPage.IsEnabled=paged && offset>0;NextPage.IsEnabled=paged && data.Length>PageSize;
            records=paged?data.Take(PageSize).ToArray():data;
            ApplyFilter();
            UpdateRegistrationCommands();
            if(select!=null)
            {
                var selected=Rows.Items.Cast<GroupDetail>().FirstOrDefault(r=>
                    r.CustomerId==select.CustomerId && (r.CustomerId>0 || r.Identity==select.Identity) && (Tab==0 || r.EventId==select.EventId && (r.Key==select.Key || r.Queue=="处理异常" && select.Queue==r.Queue)));
                if(selected!=null)
                {
                    Rows.SelectedItem=selected;
                    if(focus){Rows.ScrollIntoView(selected);Rows.Focus(FocusState.Programmatic);}
                }
            }
        }
        catch(Exception) when(query.IsCancellationRequested){}
        catch(Exception error){Notice.Text="群内记录读取失败 · "+error.Message;}
        finally{if(ReferenceEquals(detailQuery,query))detailQuery=null;}
    }
    private static string MemberTitle(string name,string phone)=>string.IsNullOrWhiteSpace(name)?phone:name;
    private static GroupDetail[] ReadDetails(string account,string group,int tab,CancellationToken token,string key,int status,int start,bool descending,string message,string condition,int memberId,string identity,int timeFilter,int vip=0)
    {
        var store=CrmStore.Current;
        if(tab==3)return store.ReadGroupSpeech(account,group,key,start,PageSize+1,token).Select(r=>
            new GroupDetail(int.Parse(r[1]),MemberTitle(r[2],r[3])+" · "+Stamp(r[4]),r[5],"",Key:r[0],MemberName:MemberTitle(r[2],r[3]),EventId:r[0])).ToArray();
        if(tab==0)return store.ReadRoster(account,group,key,status,start,PageSize+1,descending,token,memberId,identity,vip)
            .Select(r=>{
                bool live=r[3]!="已退群";
                string disposition=r[6];
                string badge=r[7]=="1"?"VIP" : disposition switch{"可建档"=>"可建档","待核对号码"=>"待核对","白名单 · 跳过建档"=>"白名单",_=>""};
                string badgeTone=badge switch{"VIP"=>"Gold","可建档"=>"Blue","待核对"=>"Orange",_=>""};
                return new GroupDetail(int.Parse(r[0]),MemberTitle(r[1],r[2])+"  ·  "+r[3],r[2]+"  ·  "+r[6]+"  ·  "+Stamp(r[4]),r[3],MemberName:MemberTitle(r[1],r[2]),Queue:r[6],Identity:r[5]){
                    Marker=live?"GroupJoin":"GroupLeave",MarkerLabel=live?"在群":"已退群",MarkerTone=live?"Green":"Red",
                    Badge=badge,BadgeTone=badgeTone};
            }).ToArray();
        if(tab==1)return store.Query(token,"""
            SELECT e.customer_id,c.name,c.phone,e.kind,e.at,e.event_id,coalesce(f.profile,'历史关联')||' · '||coalesce(f.relation,'历史关系')||COALESCE(' · 跨群重复进群 · 已在群：'||x.other_groups,'')||' · '||CASE n.handled WHEN 1 THEN '通知已确认' WHEN 0 THEN '通知待确认' ELSE '无通知' END,'' AS retry_id,CASE n.handled WHEN 1 THEN '已确认提醒' WHEN 0 THEN '待确认提醒' ELSE '' END AS queue,'' AS identity_key,CASE WHEN e.kind='进群' AND EXISTS(SELECT 1 FROM member_event p WHERE p.account=e.account AND p.group_id=e.group_id AND p.customer_id=e.customer_id AND p.kind='退群' AND (p.at<e.at OR (p.at=e.at AND p.event_id<e.event_id))) THEN 1 ELSE 0 END AS reentry FROM member_event e JOIN reporting_customer c ON c.id=e.customer_id LEFT JOIN member_effect f USING(account,group_id,event_id) LEFT JOIN member_notice n USING(account,group_id,event_id) LEFT JOIN cross_join_notice x USING(account,group_id,event_id)
              WHERE e.account=$p0 AND e.group_id=$p1 AND ($p2=0 OR e.customer_id=$p2)
            UNION ALL SELECT 0,'白名单',x.phone,x.kind,x.at,x.event_id,'已保留事件 · 跳过建档','','',COALESCE((SELECT i.identity FROM identity_event i WHERE i.account=x.account AND i.group_id=x.group_id AND i.source_id=x.event_id),''),0 FROM excluded_join_event x
                WHERE x.account=$p0 AND x.group_id=$p1 AND $p2=0 AND NOT EXISTS(SELECT 1 FROM excluded z WHERE z.phone=x.phone)
                AND NOT EXISTS(SELECT 1 FROM archived a JOIN customer c ON c.id=a.customer_id WHERE c.phone=x.phone)
            UNION ALL SELECT 0,'待核对',p.phone,'退群',p.at,p.event_id,'待匹配进群记录','','待匹配退群','',0 FROM pending_departure p WHERE p.account=$p0 AND p.group_id=$p1 AND $p2=0
            UNION ALL SELECT 0,i.identity,COALESCE(m.phone,''),i.kind,i.at,i.source_id,
                CASE WHEN m.phone IS NULL THEN '尚无可靠号码' ELSE '当前绑定 '||m.phone||' · 来源报告 '||
                    (SELECT group_concat(reported) FROM identity_conflict x WHERE x.account=i.account AND x.identity=i.identity) END,
                '','待核对身份',i.identity,0 FROM identity_event i LEFT JOIN identity_map m USING(account,identity)
                WHERE i.account=$p0 AND i.group_id=$p1 AND $p2=0 AND (m.phone IS NULL OR EXISTS(
                    SELECT 1 FROM identity_conflict x WHERE x.account=i.account AND x.identity=i.identity))
                AND NOT EXISTS(SELECT 1 FROM member_event e WHERE e.account=i.account AND e.group_id=i.group_id AND e.event_id=i.source_id)
            UNION ALL SELECT 0,'待处理',member_key,type,occurred,source_id,result||' · 已尝试 '||attempts||'/3'||CASE WHEN attempts>=3 THEN ' · 已达重试上限' ELSE '' END,CASE WHEN attempts<3 THEN CAST(seq AS TEXT) ELSE '' END,'处理异常','',0 FROM group_inbox WHERE account=$p0 AND group_id=$p1 AND state='异常' AND $p2=0
            ORDER BY 5 DESC,6
            """,account,group,memberId).Where(r=>(identity.Length==0||r[9]==identity) && (condition.Length==0||r[3]==condition||r[8]==condition) && WithinTime(r[4],timeFilter)).Select(r=>{
                string kind=r[3],queue=r[8];bool reentry=r[10]=="1";bool white=r[1]=="白名单";
                // The icon states what happened (进群/退群/重新进群); a pending notice or an unreadable
                // identity is a separate badge, so a routine join never looks like a warning.
                var (marker,label,tone)=queue switch{
                    "处理异常"=>( "GroupAlert","处理异常","Red"),
                    "待核对身份"=>( "GroupAlert","待核对身份","Orange"),
                    "待匹配退群"=>( "GroupLeave","待匹配退群","Orange"),
                    _=>kind switch{
                        "进群" when reentry=>( "GroupJoin","重新进群","Blue"),
                        "进群"=>( "GroupJoin","进群","Green"),
                        "退群"=>( "GroupLeave","退群","Red"),
                        _=>("","","")}};
                string badge=white?"白名单":queue switch{
                    "待确认提醒"=>"待确认","处理异常"=>"异常","待核对身份"=>"待核对","待匹配退群"=>"待匹配",_=>""};
                string badgeTone=white?"Indigo":queue switch{
                    "待确认提醒"=>"Gold","处理异常"=>"Red","待核对身份"=>"Orange","待匹配退群"=>"Orange",_=>""};
                string title=(reentry?"重新进群":kind)+"  ·  "+MemberTitle(r[1],r[2]);
                return new GroupDetail(int.Parse(r[0]),title,Stamp(r[4])+"  ·  "+r[2]+"  ·  "+r[6]+"  ·  "+r[5],kind,r[7],MemberTitle(r[1],r[2]),r[5],Queue:r[8],Identity:r[9]){
                    Marker=marker,MarkerLabel=label,MarkerTone=tone,Badge=badge,BadgeTone=badgeTone};
            }).ToArray();
        if(message.Length>0)return store.TrackingMembers(account,group,message,key,condition,start,token)
            .Select(r=>new GroupDetail(int.Parse(r[0]),MemberTitle(r[1],r[2])+" · "+r[3],
                r[2]+" · "+(r[4].Length==0?"无逐人回执":(r[5]=="已送达"?"仅已送达 · ":"")+Stamp(r[4])),r[3],MemberName:MemberTitle(r[1],r[2]))).ToArray();
        var summaries=store.TrackingSummary(account,group,token).Select(r=>{
            string counts=r[2] switch {
                "等待回执"=>$"原始目标 {r[7]} · 有效 {r[8]} · 已读 {r[9]} · 确认未读 {r[10]} · 未知 {r[11]} · 不适用 {r[12]}"+
                    (r[8]=="0"?" · 无有效分母":$" · 名单内确认阅读率 {(100.0*int.Parse(r[9])/int.Parse(r[8])):0.#}%"),
                "仅总数"=>"来源已读总数 "+r[14],_=>r[2]};
            return new GroupDetail(0,r[1]+" · "+r[0]+" · "+r[2],counts+Environment.NewLine+
                r[4]+" · "+(r[5]=="1"?"完整名册":"名单不完整")+" · 口径 v"+r[6]+" · 登记 "+Stamp(r[3])+" · 更新 "+Stamp(r[13]),r[2],r[0]);});
        return summaries.Concat(store.ReceiptErrors(account,group,token).Select(r=>new GroupDetail(0,r[0]+" · 异常回执",
            r[1]+" · "+r[2]+" · "+Stamp(r[3]),"异常回执"))).ToArray();
    }
    private void OpenTargets(object sender,RoutedEventArgs e)
    {
        if(Rows.SelectedItem is GroupDetail row)OpenTargets(row);
    }
    private void OpenTargets(GroupDetail row)
    {
        if(Tab!=2 || drill.Length>0 || row.Status!="等待回执" || !Rows.Items.Contains(row))return;
        readOrigin=Location(row);
        restoring=true;
        try{offset=0;drill=row.Key;Search.Text="";ReadFilter.SelectedIndex=0;}
        finally{restoring=false;}
        ContentReady=detailLoading=LoadDetails();
    }
    private void BackToTracking(object sender,RoutedEventArgs e)
    {
        if(readOrigin is {} origin && origin.Account==Account && origin.Group==Group)
            RestoreGroupRows(origin,true);
    }
    private void UpdateReadBack()
    {
        ReadBack.Visibility=readOrigin!=null && Group.Length>0?Visibility.Visible:Visibility.Collapsed;
        ReadBack.Content=T(readOrigin?.Tracking.Length>0?"BackToReceipts":"Back");
    }
    private void FilterRows(TextBox sender,TextBoxTextChangingEventArgs e){if(active && !restoring){if(Tab is 0 or 1 or 3 ||drill.Length>0){offset=0;ContentReady=detailLoading=LoadDetails();}else ApplyFilter();}}
    private void FilterStatus(object sender,SelectionChangedEventArgs e){
        if(!active || restoring)return;
        if(ReferenceEquals(sender,VipFilter) && Account.Length>0)CrmStore.Current.SavePreference("ws.group.vip/"+Account,VipFilter.SelectedIndex.ToString(CultureInfo.InvariantCulture));
        if(Tab is 0 or 1 or 3 ||drill.Length>0){offset=0;ContentReady=detailLoading=LoadDetails();}else ApplyFilter();}
    private void Previous(object sender,RoutedEventArgs e){offset=Math.Max(0,offset-PageSize);ContentReady=detailLoading=LoadDetails();}
    private void Next(object sender,RoutedEventArgs e){offset+=PageSize;ContentReady=detailLoading=LoadDetails();}
    private void ChangeSort(object sender,RoutedEventArgs e){offset=0;ContentReady=detailLoading=LoadDetails();}
    internal GroupDetail[] VisibleRows=>visibleRows;
    // Export the rows the operator is actually looking at, with the filters still applied.
    internal static string Csv(GroupDetail[] rows)
    {
        var text=new System.Text.StringBuilder("记录,详情,状态,事件编号,成员,身份,主档编号\r\n");
        foreach(var row in rows)
            text.Append(string.Join(",",Cell(row.Title),Cell(row.Detail),Cell(row.Status),Cell(row.Key),
                Cell(row.MemberName),Cell(row.Identity),row.CustomerId>0?row.CustomerId.ToString(CultureInfo.InvariantCulture):""))
                .Append("\r\n");
        return text.ToString();
    }
    private static string Cell(string value)=>value.IndexOfAny([',','"','\r','\n'])>=0?"\""+value.Replace("\"","\"\"")+"\"":value;
    internal static byte[] CsvBytes(string csv)=>new byte[]{0xEF,0xBB,0xBF}.Concat(new System.Text.UTF8Encoding(false).GetBytes(csv)).ToArray();
    internal static Task WriteCsv(string path,string csv)=>File.WriteAllBytesAsync(path,CsvBytes(csv));
    private string ExportName()
    {
        string kind=Tab switch{0=>"成员名册",1=>"进退群",2=>"指定阅读",_=>"群发言"};
        string group=GroupTitle.Text.Length>0?GroupTitle.Text:Group;
        var clean=new string(group.Where(c=>!Path.GetInvalidFileNameChars().Contains(c)).ToArray());
        return $"{kind}_{clean}_{DateTime.Now:yyyyMMdd_HHmm}.csv";
    }
    private async void ExportRows(object sender,RoutedEventArgs e)
    {
        if(visibleRows.Length==0){Notice.Text="当前没有可导出的记录。";return;}
        try{
            var picker=new FileSavePicker{SuggestedFileName=ExportName()};
            WinRT.Interop.InitializeWithWindow.Initialize(picker,App.WindowHandle);
            picker.FileTypeChoices.Add("CSV 表格",new[]{".csv"});
            var file=await picker.PickSaveFileAsync();
            if(file==null)return;
            await FileIO.WriteBytesAsync(file,CsvBytes(Csv(visibleRows)));
            Notice.Text="已导出 "+visibleRows.Length+" 条当前列表记录。";
        }catch(Exception ex){Notice.Text="导出未完成 · "+ex.Message;}
    }
    private async void ConfirmAllNotices_Click(object sender,RoutedEventArgs e)
    {
        if(!active || Groups.SelectedItem is not GroupChoice choice || choice.PendingNotices<=0)return;
        var account=Account;var group=Group;int count=choice.PendingNotices;
        var dialog=new ContentDialog{XamlRoot=XamlRoot,Title="确认全部提醒",
            Content=new TextBlock{Text=$"确认 {count} 条未处理提醒？成员记录与群关系保持不变。",TextWrapping=TextWrapping.Wrap},
            PrimaryButtonText="确认",CloseButtonText="取消",DefaultButton=ContentDialogButton.Close};
        if(await dialog.ShowAsync()!=ContentDialogResult.Primary || !active || Account!=account || Group!=group)return;
        try{
            int changed=await Task.Run(()=>CrmStore.Current.ConfirmNotices(account,group));
            if(!active || Account!=account || Group!=group)return;
            Refresh();await ContentReady;
            if(active && Account==account && Group==group)Notice.Text=$"已确认 {changed} 条提醒。";
        }catch(Exception ex){if(active && Account==account && Group==group)Notice.Text="确认提醒未完成 · "+ex.Message;}
    }
    private async void RetryAllFailures_Click(object sender,RoutedEventArgs e)
    {
        if(!active || Groups.SelectedItem is not GroupChoice choice || choice.Failures<=0)return;
        var account=Account;var group=Group;
        try{
            var result=await Task.Run(()=>CrmStore.Current.RetryGroupFailures(account,group));
            if(!active || Account!=account || Group!=group)return;
            Refresh();await ContentReady;
            if(active && Account==account && Group==group)Notice.Text=$"已恢复 {result.Recovered} 条异常事件 · 仍异常 {result.Failed} 条。";
        }catch(Exception ex){if(active && Account==account && Group==group)Notice.Text="重试异常事件未完成 · "+ex.Message;}
    }
    // A Geometry instance can be attached to one Path only; every row and the detail pane get their own copy.
    private static Microsoft.UI.Xaml.Media.Geometry? MarkerGeometry(string design)
    {
        if(design.Length==0)return null;
        if(Application.Current.Resources["ModuleIcon"+design] is not string path)return null;
        return (Microsoft.UI.Xaml.Media.Geometry)Microsoft.UI.Xaml.Markup.XamlBindingHelper.ConvertValue(
            typeof(Microsoft.UI.Xaml.Media.Geometry),path);
    }
    private static (Microsoft.UI.Xaml.Media.Brush? Ink,Microsoft.UI.Xaml.Media.Brush? Wash) Tone(string tone)
    {
        string key=tone switch{"Green"=>"Green","Red"=>"Red","Blue"=>"Blue","Indigo"=>"Indigo","Gold"=>"Gold","Orange"=>"Orange",_=>""};
        if(key.Length==0)return (null,null);
        return (Application.Current.Resources["Glyph"+key+"Ink"] as Microsoft.UI.Xaml.Media.Brush,
            Application.Current.Resources["Glyph"+key+"Wash"] as Microsoft.UI.Xaml.Media.Brush);
    }
    private void ApplyFilter()
    {
        var key=Search.Text.Trim();var status=StatusPicker.SelectedItem as string;
        var shown=Tab==3?records.ToArray():records.Where(r=>(Tab!=0||StatusPicker.SelectedIndex<1||r.Status==status)&&
            (r.Title.Contains(key,StringComparison.OrdinalIgnoreCase)||r.Detail.Contains(key,StringComparison.OrdinalIgnoreCase))).ToArray();
        string action=Tab==3?"":T(Tab==0?"MemberEvents":Tab==2 && drill.Length==0?"ViewReceipts":"FindMember");
        string previousStatus="";
        for(int index=0;index<shown.Length;index++)
        {
            var row=shown[index];
            bool section=Tab==2 && drill.Length>0 && ReadFilter.SelectedIndex<=0 && row.Status!=previousStatus;
            var marker=Tone(row.MarkerTone);
            var badge=Tone(row.BadgeTone);
            shown[index]=row with {RelatedAction=action,SectionTitle=section?row.Status:"",
                MarkerGeometry=MarkerGeometry(row.Marker),MarkerInk=marker.Ink,MarkerWash=marker.Wash,
                BadgeInk=badge.Ink,BadgeWash=badge.Wash};
            previousStatus=row.Status;
        }
        Rows.ItemsSource=shown;
        visibleRows=shown;ExportAction.IsEnabled=shown.Length>0;
        ClearMember.Visibility=memberScope!=null?Visibility.Visible:Visibility.Collapsed;
        Notice.Text=Group.Length==0?"未选择群组":Tab==3?(shown.Length==0?"暂无符合条件的群发言":"第 "+(offset/PageSize+1)+" 页 · "+shown.Length+" 条群发言")+" · 跳过建档白名单":Tab==2 && drill.Length==0?$"{shown.Length} 条追踪及异常记录 · 未收到回执的成员状态为未知。":$"第 {offset/PageSize+1} 页 · {shown.Length} 条 · {Account} / {Group}";
        if(memberScope!=null)Notice.Text=memberScope.Name+" · "+Notice.Text;
        UpdateEmptyState(shown.Length);
        UpdateDetailPane(Rows.SelectedItem as GroupDetail);
    }
    private void UpdateEmptyState(int rows)
    {
        bool visible=rows==0;
        if(Group.Length==0){
            RowsEmptyTitle.Text="选择一个群组";
            RowsEmptyHint.Text="从左侧列表选择群组后，这里显示成员名册和进退群事件。";
        }else switch(Tab){
            case 0:
                bool filtered=Search.Text.Trim().Length>0||StatusPicker.SelectedIndex>0||VipFilter.SelectedIndex>0;
                RowsEmptyTitle.Text=filtered?"没有符合条件的成员":"此群暂无成员记录";
                RowsEmptyHint.Text=filtered?"调整搜索或筛选条件后再试。":"勾选群组监控后，同步到的成员会出现在这里。";break;
            case 1:RowsEmptyTitle.Text=TimeFilter.SelectedIndex>0?"该时间范围内暂无进退群事件":"暂无进退群事件";RowsEmptyHint.Text=TimeFilter.SelectedIndex>0?"切换到全部时间，或检查群监控是否在线。":"开启群监控后，成员进出会按时间记录在这里。";break;
            case 2:RowsEmptyTitle.Text="暂无追踪记录";RowsEmptyHint.Text="登记追踪消息后，这里显示逐人阅读回执。";break;
            default:RowsEmptyTitle.Text="暂无群发言";RowsEmptyHint.Text="选定群组并同步消息后，群发言会出现在这里。";break;
        }
        RowsEmpty.Visibility=visible?Visibility.Visible:Visibility.Collapsed;
    }
    private void RowChanged(object sender,SelectionChangedEventArgs e){
        var item=Rows.SelectedItem as GroupDetail;
        ConfirmNotice.Visibility=Tab==1 && item?.Queue=="待确认提醒"?Visibility.Visible:Visibility.Collapsed;
        VerifyIdentity.Visibility=Tab==1 && item?.Queue=="待核对身份" && item.Identity.Length>0?Visibility.Visible:Visibility.Collapsed;
        UpdateRegistrationCommands();Profile.IsEnabled=Rows.SelectedItem is GroupDetail {CustomerId:>0};RetryEvent.Visibility=Tab==1 && Rows.SelectedItem is GroupDetail retry && long.TryParse(retry.Key,out _)?Visibility.Visible:Visibility.Collapsed;TargetsButton.Visibility=Tab==2 && Rows.SelectedItem is GroupDetail {Status:"等待回执"}?Visibility.Visible:Visibility.Collapsed;
        UpdateDetailPane(item);
    }
    // The row detail pane fills the space a single list leaves empty on a wide window. Below 1000 px it
    // folds away so the records keep the full width, matching how the rail collapses.
    private void UpdateDetailPane(GroupDetail? row)
    {
        if(DetailPane==null)return;
        bool show=ActualWidth>=1000 && Group.Length>0 && Tab is 0 or 1;
        DetailPane.Visibility=show?Visibility.Visible:Visibility.Collapsed;
        DetailColumn.Width=show?new GridLength(300):new GridLength(0);
        if(!show)return;
        bool empty=row==null;
        DetailEmpty.Visibility=empty?Visibility.Visible:Visibility.Collapsed;
        DetailBody.Visibility=empty?Visibility.Collapsed:Visibility.Visible;
        if(row==null)return;
        DetailMark.Visibility=row.MarkerVisibility;
        DetailMark.Background=row.MarkerWash;
        DetailIcon.Data=MarkerGeometry(row.Marker);
        DetailIcon.Fill=row.MarkerInk;
        DetailTitle.Text=row.Title;
        DetailSub.Text=row.MemberName.Length>0 && row.MemberName!=row.Title?row.MemberName:"";
        DetailSub.Visibility=DetailSub.Text.Length>0?Visibility.Visible:Visibility.Collapsed;
        DetailStatus.Text=row.Status.Length>0?row.Status:row.Title;
        DetailQueue.Text=row.Queue;
        DetailQueueBorder.Visibility=row.Queue.Length>0?Visibility.Visible:Visibility.Collapsed;
        DetailText.Text=row.Detail;
        DetailProfile.IsEnabled=row.CustomerId>0;
        DetailFile.Visibility=row.Queue=="可建档"?Visibility.Visible:Visibility.Collapsed;
        DetailRelated.Visibility=row.CustomerId>0||row.Identity.Length>0?Visibility.Visible:Visibility.Collapsed;
        DetailRelated.Content=Tab==0?"查看该成员进退群":"查看该成员名册";
    }
    private void CloseDetail(object sender,RoutedEventArgs e)=>Rows.SelectedItem=null;
    private void FileSelectedProfile(object sender,RoutedEventArgs e){if(Rows.SelectedItem is GroupDetail row)_=FileRow(row);}
    private void OpenSelectedRelated(object sender,RoutedEventArgs e){if(Rows.SelectedItem is GroupDetail row)OpenRelated(row);}
    private async void FileMemberProfile(object sender,RoutedEventArgs e)
    {
        if(sender is not FrameworkElement {DataContext:GroupDetail row})return;
        await FileRow(row);
    }
    private async Task FileRow(GroupDetail row)
    {
        if(!Rows.Items.Contains(row) || Tab!=0 || row.Queue!="可建档")return;
        var origin=Location(row);
        try{
            int id=await Task.Run(()=>CrmStore.Current.FileRosterCustomer(origin.Account,origin.Group,row.Identity));
            if(active && Account==origin.Account && Group==origin.Group && Tab==0)
                ProfileRequested?.Invoke(origin with {Selected=row with {CustomerId=id}});
        }catch(Exception ex){if(active && Account==origin.Account && Group==origin.Group)Notice.Text=ex.Message;}
    }
    private void OpenRelated(object sender,RoutedEventArgs e)
    {
        if(sender is FrameworkElement {DataContext:GroupDetail row})OpenRelated(row);
    }
    private void OpenRelated(GroupDetail row)
    {
        if(!Rows.Items.Contains(row))return;
        if(Tab==2 && drill.Length==0){OpenTargets(row);return;}
        if(row.CustomerId<=0 && row.Identity.Length==0)return;
        var receiptOrigin=Tab==2?Location(row):readOrigin;
        restoring=true;
        try
        {
            SelectTab(Tab==0?1:0);
            readOrigin=receiptOrigin;
            memberScope=new MemberScope(row.CustomerId,row.MemberName,row.CustomerId>0?"":row.Identity);
            Search.Text="";
            StatusPicker.SelectedIndex=0;
        }
        finally{restoring=false;}
        ContentReady=detailLoading=LoadDetails(Tab==0?row:null,true);
    }
    private void ClearMemberScope(object sender,RoutedEventArgs e)
    {
        memberScope=null;offset=0;ContentReady=detailLoading=LoadDetails();
        Search.Focus(FocusState.Programmatic);
    }
    private GroupLocation Location(GroupDetail? selected)=>new(Account,Group,Tab,GroupSearch.Text,Search.Text,StatusPicker.SelectedIndex,
        EventFilter.SelectedIndex,TimeFilter.SelectedIndex,ReadFilter.SelectedIndex,SortRoster.IsChecked==true,offset,drill,memberScope,selected,readOrigin,noticeOrigin);
    private void RequestProfile(GroupDetail row)
    {
        if(!active || row.CustomerId<=0 || !Rows.Items.Contains(row))return;
        ProfileRequested?.Invoke(Location(row));
    }
    private void OpenProfile(object sender,RoutedEventArgs e){if(Rows.SelectedItem is GroupDetail row)RequestProfile(row);}
    private async void SimulateGroup(object sender,RoutedEventArgs e)
    {
        var account=Account;var group=Group;
        if(group.Length==0)return;
        var scenario=WorkspaceForms.Choice("合成场景","进群","退群","批量进群","批量退群","重复进群","乱序","重新进群","阅读回执","不完整回执","异常事件","入队后中断","恢复待处理");
        var phone=WorkspaceForms.Text("合成号码","+12025550188");var message=WorkspaceForms.Text("已登记的消息编号");
        var count=WorkspaceForms.Text("事件数量","1");
        if(!await WorkspaceForms.Form(this,"模拟群组事件 · "+account+" / "+group,"执行",()=>{},scenario,phone,message,count))return;
        string model=WorkspaceForms.Value(scenario),number=phone.Text,msg=message.Text;
        if(!int.TryParse(count.Text,out var size)){Notice.Text="请输入有效数量。";return;}
        try{
            var result=await Task.Run(()=>CrmStore.Current.Simulate(account,group,model,number,msg,size));
            if(active&&account==Account&&group==Group){await LoadDetails();Notice.Text=$"已处理 {result.Applied} · 异常 {result.Failed} · 待恢复 {result.Pending}";}
        }catch(Exception error){if(active&&account==Account&&group==Group)Notice.Text=error.Message;}
    }
    private void UpdateRegistrationCommands()
    {
        bool selected=active && Group.Length>0;
        GroupSettingsAction.Visibility=Tab==0?Visibility.Visible:Visibility.Collapsed;
        MemberAction.Visibility=Tab==1?Visibility.Visible:Visibility.Collapsed;
        TrackAction.Visibility=Tab==2 && drill.Length==0?Visibility.Visible:Visibility.Collapsed;
        ReceiptAction.Visibility=Tab==2?Visibility.Visible:Visibility.Collapsed;
        GroupSettingsAction.IsEnabled=MemberAction.IsEnabled=TrackAction.IsEnabled=selected;
        var choice=Groups.SelectedItem as GroupChoice;
        ConfirmAllNotices.Visibility=Tab==1 && choice?.PendingNotices>0?Visibility.Visible:Visibility.Collapsed;
        RetryAllFailures.Visibility=Tab==1 && choice?.Failures>0?Visibility.Visible:Visibility.Collapsed;
        ConfirmAllNotices.IsEnabled=RetryAllFailures.IsEnabled=selected;
        ReceiptAction.IsEnabled=selected && (drill.Length>0
            ? Rows.SelectedItem is GroupDetail {CustomerId:>0}
            : Rows.SelectedItem is GroupDetail {Status:"等待回执"});
    }

    internal Task RegistrationReady {get;private set;}=Task.CompletedTask;
    private async void RegisterInGroup(object sender,RoutedEventArgs e)
    {
        if(!RegistrationReady.IsCompleted)return;
        await (RegistrationReady=RunRegistration(sender,e));
    }

    private async Task RunRegistration(object sender,RoutedEventArgs e)
    {
        if(!active || Groups.SelectedItem is not GroupChoice choice || sender is not Button action)return;
        string account=Account,group=choice.Id,message=drill;
        int tab=Tab;
        bool Current()=>active && Account==account && Group==group && Tab==tab && drill==message;
        void Check(){if(!Current())throw new InvalidOperationException("当前群组或页签已切换，请重新打开登记。");}
        try
        {
            bool saved,changed=true;
            if(action==MemberAction)saved=await GroupRegistration.Member(this,account,group,Check,value=>changed=value);
            else if(action==TrackAction)saved=await GroupRegistration.Track(this,account,group,Check);
            else if(action==GroupSettingsAction)saved=await GroupRegistration.Settings(this,account,group,choice.Title,Check);
            else if(message.Length==0)
            {
                OpenTargets(sender,e);
                await ContentReady;
                if(active && Account==account && Group==group && Tab==2 && drill.Length>0)
                    Notice.Text=records.Length==0?"本条追踪没有可登记回执的目标成员。":"请选择目标成员，再登记回执。";
                return;
            }
            else if(Rows.SelectedItem is GroupDetail {CustomerId:>0} member)
                saved=await GroupRegistration.Receipt(this,account,group,message,member,Check);
            else return;
            if(saved && Current())
            {
                await (ContentReady=action==MemberAction || action==GroupSettingsAction ? LoadGroups(group,true) : LoadDetails());
                if(!changed && Current())Notice.Text="此事件已处理或号码已排除。";
            }
        }
        catch(Exception error){if(Current())Notice.Text=error.Message;}
    }
    private bool railHidden;
    private double? railPixels;
    private void OpenRowProfile(object sender,RoutedEventArgs e){if(sender is FrameworkElement {DataContext:GroupDetail row})RequestProfile(row);}
    internal void FocusCatalog()
    {
        railHidden=false;ApplyRail(ActualWidth);
        GroupSearch.Focus(FocusState.Programmatic);
    }
    private void ToggleRail(object sender,RoutedEventArgs e)
    {
        railHidden=!railHidden;ApplyRail(ActualWidth);
    }
    private void ResizeRail(object sender,Microsoft.UI.Xaml.Controls.Primitives.DragDeltaEventArgs e)=>MoveRail(e.HorizontalChange);
    private void ResizeRailKey(object sender,Microsoft.UI.Xaml.Input.KeyRoutedEventArgs e)
    {
        if(e.Key is Windows.System.VirtualKey.Left or Windows.System.VirtualKey.Right)
        {MoveRail(e.Key==Windows.System.VirtualKey.Left?-16:16);e.Handled=true;}
    }
    private void MoveRail(double delta)
    {
        railPixels=RailWidth.ActualWidth+delta;ApplyRail(ActualWidth);
    }
    private void ApplyRail(double width)
    {
        Rail.Visibility=Splitter.Visibility=railHidden?Visibility.Collapsed:Visibility.Visible;
        RailToggle.Content=railHidden?"展开群组列表":"收起群组列表";
        RailWidth.Width=railHidden?new GridLength(0):railPixels.HasValue?new GridLength(Math.Clamp(railPixels.Value,150,Math.Max(150,width-360))):
            width<780?new GridLength(180):new GridLength(2,GridUnitType.Star);
    }
    private static string Stamp(string value)=>DateTimeOffset.TryParse(value,out var time)?time.ToLocalTime().ToString("yyyy-MM-dd HH:mm"):value;
    // Time ranges follow the local calendar day, matching the timestamps shown in the list.
    private static bool WithinTime(string value,int filter)
    {
        if(filter<=0)return true;
        if(!DateTimeOffset.TryParse(value,out var parsed))return false;
        var local=parsed.ToLocalTime();var now=DateTimeOffset.Now;
        return filter switch{
            1=>local.Date==now.LocalDateTime.Date,
            2=>local>=now.AddDays(-7),
            3=>local>=now.AddDays(-30),
            _=>true};
    }
    private void AdjustLayout(object sender,SizeChangedEventArgs e)
    {
        if(RailToggle!=null && Splitter!=null)ApplyRail(e.NewSize.Width);
        if(DetailPane!=null)UpdateDetailPane(Rows.SelectedItem as GroupDetail);
    }
}
