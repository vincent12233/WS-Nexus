using System;
using System.Diagnostics;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace WSNexus;

// Owned by the UI thread. The stdio channel is private to the native app and its child.
internal sealed partial class WsDeviceSession
{
    internal static WsDeviceSession Shared=>ForMonitor(Account);
    private static readonly Dictionary<string,WsDeviceSession> monitors=new(StringComparer.Ordinal);
    internal static WsDeviceSession ForMonitor(string owner){
        if(!monitors.TryGetValue(owner,out var device))monitors[owner]=device=new(owner,false);
        return device;
    }
    internal static event Action? MonitorChanged;
    internal static event Action<string,string>? MonitorLoginMoved;
    private string? monitorDestination;
    private static readonly Dictionary<string,WsDeviceSession> ordinary=new(StringComparer.Ordinal);
    internal static WsDeviceSession ForPrivate(string account)
    {
        if(!ordinary.TryGetValue(account,out var session))ordinary[account]=session=new(account,true);
        return session;
    }
    private static readonly Dictionary<string,WsDeviceSession> groupInboxes=new(StringComparer.Ordinal);
    internal static WsDeviceSession ForGroupInbox(string owner){
        if(!CrmStore.IsGroupInbox(owner))throw new ArgumentException("群聊账号无效。");
        if(!groupInboxes.TryGetValue(owner,out var session))groupInboxes[owner]=session=new(owner,false);
        return session;
    }
    private bool GroupInbox=>!isPrivate && CrmStore.IsGroupInbox(owner);
    internal static void ResumeWorkspaceConnections()
    {
        if(CrmStore.DemoMode)return;
        if(CrmStore.Current.Preference("ws.device.binding/"+Account,"")=="legacy/unverified" &&
           CrmStore.Current.Preference(CrmStore.LegacyMonitorDevice,"").Length==0 && ForMonitor(Account).HasSavedSession())
            CrmStore.Current.AdoptLegacyMonitorDevice();
        foreach(var assistant in CrmStore.Current.AssistantAccounts()){
            // An account switched to WAHA resumes that bridge instead of starting a second device login.
            if(BridgeGateway.KindFor(assistant.Key)==BridgeKind.Waha){
                var bridge=BridgeGateway.Private(assistant.Key);
                if(bridge.HasSavedSession() && CrmStore.Current.Preference("ws.paused/"+assistant.Key,"0")!="1" && !bridge.Busy)
                    bridge.Start();
                continue;
            }
            Resume(ForPrivate(assistant.Key));
        }
        foreach(var seat in CrmStore.Current.GroupSeats(CrmStore.SupportInbox).Concat(CrmStore.Current.GroupSeats(CrmStore.VipInbox)))Resume(ForGroupInbox(seat));
        foreach(var name in CrmStore.Current.MonitorAccounts()){
            var device=ForMonitor(name);
            if(device.HasSavedSession() && CrmStore.Current.Preference("ws.paused/"+name,"0")!="1" && device.TryDirectoryScope(out var scope) && scope.Mode!="off")device.Start(name);
        }
        static void Resume(WsDeviceSession device){
            if(device.HasSavedSession() && CrmStore.Current.Preference("ws.paused/"+device.owner,"0")!="1")
                device.Start(device.owner);
        }
    }

    internal void PauseInbox(){
        CrmStore.Current.SavePreference("ws.paused/"+owner,"1");
        Stop();
    }
    internal void ConnectInbox(){
        CrmStore.Current.SavePreference("ws.paused/"+owner,"0");
        Start(owner);
    }

    internal static void StopAll(){foreach(var device in ordinary.Values.Concat(groupInboxes.Values).Concat(monitors.Values))device.Stop();}
    internal static event Action<string,string>? PrivateDataChanged;
    internal static event Action? PrivateStateChanged;
    // Other transports (WAHA) publish the same desk events without owning the device session.
    internal static void NotifyPrivateState()=>PrivateStateChanged?.Invoke();
    internal static void NotifyPrivateData(string account,string phone)=>PrivateDataChanged?.Invoke(account,phone);
    private readonly string owner;
    private readonly bool isPrivate;
    private readonly Dictionary<string,TaskCompletionSource<bool>> sends=new();
    private readonly Dictionary<string,TaskCompletionSource<bool>> reads=new();
    private readonly SemaphoreSlim readGate=new(1,1);
    private readonly Dictionary<string,string> history=new();
    private readonly SemaphoreSlim writes=new(1,1);
    private StreamWriter? commandPipe;
    private string? connectionId;
    private string SendingConnection()=>State=="online" && connectionId!=null && lifetime?.IsCancellationRequested==false
        ?connectionId:throw new IOException("账号连接已改变，请核对会话后再发送。");
    private WsDeviceSession(string owner,bool isPrivate){this.owner=owner;this.isPrivate=isPrivate;}
    internal string History(string phone)=>history.GetValueOrDefault(phone,"等待设备提供此会话的消息");
    private async Task Command(object command)
    {
        var pipe=commandPipe;
        var connection=connectionId;
        await writes.WaitAsync();
        try{
            if(pipe==null || pipe!=commandPipe || connection!=connectionId || lifetime?.IsCancellationRequested!=false || State!="online")throw new InvalidOperationException("账号未连接。");
            await pipe.WriteLineAsync(JsonSerializer.Serialize(command));
            await pipe.FlushAsync();
        }finally{writes.Release();}
    }
    internal async Task AddPeer(string phone)
    {
        CrmStore.Current.AllowPrivatePeer(owner,phone);
        if(State=="online")await Command(new {action="add",phone,anchor=CrmStore.Current.PrivateAnchor(owner,phone)});
    }
    internal async Task SetDiscovery(bool enabled)
    {
        CrmStore.Current.SetAutoPrivate(owner,enabled);
        if(State=="online")await ApplyChatSyncSettings(automatic:true);
    }
    private Task ApplyChatSyncSettings(bool automatic)=>Command(new {
        action="sync-settings",discover=CrmStore.Current.AutoPrivate(owner),
        directory=CrmStore.Current.AccountHistory(owner),automatic
    });
    private string directorySize="";
    private long storedTexts;
    internal string DirectoryCounts=>directorySize==""?"":$"设备目录 {directorySize} · 已存文字 {storedTexts}";
    internal string ArchiveStatus {get;private set;}="";
    internal string ChatSyncStatus {get;private set;}="";
    internal async Task SyncDirectory()
    {
        if(!isPrivate)throw new InvalidOperationException();
        CrmStore.Current.EnableAccountHistory(owner);
        if(State=="online")await ApplyChatSyncSettings(automatic:false);
        else if(!Busy)Start(owner);
    }
    internal Task RequestHistory(string phone){CrmStore.Current.CheckPrivatePeer(owner,phone);return Command(new{action="history",phone,anchor=CrmStore.Current.PrivateAnchor(owner,phone)});}
    // Throws SendNotDeliveredException when the text provably never reached WhatsApp, and SendUnconfirmedException
    // (carrying the stable message id) when it may have been delivered and must be checked against the local record.
    internal Task SendText(string phone,string body,string? id=null)
    {
        if(!isPrivate || body.Length>16000 || string.IsNullOrWhiteSpace(body))throw new ArgumentException("请输入 1 至 16000 个字符。");
        CrmStore.Current.CheckPrivatePeer(owner,phone);
        CheckOutgoingText(body);
        id??=NewTextId();
        return Deliver(id,TimeSpan.FromSeconds(55),connection=>[new{action="add",phone},new{action="send",connectionId=connection,phone,text=body,id}]);
    }
    // The bubble is queued under this id before the call, so the device echo and the tick share one key.
    internal static string NewTextId()=>Guid.NewGuid().ToString("N").ToUpperInvariant();
    // Receipts are queued locally before sending, so an offline open keeps them for the next open or reconnect.
    internal async Task MarkRead(string phone,string[] ids)
    {
        if(!isPrivate)return;
        var valid=ids.Where(id=>id.Length is >0 and <=160).Distinct().ToArray();
        if(valid.Length>0){
            try{CrmStore.Current.AddPendingReads(owner,phone,valid);}
            catch(Microsoft.Data.Sqlite.SqliteException){/* Already queued by the store commit that cleared the unread rows. */}
            catch(InvalidOperationException){/* The workspace changed; the queued receipt stays in its own database. */}
        }
        await FlushRead(phone);
    }
    private long readRetryAt;
    internal Task RetryReads(string phone)
    {
        // The rail can reload many times per minute; a receipt that WhatsApp keeps rejecting is retried
        // on a short interval instead of once per refresh.
        long now=Environment.TickCount64;
        if(now-readRetryAt<5000)return Task.CompletedTask;
        readRetryAt=now;
        return FlushRead(phone);
    }
    // Sends queued receipts in batches of at most 100, dropping each batch only after the bridge confirms
    // WhatsApp accepted it. A disconnect or error leaves the rest queued for the next attempt.
    private async Task FlushRead(string phone)
    {
        if(!isPrivate || phone.Length==0)return;
        await readGate.WaitAsync();
        try{
            try{
                await CrmStore.DrainReadQueue(
                    ()=>CrmStore.Current.PendingReads(owner,phone),
                    async batch=>{
                        string token=Guid.NewGuid().ToString("N").ToUpperInvariant();
                        var ack=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                        reads[token]=ack;
                        try{
                            await Command(new{action="read",phone,ids=batch,id=token});
                            return await ack.Task.WaitAsync(TimeSpan.FromSeconds(30));
                        }
                        catch(InvalidOperationException){return false;}
                        catch(IOException){return false;}
                        catch(TimeoutException){return false;}
                        finally{reads.Remove(token);}
                    },
                    batch=>CrmStore.Current.DropPendingReads(owner,phone,batch),
                    ()=>State=="online" && connectionId!=null);
            }
            catch(Microsoft.Data.Sqlite.SqliteException){/* The queue stays in the local database for the next attempt. */}
            catch(InvalidOperationException){/* The workspace changed while receipts were being drained. */}
        }
        finally{readGate.Release();}
    }
    private async Task FlushPendingReads(HashSet<string> scoped)
    {
        try{
            foreach(var peer in CrmStore.Current.PendingReadPeers(owner).Where(scoped.Contains))
                await FlushRead(peer);
        }catch(Microsoft.Data.Sqlite.SqliteException){/* The queue stays in the local database for the next attempt. */}
        catch(InvalidOperationException){/* The workspace changed while the device was reconnecting. */}
    }
    private async Task Deliver(string id,TimeSpan wait,Func<string,object[]> commands,Action? cleanup=null)
    {
        string connection;
        try{connection=SendingConnection();}catch(IOException ex){throw new SendNotDeliveredException(ex.Message);}
        var completion=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        sends.Add(id,completion);
        var steps=commands(connection);
        int written=0;
        try{
            foreach(var step in steps){await Command(step);written++;}
            await completion.Task.WaitAsync(wait);
        }catch(SendNotDeliveredException){throw;}
        catch(InvalidOperationException ex) when(written<steps.Length){throw new SendNotDeliveredException(ex.Message);}
        catch(Exception ex){throw new SendUnconfirmedException(id,ex);}
        finally{sends.Remove(id);cleanup?.Invoke();}
    }
    private void CheckOutgoingText(string text)
    {
        if(CrmStore.Current.BlocksChinese(owner) && CrmStore.ContainsHan(text))
            throw new ArgumentException("当前助理禁止发送中文，请先修改消息正文或文件名。");
    }
    private sealed record Upload(string Phone,string Kind,string Name,string Mime,byte[] Bytes);
    private readonly Dictionary<string,Upload> uploads=new();
    internal async Task SetMediaEnabled(bool enabled)
    {
        CrmStore.Current.SetReceiveMedia(owner,enabled);
        if(State=="online")await Command(new{action="media-setting",enabled});
    }
    internal Task SendMedia(string phone,string kind,string name,string mime,byte[] bytes)
    {
        if(!isPrivate || State!="online" || bytes.Length is <1 or >CrmStore.MediaLimit)throw new InvalidOperationException("无法发送附件，请检查连接和文件大小。");
        CrmStore.Current.CheckPrivatePeer(owner,phone);
        if(kind=="document")CheckOutgoingText(name);
        string id=Guid.NewGuid().ToString("N").ToUpperInvariant();
        uploads.Add(id,new(phone,kind,name,mime,bytes));
        return Deliver(id,TimeSpan.FromMinutes(2),connection=>[new{action="add",phone},
            new{action="media-send",connectionId=connection,phone,kind,name,mime,data=Convert.ToBase64String(bytes),id}],()=>uploads.Remove(id));
    }
    internal sealed record GroupScope(string Mode,string Title="",string Jid="",bool Members=false)
    {
        internal void Validate(){
            if(Mode is not ("off" or "single" or "all") || (Mode!="single" && (Title!="" || Jid!="" || Members)) ||
                (Mode=="single" && (string.IsNullOrWhiteSpace(Title) || Title.Length>256 || Title.Any(char.IsControl))) ||
                (Jid!="" && !System.Text.RegularExpressions.Regex.IsMatch(Jid,@"\A[0-9]{5,20}(?:-[0-9]{5,20})?@g\.us\z")) ||
                (Members && Jid==""))throw new InvalidDataException("请核对群名及群编号；成员监控需要已绑定的稳定 JID。");
        }
    }
    private string ScopeKey=>"ws.groups.scope/"+owner;
    internal GroupScope DirectoryScope(){
        if(GroupInbox)return new("all");
        var saved=CrmStore.Current.Preference(ScopeKey,"");
        if(saved.Length>0){
            var scope=JsonSerializer.Deserialize<GroupScope>(saved)??throw new InvalidDataException("群同步配置无效。");
            scope.Validate();
            return scope.Mode=="single" && CrmQaWorkspace.Root==null?new("all"):scope;
        }
        string? title=owner==Account?ReadDirectoryScope():null;
        if(title==null)return new(CrmQaWorkspace.Root==null?"all":"off");
        var pin=ReadMemberPin(title);
        return new("single",title,pin?.Group??"",pin!=null);
    }
    internal bool TryDirectoryScope(out GroupScope scope){
        try{scope=DirectoryScope();return true;}
        catch(Exception error) when(error is InvalidDataException or JsonException or IOException or UnauthorizedAccessException){
            scope=new("off");
            DirectoryStatus="未能读取群同步设置，请打开群同步设置核对范围。";
            return false;
        }
    }
    internal async Task ConfigureGroups(GroupScope scope){
        scope.Validate();
        if(isPrivate || CrmStore.DemoMode)throw new InvalidOperationException("需要专用账号。");
        Stop();
        if(running!=null)await running;
        CrmStore.Current.SavePreference(ScopeKey,JsonSerializer.Serialize(scope));
        DirectoryStatus=scope.Mode=="off"?"群同步已暂停":"群同步范围已保存";
        NotifyDeviceChanged();
        if(HasSavedSession())Start(owner);
    }
    private readonly Dictionary<string,string> groupHealth=new(StringComparer.Ordinal);
    internal string GroupWatchStatus(string group)=>State=="online"?groupHealth.GetValueOrDefault(group,"等待成员同步"):"等待连接";
    internal bool AllowsWatch(GroupScope scope,string group)=>scope.Mode=="all" || (scope.Mode=="single" && scope.Jid==group);
    private object[] WatchList(GroupScope scope)=>CrmStore.Current.GroupWatches(owner).Where(r=>AllowsWatch(scope,r[0])).Select(r=>(object)new{jid=r[0],token=r[1]}).ToArray();
    internal async Task ApplyWatch(string jid,bool on,string? channel=null){
        var scope=DirectoryScope();
        if(isPrivate || CrmStore.DemoMode || !AllowsWatch(scope,jid))throw new InvalidOperationException("请先启用此群的目录同步。");
        CrmStore.Current.SetGroupWatch(owner,jid,on,channel:channel);
        groupHealth.Remove(jid);
        if(State=="online")await Command(new{action="watch-groups",groups=WatchList(scope)});
        else if(!Busy && HasSavedSession())Start(owner);
    }
    internal Task RefreshGroups()=>Command(new{action="groups-refresh"});
    private Task? running;
    internal const string Account=CrmStore.SpeechMonitorAccount;
    internal string State {get;private set;}="idle";
    internal string DirectoryStatus {get;private set;}="";
    internal byte[]? Image {get;private set;}
    internal event Action? Changed;
    internal bool Busy=>lifetime!=null;
    private CancellationTokenSource? lifetime;

    internal void Start(string selected)
    {
        if(Busy)return;
        if(selected!=owner || !MayConnect())
        {Update("restricted");return;}
        lifetime=new CancellationTokenSource();
        running=RunAsync(CrmStore.Current.RuntimeIdentity,lifetime);
    }
    private void NotifyDeviceChanged(){Changed?.Invoke();if(!isPrivate && !GroupInbox)MonitorChanged?.Invoke();}
    private bool MayConnect()=>!CrmStore.DemoMode && CrmStore.Current.Query(
        "SELECT 1 FROM account WHERE name=$p0 AND kind=$p1 AND NOT EXISTS(SELECT 1 FROM disabled_account WHERE name=$p0)",
        owner,isPrivate?"普通 WS":"专用 WS").Length==1;

    internal void Stop()=>lifetime?.Cancel();
    private void Update(string state,byte[]? image=null){
        if(State=="online" && state!="online"){
            connectionId=null;
            foreach(var send in sends.Values)send.TrySetException(new IOException("连接已断开，请核对发送结果。"));
        }
        State=state;Image=image;NotifyDeviceChanged();if(isPrivate)PrivateStateChanged?.Invoke();
    }
    private byte[] DeviceKey(string folder,string workspace)
    {
        var path=Path.Combine(folder,"device.key");
        var context=Encoding.UTF8.GetBytes("WSNexus.device.1/"+workspace+"/"+DeviceOwner);
        if(File.Exists(path))return ProtectedData.Unprotect(File.ReadAllBytes(path),context,DataProtectionScope.CurrentUser);
        if(File.Exists(Path.Combine(folder,"device.sealed")))throw new CryptographicException();
        var key=RandomNumberGenerator.GetBytes(32);
        File.WriteAllBytes(path+".tmp",ProtectedData.Protect(key,context,DataProtectionScope.CurrentUser));
        File.Move(path+".tmp",path);
        return key;
    }
    private string DeviceOwner=>isPrivate || GroupInbox?owner:CrmStore.Current.MonitorStorageIdentity(owner);
    private string DeviceFolder(string workspace)
    {
        string parent=CrmQaWorkspace.Root??Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"WSNexus-TestDevices");
        return Path.Combine(parent,"device-login",workspace,isPrivate?"ordinary-"+Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(owner))):GroupInbox?"group-"+Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(owner))):DeviceOwner==Account?"special-A":"monitor-"+Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(DeviceOwner))));
    }
    internal bool HasSavedSession()=>File.Exists(Path.Combine(DeviceFolder(CrmStore.Current.RuntimeIdentity),"device.sealed"));
    private static string? ReadDirectoryScope()
    {
        if(CrmQaWorkspace.Root is not {} root || CrmStore.PreviewDataFolder!=CrmQaWorkspace.Data)return null;
        var path=Path.Combine(root,"baileys-test-group.txt");
        CrmQaWorkspace.ValidateInputFile(path);
        if(!File.Exists(path))return null;
        var title=File.ReadAllText(path).Trim();
        if(title.Length is <1 or >180 || System.Linq.Enumerable.Any(title,char.IsControl))throw new InvalidDataException();
        return title;
    }
    private static CrmStore.MemberScopePin? ReadMemberPin(string? target)
    {
        if(target==null || CrmQaWorkspace.Root is not {} root)return null;
        var path=Path.Combine(root,"baileys-members-jid.txt");
        CrmQaWorkspace.ValidateInputFile(path);
        if(!File.Exists(path))return null;
        string jid=File.ReadAllText(path).Trim();
        if(!System.Text.RegularExpressions.Regex.IsMatch(jid,@"\A[0-9]{5,20}(?:-[0-9]{5,20})?@g\.us\z") ||
            CrmStore.Current.Query("SELECT 1 FROM group_title WHERE account=$p0 AND group_id=$p1 AND title=$p2",Account,jid,target).Length!=1)
            throw new InvalidDataException("成员同步需要已绑定的群。");
        return new(Account,jid,target);
    }
    private static CrmStore.DeviceMember ReadMember(JsonElement node)=>new(
        node.GetProperty("identity").GetString()??"",node.GetProperty("phone").GetString()??"");
    private async Task AcceptMembersAsync(string state,JsonElement packet,CrmStore.MemberScopePin pin)
    {
        if(packet.GetProperty("jid").GetString()!=pin.Group)throw new InvalidDataException("群编号不匹配。");
        try{
            if(state=="member-unavailable")groupHealth[pin.Group]="当前账号的已加入群目录中没有此群";
            else if(state=="member-error")groupHealth[pin.Group]="成员同步未完成，可点立即同步重试";
            else{
                var at=DateTimeOffset.FromUnixTimeSeconds(packet.GetProperty("at").GetInt64());
                if(state=="roster"){
                    var people=packet.GetProperty("people").EnumerateArray().Select(ReadMember).ToArray();
                    bool complete=packet.GetProperty("complete").GetBoolean();
                    await Task.Run(()=>CrmStore.Current.ReceiveDeviceRoster(pin,pin.Group,people,at,complete));
                    groupHealth[pin.Group]=complete?$"正在监控 · 名册 {people.Length} 人":$"部分名册 · 本次收到 {people.Length} 人";
                }else{
                    var person=ReadMember(packet);
                    var source=packet.GetProperty("source").GetString()??"";
                    var kind=packet.GetProperty("kind").GetString()??"";
                    bool removed=packet.TryGetProperty("removed",out var flag) && flag.ValueKind==JsonValueKind.True;
                    await Task.Run(()=>CrmStore.Current.ReceiveDeviceMember(pin,pin.Group,person,at,source,kind,removed));
                }
            }
        }catch(Exception){groupHealth[pin.Group]="成员写入失败，可点立即同步重试";}
        NotifyDeviceChanged();
    }
    private async Task AcceptDirectoryAsync(JsonElement packet,GroupScope scope)
    {
        string? result=packet.GetProperty("result").GetString();
        DirectoryStatus=result switch{
            "missing"=>"此账号的已加入群目录中没有目标群","ambiguous"=>"找到多个同名群，请在群同步设置填写 JID",
            "query-error"=>"群目录请求失败，可点立即同步重试","too-large"=>"群数量超过单次同步上限","catalog" or "match"=>"正在保存群目录",
            _=>"群目录格式无效，本次未保存"};
        try{
            if(scope.Mode=="all" && result=="catalog"){
                var rows=packet.GetProperty("groups").EnumerateArray().Select(x=>new CrmStore.DirectoryGroup(x.GetProperty("id").GetString()!,x.GetProperty("title").GetString()!)).ToArray();
                await Task.Run(()=>GroupInbox?CrmStore.Current.ReceiveGroupDirectory(owner,DateTimeOffset.UtcNow,rows):CrmStore.Current.ReceiveMonitorDirectory(owner,DateTimeOffset.UtcNow,rows));
                await Command(new{action="watch-groups",groups=WatchList(scope)});
                DirectoryStatus=$"已同步 {rows.Length} 个群 · {DateTime.Now:HH:mm}";
            }else if(scope.Mode=="single" && result=="match"){
                var title=packet.GetProperty("title").GetString()!;var jid=packet.GetProperty("jid").GetString()!;
                if(scope.Jid.Length>0?scope.Jid!=jid:scope.Title!=title)throw new InvalidDataException("目标群不匹配");
                await Task.Run(()=>CrmStore.Current.ReceiveTargetDirectory(owner,title,jid,"Baileys 群目录"));
                CrmStore.Current.SavePreference(ScopeKey,JsonSerializer.Serialize(scope with{Title=title,Jid=jid}));
                if(scope.Members)CrmStore.Current.SetGroupWatch(owner,jid,true,true);
                await Command(new{action="watch-groups",groups=WatchList(scope with{Jid=jid})});
                DirectoryStatus=$"指定群目录已同步 · {DateTime.Now:HH:mm}";
            }
        }catch{DirectoryStatus="群目录未保存，请核对群编号、专用账号权限或本地数据库。";}
        NotifyDeviceChanged();
    }
    private static bool IsNewMessage(JsonElement p)=>p.TryGetProperty("notify",out var value) && value.ValueKind==JsonValueKind.True;
    internal static JsonDocument? DevicePacket(string line,int max)
    {
        const string prefix="WSN1 ";
        if(!line.StartsWith(prefix,StringComparison.Ordinal))return null;
        if(line.Length>max)throw new InvalidDataException();
        return JsonDocument.Parse(line.AsMemory(prefix.Length));
    }
    private async Task RunAsync(string workspace,CancellationTokenSource stop)
    {
        try{
            int delay=2;
            while(!stop.IsCancellationRequested){
                monitorDestination=null;
                await RunDevice(workspace,stop);
                if(monitorDestination is string next && !stop.IsCancellationRequested && workspace==CrmStore.Current.RuntimeIdentity){
                    var target=ForMonitor(next);
                    target.Stop();
                    if(target.running is {} ending)await ending.WaitAsync(stop.Token);
                    if(stop.IsCancellationRequested || workspace!=CrmStore.Current.RuntimeIdentity)break;
                    target.Start(next);
                    MonitorLoginMoved?.Invoke(owner,next);
                    break;
                }
                if(stop.IsCancellationRequested || State is not ("interrupted" or "busy") || !HasSavedSession())break;
                if(State!="busy")Update("reconnecting");
                await Task.Delay(TimeSpan.FromSeconds(delay),stop.Token);
                if(workspace!=CrmStore.Current.RuntimeIdentity || !MayConnect()){Update("restricted");break;}
                delay=Math.Min(delay*2,60);
            }
            if(stop.IsCancellationRequested)Update("idle");
            else if(State=="interrupted")Update("offline");
        }catch(OperationCanceledException) when(stop.IsCancellationRequested){Update("idle");}
        catch(Exception){Update("failed");}
        finally{
            lifetime=null;stop.Dispose();
            if(isPrivate)PrivateStateChanged?.Invoke();
            NotifyDeviceChanged();
        }
    }

    private async Task RunDevice(string workspace,CancellationTokenSource stop)
    {
        ArchiveStatus="";Update("starting");
        using var child=new Process();
        FileStream? writerLock=null;
        bool started=false;
        try
        {
            string node=Path.Combine(AppContext.BaseDirectory,"WsLogin","node.exe");
            if(!File.Exists(node))
                node=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"nodejs","node.exe");
            string helper=Path.Combine(AppContext.BaseDirectory,"WsLogin","login.mjs");
            if(!File.Exists(node) || !File.Exists(helper)){Update("runtime-missing");return;}
            var scope=isPrivate?new GroupScope("off"):DirectoryScope();
            string? target=scope.Mode=="single"?scope.Title:null;
            bool globalHistory=isPrivate && CrmStore.Current.AccountHistory(owner);
            var counts=isPrivate?CrmStore.Current.PrivateSyncCounts(owner):null;
            if(counts!=null){directorySize=counts[0];storedTexts=long.Parse(counts[1]);}
            var peers=isPrivate?CrmStore.Current.PrivatePeers(owner).Select(phone=>new {phone,anchor=globalHistory?null:CrmStore.Current.PrivateAnchor(owner,phone)}).ToArray():null;
            string physical=DeviceOwner;
            string folder=DeviceFolder(workspace);
            Directory.CreateDirectory(folder);
            try {writerLock=new FileStream(Path.Combine(folder,"device.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);}
            catch(IOException){Update("busy");return;}
            var key=DeviceKey(folder,workspace);
            try
            {
                var info=new ProcessStartInfo(node){
                    UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=folder,
                    RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,
                    StandardInputEncoding=new UTF8Encoding(false),StandardOutputEncoding=new UTF8Encoding(false)
                };
                info.ArgumentList.Add(helper);
                info.Environment.Remove("NODE_OPTIONS");info.Environment.Remove("NODE_DEBUG");
                info.Environment.Remove("NODE_PATH");info.Environment.Remove("SSLKEYLOGFILE");
                info.Environment.Remove("NODE_TLS_REJECT_UNAUTHORIZED");
                child.StartInfo=info;
                child.Start();started=true;
                child.ErrorDataReceived+=(_,_)=>{};child.BeginErrorReadLine();
                await child.StandardInput.WriteLineAsync(JsonSerializer.Serialize(new {key=Convert.ToBase64String(key),target,groupChat=GroupInbox,allGroups=scope.Mode=="all",pinnedGroup=scope.Jid,watchGroups=Array.Empty<object>(),privateAccounts=peers,mediaEnabled=isPrivate && CrmStore.Current.ReceiveMediaEnabled(owner),accountHistory=globalHistory,discover=isPrivate && CrmStore.Current.AutoPrivate(owner)}));
                await child.StandardInput.FlushAsync();
                commandPipe=child.StandardInput;
            }
            finally{CryptographicOperations.ZeroMemory(key);}
            string? line;
            string? verifiedIdentity=null;
            bool historyWriteFailed=false;
            while((line=await child.StandardOutput.ReadLineAsync(stop.Token))!=null){
                using var packet=DevicePacket(line,isPrivate?4*((CrmStore.MediaLimit+2)/3)+4096:4*1024*1024);
                if(packet==null)continue;
                var state=packet.RootElement.GetProperty("state").GetString();
                // Verify the linked account before consuming any payload, including history delivered before "online".
                if(state is not ("qr" or "paired" or "connecting" or "reconnecting" or "offline" or "revoked" or "session-error" or "replaced" or "failed" or "store-error")){
                    var identity=packet.RootElement.TryGetProperty("sourceIdentity",out var stamp)?stamp.GetString():null;
                    if(identity is not {Length:64} || !System.Text.RegularExpressions.Regex.IsMatch(identity,@"\A[0-9a-f]{64}\z")){
                        Update("identity-unknown");return;
                    }
                    if(verifiedIdentity!=identity){
                        if(isPrivate || GroupInbox){
                            if(!CrmStore.Current.ClaimInboxIdentity(owner,identity)){Update("identity-conflict");return;}
                        }else{
                            var destination=CrmStore.Current.ResolveMonitorLogin(owner,physical,identity,out var paused);
                            if(paused!=null)ForMonitor(paused).Stop();
                            if(destination!=owner){monitorDestination=destination;Update("monitor-moved");return;}
                        }
                        verifiedIdentity=identity;
                    }
                }
                if(state=="revoked" && (isPrivate || GroupInbox))CrmStore.Current.ReleaseInboxIdentity(owner);
                if(state is ("archive-ready" or "archive-wait") && (isPrivate || GroupInbox)){
                    ArchiveStatus=state=="archive-ready"?"已核对 WhatsApp 归档":"等待核对 WhatsApp 归档，仅接收已确认未归档的会话";
                    if(isPrivate)PrivateStateChanged?.Invoke();else NotifyDeviceChanged();
                    continue;
                }
                if(isPrivate && state?.StartsWith("private-",StringComparison.Ordinal)==true){
                    var p=packet.RootElement;
                    if(state=="private-portrait"){
                        AcceptPortrait(p);
                    }else if(state=="private-media-offer"){
                        var phone=p.GetProperty("phone").GetString()!;
                        bool allow=await Task.Run(()=>CrmStore.Current.ShouldFetchMedia(owner,phone,p.GetProperty("key").GetString()!));
                        await Command(new{action="media-fetch",token=p.GetProperty("token").GetString(),allow});
                    }else if(state=="private-media"){
                        var phone=p.GetProperty("phone").GetString()!;
                        try{
                            var added=await Task.Run(()=>CrmStore.Current.StorePrivateMedia(owner,phone,p.GetProperty("key").GetString()!,p.GetProperty("outgoing").GetBoolean(),
                                p.GetProperty("at").GetInt64(),p.GetProperty("kind").GetString()!,p.GetProperty("name").GetString()!,p.GetProperty("mime").GetString()!,p.GetProperty("data").GetBytesFromBase64(),notify:IsNewMessage(p),caption:p.TryGetProperty("caption",out var caption)?caption.GetString()??"":""));
                            if(added>0){await Command(new{action="add",phone});PrivateDataChanged?.Invoke(owner,phone);}
                        }catch{history[phone]="附件未保存，请检查接收权限或可用空间。";PrivateStateChanged?.Invoke();}
                    }else if(state=="private-uploaded"){
                        var id=p.GetProperty("id").GetString()!;
                        if(uploads.TryGetValue(id,out var upload) && sends.TryGetValue(id,out var pending)){
                            try{
                                await Task.Run(()=>CrmStore.Current.StorePrivateMedia(owner,upload.Phone,id,true,p.GetProperty("at").GetInt64(),
                                    upload.Kind,upload.Name,upload.Mime,upload.Bytes,true));
                                pending.TrySetResult(true);PrivateDataChanged?.Invoke(owner,upload.Phone);
                            }catch(Exception ex){pending.TrySetException(ex);}
                        }
                    }else if(state=="private-media-error"){
                        var phone=p.GetProperty("phone").GetString()!;
                        history[phone]=p.GetProperty("reason").GetString() switch{"size"=>"附件超出本机接收范围（1 字节至 8 MiB）。","busy"=>"附件队列已满。",_=>"附件下载或完整性校验失败。"};
                        PrivateStateChanged?.Invoke();
                    }else if(state=="private-sync"){
                        var result=p.GetProperty("result").GetString();
                        if(result=="requested")historyWriteFailed=false;
                        ChatSyncStatus=result switch{
                            "received" when historyWriteFailed=>"手机已返回数据，部分历史未写入本机。请检查资料库后重试同步。",
                            "requested"=>"已请求手机同步，等待返回会话","received"=>"设备已返回会话批次","accepted"=>"手机已接受请求，等待会话数据",
                            "unsupported"=>"手机不支持重发历史。新私聊会继续收录。","timeout"=>"手机尚未回传历史，可继续接收新私聊。",
                            "directory-error"=>"会话目录暂未更新，新消息仍会继续接收。","declined"=>"手机已拒绝共享历史","expired"=>"手机端历史请求已过期","phone-offline"=>"手机当前离线",_=>"同步请求未完成，可稍后重试"};
                        PrivateStateChanged?.Invoke();
                    }else if(state=="private-batch"){
                        var opts=new JsonSerializerOptions{PropertyNameCaseInsensitive=true};
                        var people=p.GetProperty("people").Deserialize<CrmStore.RemoteThread[]>(opts)??[];
                        var texts=p.GetProperty("texts").Deserialize<CrmStore.RemoteText[]>(opts)??[];
                        try{
                            var totals=await Task.Run(()=>{
                                CrmStore.Current.AcceptPrivateHistory(owner,people,texts);
                                return CrmStore.Current.PrivateSyncCounts(owner);
                            });
                            directorySize=totals[0];storedTexts=long.Parse(totals[1]);PrivateDataChanged?.Invoke(owner,"");
                        }catch{historyWriteFailed=true;ChatSyncStatus="部分历史未保存，请检查本地资料库。";PrivateStateChanged?.Invoke();}
                    }else if(state=="private-text"){
                        string phone=p.GetProperty("phone").GetString()!;
                        string messageId=p.GetProperty("key").GetString()!;
                        try{
                            int count=await Task.Run(()=>CrmStore.Current.AcceptPrivateText(owner,phone,messageId,p.GetProperty("body").GetString()!,p.GetProperty("outgoing").GetBoolean(),p.GetProperty("at").GetInt64(),IsNewMessage(p)));
                            if(count>0){storedTexts+=count;PrivateDataChanged?.Invoke(owner,phone);}
                        }catch(Exception ex){
                            if(sends.TryGetValue(messageId,out var pending))pending.TrySetException(ex);
                            history[phone]="本条文字未保存，请核对会话和本地存储状态。";PrivateStateChanged?.Invoke();
                        }
                    }else if(state=="private-history"){
                        var phone=p.GetProperty("phone").GetString()!;
                        history[phone]=p.GetProperty("result").GetString() switch{
                            "requested"=>"已向关联手机请求本会话历史","returned"=>"已处理手机本次返回的历史",
                            "anchor"=>"收到或发出首条文字后，可按此会话补取历史","timeout"=>"手机尚未返回历史，可稍后重试",_=>"历史请求未完成"};
                        PrivateStateChanged?.Invoke();
                    }else if(state=="private-read"){
                        if(p.GetProperty("id").GetString() is {} readId && reads.TryGetValue(readId,out var ack))ack.TrySetResult(true);
                    }else if(state is "private-sent" or "private-command-error"){
                        if(p.TryGetProperty("id",out var token) && token.GetString() is {} id){
                            if(reads.TryGetValue(id,out var receipt))receipt.TrySetResult(false);
                            else if(sends.TryGetValue(id,out var pending)){
                                if(state=="private-sent")pending.TrySetResult(true);
                                else pending.TrySetException(Dispatched(p)?new IOException("发送结果未确认，请核对会话记录。"):
                                    new SendNotDeliveredException("消息未发出，可直接重新发送。"));
                            }
                        }
                    }else throw new InvalidDataException();
                    continue;
                }
                if(state=="group-speech"){
                    if(isPrivate || GroupInbox || State!="online")continue;
                    var p=packet.RootElement;
                    string jid=p.GetProperty("jid").GetString()!;
                    if(!AllowsWatch(scope,jid))continue;
                    var store=CrmStore.Current;
                    var pin=store.CurrentWatch(jid,p.GetProperty("token").GetString()!,owner);
                    if(pin!=null){
                        var source=p.GetProperty("id").GetString()!;
                        var author=ReadMember(p);
                        var body=p.GetProperty("body").GetString()!;
                        var at=DateTimeOffset.FromUnixTimeSeconds(p.GetProperty("at").GetInt64());
                        await Task.Run(()=>store.ReceiveGroupSpeech(pin,source,author,body,at),stop.Token);
                    }
                    continue;
                }
                if(GroupInbox && state is ("group-text" or "group-send-error")){
                    await AcceptGroupPacket(state,packet.RootElement);
                    continue;
                }
                if(state=="directory" && !isPrivate && scope.Mode!="off" && State=="online"){
                    await AcceptDirectoryAsync(packet.RootElement,scope);
                    scope=DirectoryScope();

                    continue;
                }
                if(state is "roster" or "member-event" or "member-error" or "member-unavailable"){
                    if(isPrivate || State!="online")throw new InvalidDataException();
                    var jid=packet.RootElement.GetProperty("jid").GetString()!;
                    var token=packet.RootElement.GetProperty("token").GetString()!;
                    if(!AllowsWatch(scope,jid))continue;
                    var pin=CrmStore.Current.CurrentWatch(jid,token,owner);
                    if(pin!=null)await AcceptMembersAsync(state,packet.RootElement,pin);
                    continue;
                }
                if(state=="online"){
                    connectionId=packet.RootElement.GetProperty("connectionId").GetString();
                    if(!Guid.TryParseExact(connectionId,"D",out _))throw new InvalidDataException("无效的设备连接标识。");
                }
                if(state=="online")DirectoryStatus=scope.Mode switch{"all"=>"正在同步已加入的群","single"=>"正在查找指定群",_=>"请在「群同步设置」选择同步范围"};
                if(!isPrivate && state=="online"){
                    groupHealth.Clear();Update("online");
                    continue;
                }
                if(isPrivate && state=="online"){
                    Update("online");
                    await Command(new {action="media-setting",enabled=CrmStore.Current.ReceiveMediaEnabled(owner)});
                    await ApplyChatSyncSettings(automatic:true);
                    var installed=peers!.Select(p=>p.phone).ToHashSet(StringComparer.Ordinal);
                    foreach(var phone in CrmStore.Current.PrivatePeers(owner).Where(p=>!installed.Contains(p)))
                        await Command(new {action="add",phone,anchor=CrmStore.Current.PrivateAnchor(owner,phone)});
                    // Receipts queued while offline are retried now that WhatsApp is reachable again. The flush
                    // runs off this read loop, which is also the only loop that can deliver its acknowledgement.
                    var scoped=CrmStore.Current.PrivatePeers(owner).ToHashSet(StringComparer.Ordinal);
                    _=FlushPendingReads(scoped);
                    continue;
                }
                if(state=="qr"){
                    var png=packet.RootElement.GetProperty("image").GetBytesFromBase64();
                    if(png.Length is <8 or >100000 || !png.AsSpan(0,8).SequenceEqual(new byte[]{137,80,78,71,13,10,26,10}))
                        throw new InvalidDataException();
                    Update("qr",png);
                }else if(state is "paired" or "connecting" or "online" or "revoked" or "session-error" or "replaced" or "reconnecting" or "failed" or "offline" or "store-error")Update(state);
                else throw new InvalidDataException();
            }
            if(State is "paired" or "online" or "starting" or "connecting" or "reconnecting")Update("interrupted");
            else if(State=="qr")Update("offline");
        }
        catch(OperationCanceledException) when(stop.IsCancellationRequested){Update("idle");}
        catch(IOException) when(started && child.HasExited){Update("interrupted");}
        catch(CryptographicException){Update("store-error");}
        catch(Exception){Update("failed");}
        finally
        {
            commandPipe=null;
            foreach(var pending in portraits.Values)pending.Result.TrySetResult(null);
            foreach(var send in sends.Values)send.TrySetException(new IOException("连接已断开，请核对发送结果。"));
            foreach(var receipt in reads.Values)receipt.TrySetResult(false);
            try{
                if(started && !child.HasExited){
                    try{child.StandardInput.Close();}catch(IOException) when(child.HasExited){}
                    using var grace=new CancellationTokenSource(TimeSpan.FromSeconds(2));
                    try{await child.WaitForExitAsync(grace.Token);}
                    catch(OperationCanceledException){if(!child.HasExited){child.Kill(true);await child.WaitForExitAsync();}}
                }
            }finally{writerLock?.Dispose();}
        }
    }
}

// The bridge has not handed the message to WhatsApp, so a resend cannot duplicate it.
internal sealed class SendNotDeliveredException(string message):IOException(message);

// WhatsApp may have accepted the message. MessageKey is the id the device will echo back if it was delivered.
internal sealed class SendUnconfirmedException(string messageKey,Exception inner):IOException("发送结果未确认。",inner)
{
    internal string MessageKey {get;}=messageKey;
}

internal sealed partial class WsDeviceSession
{
    // Bridges older than 1.0.11 omit the flag; treat their failures as possibly delivered.
    private static bool Dispatched(JsonElement packet)=>!packet.TryGetProperty("dispatched",out var flag) || flag.ValueKind!=JsonValueKind.False;
}
