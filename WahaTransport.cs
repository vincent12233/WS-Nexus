using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace WSNexus;

// WAHA settings live in the encrypted workspace database. The API key is never written to logs,
// documents or the audit trail; the desk only reports whether an endpoint is configured.
internal sealed record WahaSettings(string Url,string Key,string Session)
{
    private const string Prefix="bridge.waha/";
    private static readonly Regex SessionName=new(@"\A[A-Za-z0-9._-]{1,64}\z",RegexOptions.CultureInvariant);
    internal static WahaSettings? Read(string account)
    {
        string raw;
        try{raw=CrmStore.Current.Preference(Prefix+account,"");}
        catch(Exception){return null;}
        if(raw.Length==0)return null;
        try
        {
            using var doc=JsonDocument.Parse(raw);
            var root=doc.RootElement;
            string url=root.TryGetProperty("url",out var u)?u.GetString()??"":"";
            string key=root.TryGetProperty("key",out var k)?k.GetString()??"":"";
            string session=root.TryGetProperty("session",out var s)?s.GetString()??"":"";
            return TryCreate(url,key,session,out var settings)?settings:null;
        }
        catch(JsonException){return null;}
    }
    internal static bool TryCreate(string url,string key,string session,out WahaSettings settings)
    {
        settings=null!;
        if(!TryNormalize(url,out var normalized) || key.Length>256 || key.Any(char.IsControl))return false;
        if(session.Length==0)session="wsnexus";
        if(!SessionName.IsMatch(session))return false;
        settings=new(normalized,key,session);
        return true;
    }
    internal void Save(string account)=>CrmStore.Current.SavePreference(Prefix+account,
        JsonSerializer.Serialize(new{url=Url,key=Key,session=Session}));
    // The endpoint must be an absolute http(s) address with no embedded credentials or query string,
    // so a pasted "user:pass@host" or a tracking link is rejected instead of sending the key somewhere odd.
    internal static bool TryNormalize(string raw,out string url)
    {
        url="";
        if(!Uri.TryCreate(raw.Trim(),UriKind.Absolute,out var uri) || uri.Scheme is not ("http" or "https") ||
            uri.Host.Length==0 || uri.UserInfo.Length>0 || uri.Query.Length>0 || uri.Fragment.Length>0 ||
            raw.Trim().Length>300)return false;
        url=(uri.GetLeftPart(UriPartial.Path)).TrimEnd('/');
        return url.Length>0;
    }
    internal string ChatId(string phone)=>phone.TrimStart('+')+"@c.us";
}

internal class WahaHttpException(int status,string message):Exception(message)
{
    internal int Status {get;}=status;
}

internal sealed class WahaRefusedException(int status):WahaHttpException(status,
    status==401?"WAHA 拒绝了此请求，请检查 API Key。":"WAHA 拒绝访问此会话，请检查接入设置。");

// Thin REST client for the WAHA endpoints the desk uses. It never follows redirects, so the API key
// cannot be forwarded to another host by a misconfigured server.
internal sealed class WahaClient : IDisposable
{
    private readonly HttpClient http;
    private readonly WahaSettings settings;
    internal WahaClient(WahaSettings settings,HttpMessageHandler? handler=null)
    {
        this.settings=settings;
        http=new HttpClient(handler??new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false}){
            BaseAddress=new Uri(settings.Url+"/"),Timeout=TimeSpan.FromSeconds(20)};
        if(settings.Key.Length>0)http.DefaultRequestHeaders.TryAddWithoutValidation("X-Api-Key",settings.Key);
    }
    private async Task<(int Status,string Body)> Send(HttpMethod method,string path,object? body,string accept,CancellationToken token)
    {
        using var request=new HttpRequestMessage(method,path);
        if(body!=null)request.Content=new StringContent(JsonSerializer.Serialize(body),Encoding.UTF8,"application/json");
        request.Headers.TryAddWithoutValidation("Accept",accept);
        using var response=await http.SendAsync(request,HttpCompletionOption.ResponseContentRead,token);
        string text=await response.Content.ReadAsStringAsync(token);
        int status=(int)response.StatusCode;
        if(status is 401 or 403)throw new WahaRefusedException(status);
        return (status,text);
    }
    private static JsonElement Root(string body)
    {
        using var doc=JsonDocument.Parse(body.Length==0?"{}":body);
        return doc.RootElement.Clone();
    }
    internal async Task<(string Status,string Me)> Session(CancellationToken token)
    {
        var (status,body)=await Send(HttpMethod.Get,"api/sessions/"+Uri.EscapeDataString(settings.Session),null,"application/json",token);
        if(status>=400)throw new WahaHttpException(status,status==404?"WAHA 中没有这个会话，请检查会话名称。":"读取 WAHA 会话状态失败。");
        var root=Root(body);
        JsonElement session=root;
        if(root.ValueKind==JsonValueKind.Array){
            var match=root.EnumerateArray().FirstOrDefault(x=>x.TryGetProperty("name",out var n) &&
                string.Equals(n.GetString(),settings.Session,StringComparison.Ordinal));
            if(match.ValueKind!=JsonValueKind.Object)
                throw new WahaHttpException(404,"WAHA 中没有这个会话，请检查会话名称。");
            session=match;
        }
        string state=session.TryGetProperty("status",out var s)?s.GetString()??"":"" ;
        string me="";
        if(session.TryGetProperty("me",out var person) && person.ValueKind==JsonValueKind.Object)
            me=person.TryGetProperty("id",out var id)?id.GetString()??"":"";
        return (state.ToUpperInvariant(),me);
    }
    internal async Task StartSession(CancellationToken token)
    {
        var (status,_)=await Send(HttpMethod.Post,"api/sessions/start",new{name=settings.Session},"application/json",token);
        if(status>=400)throw new WahaHttpException(status,"WAHA 未能启动此会话。");
    }
    internal async Task StopSession(CancellationToken token)
    {
        using var cancel=new CancellationTokenSource(TimeSpan.FromSeconds(5));
        try{await Send(HttpMethod.Post,"api/sessions/"+Uri.EscapeDataString(settings.Session)+"/stop",null,"application/json",cancel.Token);}
        catch(Exception){/* A stopped or unreachable server has nothing left to stop. */}
    }
    internal async Task<byte[]?> Qr(CancellationToken token)
    {
        var (status,body)=await Send(HttpMethod.Get,"api/"+Uri.EscapeDataString(settings.Session)+"/auth/qr?format=base64",null,"application/json",token);
        if(status>=400)return null;
        // Older builds answer with the PNG itself; newer ones wrap base64 in JSON.
        if(body.TrimStart().StartsWith("{",StringComparison.Ordinal)){
            var root=Root(body);
            string data=root.TryGetProperty("data",out var d)?d.GetString()??"":"";
            int comma=data.IndexOf(',');
            if(comma>=0 && data.StartsWith("data:",StringComparison.Ordinal))data=data[(comma+1)..];
            try{return Convert.FromBase64String(data);}catch(FormatException){return null;}
        }
        try
        {
            var bytes=Convert.FromBase64String(body.Trim());
            return bytes.Length>=8 && bytes.AsSpan(0,8).SequenceEqual(new byte[]{137,80,78,71,13,10,26,10})?bytes:null;
        }
        catch(FormatException){return null;}
    }
    internal sealed record ChatRow(string Id,string Name,long At);
    internal async Task<ChatRow[]> Chats(CancellationToken token)
    {
        var (status,body)=await Send(HttpMethod.Get,"api/"+Uri.EscapeDataString(settings.Session)+"/chats",null,"application/json",token);
        if(status>=400)throw new WahaHttpException(status,"读取 WAHA 会话目录失败。");
        var root=Root(body);
        if(root.ValueKind!=JsonValueKind.Array)throw new WahaHttpException(status,"WAHA 会话目录格式无效。");
        var rows=new List<ChatRow>();
        foreach(var node in root.EnumerateArray())
        {
            string? id=node.TryGetProperty("id",out var i)?i.GetString():null;
            if(id==null)continue;
            string name=node.TryGetProperty("name",out var n)?n.GetString()??"":"";
            long at=node.TryGetProperty("timestamp",out var t)?Seconds(t):0;
            rows.Add(new(id,name,at));
        }
        return rows.ToArray();
    }
    internal string MessagesPath(string chatId,int limit)=>
        "api/"+Uri.EscapeDataString(settings.Session)+"/chats/"+Uri.EscapeDataString(chatId)+"/messages?limit="+limit+"&downloadMedia=false";
    internal async Task<(int Status,string Body)> RawMessages(string chatId,int limit,CancellationToken token)=>
        await Send(HttpMethod.Get,MessagesPath(chatId,limit),null,"application/json",token);
    internal async Task<(int Status,string? Id)> SendText(string chatId,string text,CancellationToken token)
    {
        var (status,body)=await Send(HttpMethod.Post,"api/sendText",new{session=settings.Session,chatId,text},"application/json",token);
        string? id=null;
        if(status<400 && body.Length>0){
            try{var root=Root(body);id=root.TryGetProperty("id",out var value)?value.GetString():null;}
            catch(JsonException){/* An empty acknowledgement is still a successful send. */}
        }
        return (status,id);
    }
    internal async Task<int> SendSeen(string chatId,string[] messageIds,CancellationToken token)=>
        (await Send(HttpMethod.Post,"api/sendSeen",new{session=settings.Session,chatId,messageIds},"application/json",token)).Status;
    internal async Task<int> SendFile(string chatId,string mime,string name,byte[] bytes,CancellationToken token)=>
        (await Send(HttpMethod.Post,"api/sendFile",new{session=settings.Session,chatId,
            file=new{mimetype=mime,filename=name,data=Convert.ToBase64String(bytes)}},"application/json",token)).Status;
    internal static long Seconds(JsonElement value)
    {
        if(value.ValueKind==JsonValueKind.Number && value.TryGetDouble(out var number))
            return number>1e12?(long)(number/1000):number>0?(long)number:0;
        if(value.ValueKind==JsonValueKind.String && DateTimeOffset.TryParse(value.GetString(),out var parsed))
            return parsed.ToUnixTimeSeconds();
        return 0;
    }
    public void Dispose()=>http.Dispose();
}

// WhatsApp through WAHA. The desk keeps the same stored rows, unread state and read receipts; this
// transport only maps WAHA's REST answers and message list into the events the device bridge emits.
// Polling covers text sessions; attachments are sent but incoming media is not downloaded yet.
internal sealed class WahaTransport(string account) : IBridgeTransport
{
    private readonly object gate=new();
    private readonly SemaphoreSlim readGate=new(1,1);
    private readonly Dictionary<string,string> history=new(StringComparer.Ordinal);
    private readonly List<(string Phone,string Body,long At)> localSends=new();
    private CancellationTokenSource? lifetime;
    private Task? running;
    private string state=WahaSettings.Read(account)==null?"unconfigured":"idle";
    private byte[]? image;
    private string directorySize="";
    private long storedTexts;
    private string syncStatus="";
    private bool claimed;
    private bool synced;
    private int pollCursor;

    public string Account=>account;
    public BridgeKind Kind=>BridgeKind.Waha;
    public string State{get{lock(gate)return state;}}
    public bool Busy{get{lock(gate)return lifetime!=null;}}
    public byte[]? Image{get{lock(gate)return image;}}
    public string DirectoryCounts=>directorySize.Length==0?"":$"WAHA 会话 {directorySize} · 已存文字 {storedTexts}";
    public string ArchiveStatus=>"";
    public string ChatSyncStatus=>syncStatus;
    // A configured endpoint counts as a saved session: the QR is fetched from WAHA when it is needed.
    public bool HasSavedSession()=>WahaSettings.Read(account)!=null;
    public string History(string phone)=>history.GetValueOrDefault(phone,"等待 WAHA 提供此会话的消息");

    private WahaSettings? Required()=>WahaSettings.Read(account);
    private static long Now=>DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    private void SetState(string next,byte[]? code=null)
    {
        bool changed;
        lock(gate){changed=state!=next || !ReferenceEquals(image,code);state=next;image=code;}
        if(changed){
            WsDeviceSession.NotifyPrivateState();
            if(next!="online")WsDeviceSession.NotifyPrivateData(account,"");
        }
    }
    private bool MayConnect()=>CrmQaWorkspace.Required || !CrmStore.DemoMode;

    public void Start()
    {
        if(Busy)return;
        var settings=Required();
        if(settings==null){SetState("unconfigured");return;}
        if(!MayConnect()){SetState("restricted");return;}
        CrmStore.Current.SavePreference("ws.paused/"+account,"0");
        var stop=new CancellationTokenSource();
        lock(gate){lifetime=stop;claimed=false;synced=false;}
        running=RunAsync(settings,stop);
    }
    public void Pause()
    {
        try{CrmStore.Current.SavePreference("ws.paused/"+account,"1");}catch(Exception){/* The workspace may be switching. */}
        Stop();
    }
    public void Stop()=>lifetime?.Cancel();

    private async Task RunAsync(WahaSettings settings,CancellationTokenSource stop)
    {
        var token=stop.Token;
        string workspace=CrmStore.Current.RuntimeIdentity;
        using var client=new WahaClient(settings);
        int delay=2;
        try
        {
            while(!token.IsCancellationRequested)
            {
                if(workspace!=CrmStore.Current.RuntimeIdentity){SetState("restricted");break;}
                bool online=false;
                try{online=await Step(client,settings,token);delay=2;}
                catch(OperationCanceledException) when(token.IsCancellationRequested){break;}
                catch(WahaRefusedException ex){syncStatus=ex.Message;SetState("unauthorized");delay=15;}
                catch(WahaHttpException ex){syncStatus=ex.Message;SetState(State=="online"?"reconnecting":"failed");delay=Math.Min(delay*2,30);}
                catch(HttpRequestException){SetState(State=="online"?"reconnecting":"failed");delay=Math.Min(delay*2,30);}
                catch(WahaHaltedException){break;}
                catch(Exception){SetState("failed");delay=Math.Min(delay*2,30);}
                await Task.Delay(TimeSpan.FromSeconds(online?2:Math.Max(2,delay)),token);
            }
        }
        catch(OperationCanceledException) when(token.IsCancellationRequested){}
        finally
        {
            lock(gate){lifetime=null;running=null;}
            SetState("idle");
        }
    }
    private sealed class WahaHaltedException:Exception;

    private async Task<bool> Step(WahaClient client,WahaSettings settings,CancellationToken token)
    {
        var (status,me)=await client.Session(token);
        switch(status)
        {
            case "WORKING":
                if(!claimed)Claim(me);
                if(!synced && CrmStore.Current.AccountHistory(account)){
                    await SyncChats(client,settings,token);
                    synced=true;
                }
                SetState("online");
                await Poll(client,settings,token);
                return true;
            case "SCAN_QR_CODE":
            {
                var png=await client.Qr(token);
                if(png!=null)SetState("qr",png);
                else SetState("connecting");
                return false;
            }
            case "STARTING":SetState("connecting");return false;
            case "STOPPED":await client.StartSession(token);SetState("starting");return false;
            case "FAILED":SetState("failed");return false;
            default:SetState("connecting");return false;
        }
    }
    private void Claim(string me)
    {
        string digits=new string(me.TakeWhile(char.IsDigit).ToArray());
        if(digits.Length is <7 or >15){SetState("identity-unknown");throw new WahaHaltedException();}
        string fingerprint=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("waha/"+digits))).ToLowerInvariant();
        if(!CrmStore.Current.ClaimInboxIdentity(account,fingerprint)){
            SetState("identity-conflict");
            throw new WahaHaltedException();
        }
        claimed=true;
    }
    private static string? ChatIdToPhone(string? id)
    {
        if(id is null)return null;
        int at=id.IndexOf('@');
        if(at<=0)return null;
        string domain=id[(at+1)..];
        if(domain is not ("c.us" or "s.whatsapp.net"))return null;
        string digits=id[..at].TrimStart('+');
        if(digits.Length is <7 or >15 || !digits.All(char.IsAsciiDigit))return null;
        return "+"+digits;
    }
    private async Task SyncChats(WahaClient client,WahaSettings settings,CancellationToken token)
    {
        var chats=await client.Chats(token);
        var people=new List<CrmStore.RemoteThread>();
        foreach(var chat in chats){
            var phone=ChatIdToPhone(chat.Id);
            if(phone==null)continue;
            people.Add(new(phone,chat.Name,chat.At));
            if(people.Count>=100)break;
        }
        await Task.Run(()=>CrmStore.Current.AcceptPrivateHistory(account,people.ToArray(),[]),token);
        RefreshCounts();
        syncStatus=$"已同步 {people.Count} 个会话 · {DateTime.Now:HH:mm}";
        WsDeviceSession.NotifyPrivateData(account,"");
    }
    private void RefreshCounts()
    {
        try{
            var counts=CrmStore.Current.PrivateSyncCounts(account);
            directorySize=counts[0];storedTexts=long.Parse(counts[1]);
        }catch(Exception){/* The workspace may be switching. */}
    }
    private async Task Poll(WahaClient client,WahaSettings settings,CancellationToken token)
    {
        var peers=CrmStore.Current.PrivatePeers(account);
        if(peers.Length==0)return;
        int take=Math.Min(10,peers.Length);
        for(int i=0;i<take;i++){
            string phone=peers[(pollCursor+i)%peers.Length];
            var (status,body)=await client.RawMessages(settings.ChatId(phone),20,token);
            if(status>=400)continue;
            var rows=ParseMessages(body);
            int added=await Ingest(phone,rows,true);
            if(added>0){RefreshCounts();WsDeviceSession.NotifyPrivateData(account,phone);}
        }
        pollCursor=(pollCursor+take)%peers.Length;
    }
    private sealed record WireMessage(string Id,string Body,bool FromMe,long At);
    private static WireMessage? Parse(JsonElement node,string phone)
    {
        string? key=MessageKey(node);
        if(key==null)return null;
        string? type=node.TryGetProperty("type",out var t)?t.GetString():null;
        string body=node.TryGetProperty("body",out var b)?b.GetString()??"":"";
        if(body.Length==0 || (type!=null && type!="chat"))return null;
        bool fromMe=node.TryGetProperty("fromMe",out var f) && f.ValueKind==JsonValueKind.True;
        if(!node.TryGetProperty("fromMe",out _) && key.StartsWith("true_",StringComparison.Ordinal))fromMe=true;
        long at=node.TryGetProperty("timestamp",out var stamp)?WahaClient.Seconds(stamp):0;
        if(at==0)at=Now;
        return new(key,body,fromMe,at);
    }
    private static string? MessageKey(JsonElement node)
    {
        if(node.TryGetProperty("id",out var id)){
            if(id.ValueKind==JsonValueKind.String)return Key(id.GetString());
            if(id.ValueKind==JsonValueKind.Object){
                if(id.TryGetProperty("id",out var inner) && inner.ValueKind==JsonValueKind.String)return Key(inner.GetString());
                if(id.TryGetProperty("_serialized",out var serial) && serial.ValueKind==JsonValueKind.String)return Key(serial.GetString());
            }
        }
        if(node.TryGetProperty("_data",out var data) && data.ValueKind==JsonValueKind.Object &&
            data.TryGetProperty("id",out var raw) && raw.ValueKind==JsonValueKind.Object &&
            raw.TryGetProperty("id",out var rid) && rid.ValueKind==JsonValueKind.String)
            return Key(rid.GetString());
        return null;
    }
    private static string? Key(string? value)
    {
        if(string.IsNullOrWhiteSpace(value))return null;
        return value.Length<=160?value:Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    }
    private static WireMessage[] ParseMessages(string body)
    {
        if(body.Trim().Length==0)return [];
        try{
            using var doc=JsonDocument.Parse(body);
            if(doc.RootElement.ValueKind!=JsonValueKind.Array)return [];
            var rows=new List<WireMessage>();
            foreach(var node in doc.RootElement.EnumerateArray()){
                var row=Parse(node,"");
                if(row!=null)rows.Add(row);
            }
            return rows.ToArray();
        }catch(JsonException){return [];}
    }
    private async Task<int> Ingest(string phone,IReadOnlyList<WireMessage> rows,bool notify)
    {
        int added=0;
        foreach(var row in rows)
        {
            if(row.FromMe && IsLocalEcho(phone,row.Body,row.At))continue;
            try{
                added+=await Task.Run(()=>CrmStore.Current.AcceptPrivateText(account,phone,row.Id,row.Body,row.FromMe,row.At,notify && !row.FromMe));
            }
            catch(InvalidOperationException){/* The chat is outside this account's scope. */}
            catch(InvalidDataException){/* A malformed row is skipped instead of stopping the poll. */}
            catch(Microsoft.Data.Sqlite.SqliteException ex) when(ex.SqliteErrorCode is 5 or 6){/* A writer holds the lock; the next poll retries. */}
        }
        return added;
    }
    private bool IsLocalEcho(string phone,string body,long at)
    {
        lock(gate){
            localSends.RemoveAll(x=>at-x.At>600 || x.At-at>600);
            return localSends.Any(x=>x.Phone==phone && x.Body==body && Math.Abs(x.At-at)<=180);
        }
    }

    public async Task AddPeer(string phone)
    {
        CrmStore.Current.AllowPrivatePeer(account,phone);
        if(State=="online")await RequestHistory(phone);
    }
    public async Task SetDiscovery(bool enabled)
    {
        CrmStore.Current.SetAutoPrivate(account,enabled);
        if(enabled && State=="online")await SyncDirectory();
    }
    public async Task SyncDirectory()
    {
        CrmStore.Current.EnableAccountHistory(account);
        var settings=Required();
        if(settings==null){SetState("unconfigured");return;}
        if(State!="online"){Start();return;}
        try{
            using var client=new WahaClient(settings);
            await SyncChats(client,settings,CancellationToken.None);
            synced=true;
        }catch(WahaRefusedException ex){syncStatus=ex.Message;SetState("unauthorized");}
        catch(Exception ex) when(ex is WahaHttpException or HttpRequestException or TaskCanceledException){
            syncStatus="会话目录暂未同步，新消息仍会继续接收。";
        }
        WsDeviceSession.NotifyPrivateState();
    }
    public async Task RequestHistory(string phone)
    {
        CrmStore.Current.CheckPrivatePeer(account,phone);
        var settings=Required()??throw new InvalidOperationException("请先配置 WAHA 接入地址。");
        try{
            using var client=new WahaClient(settings);
            var (status,body)=await client.RawMessages(settings.ChatId(phone),100,CancellationToken.None);
            if(status>=400){history[phone]="WAHA 未返回此会话的历史。";return;}
            int added=await Ingest(phone,ParseMessages(body),false);
            history[phone]="已从 WAHA 读取最近 "+Math.Max(added,0)+" 条文字";
            if(added>0){RefreshCounts();WsDeviceSession.NotifyPrivateData(account,phone);}
        }catch(Exception ex) when(ex is WahaHttpException or HttpRequestException or TaskCanceledException){
            history[phone]="历史请求未完成，可稍后重试";
        }
        WsDeviceSession.NotifyPrivateState();
    }
    private static bool BlocksChinese(string text)=>CrmStore.ContainsHan(text);
    public async Task SendText(string phone,string body,string? id=null)
    {
        if(body.Length is 0 or >16000 || string.IsNullOrWhiteSpace(body))throw new ArgumentException("请输入 1 至 16000 个字符。");
        CrmStore.Current.CheckPrivatePeer(account,phone);
        if(CrmStore.Current.BlocksChinese(account) && BlocksChinese(body))
            throw new ArgumentException("当前助理禁止发送中文，请先修改消息正文或文件名。");
        id??=WsDeviceSession.NewTextId();
        var settings=Required()??throw new SendNotDeliveredException("WAHA 尚未配置接入地址，消息未发出。");
        int status;
        try{
            using var client=new WahaClient(settings);
            (status,_)=await client.SendText(settings.ChatId(phone),body,CancellationToken.None);
        }catch(Exception ex) when(ex is HttpRequestException or TaskCanceledException){
            // The request may have reached WAHA; the desk must not claim it failed outright.
            throw new SendUnconfirmedException(id,ex);
        }catch(WahaRefusedException ex){
            throw new SendNotDeliveredException(ex.Message);
        }
        if(status>=400)throw new SendNotDeliveredException("WAHA 拒绝发送，消息未发出。");
        await Task.Run(()=>CrmStore.Current.AcceptPrivateText(account,phone,id,body,true,Now));
        lock(gate)localSends.Add((phone,body,Now));
        WsDeviceSession.NotifyPrivateData(account,phone);
    }
    public async Task MarkRead(string phone,string[] ids)
    {
        var valid=ids.Where(id=>id.Length is >0 and <=160).Distinct().ToArray();
        if(valid.Length>0){
            try{CrmStore.Current.AddPendingReads(account,phone,valid);}
            catch(Microsoft.Data.Sqlite.SqliteException){/* Already queued by the store commit that cleared the unread rows. */}
            catch(InvalidOperationException){/* The workspace changed; the queued receipt stays in its own database. */}
        }
        await FlushRead(phone);
    }
    private long readRetryAt;
    public Task RetryReads(string phone)
    {
        long now=Environment.TickCount64;
        if(now-readRetryAt<5000)return Task.CompletedTask;
        readRetryAt=now;
        return FlushRead(phone);
    }
    private async Task FlushRead(string phone)
    {
        if(phone.Length==0)return;
        var settings=Required();
        if(settings==null)return;
        await readGate.WaitAsync();
        try{
            using var client=new WahaClient(settings);
            await CrmStore.DrainReadQueue(
                ()=>CrmStore.Current.PendingReads(account,phone),
                async batch=>{
                    try{return await client.SendSeen(settings.ChatId(phone),batch,CancellationToken.None)<400;}
                    catch(Exception){return false;}
                },
                batch=>CrmStore.Current.DropPendingReads(account,phone,batch),
                ()=>State=="online");
        }catch(Microsoft.Data.Sqlite.SqliteException){/* The queue stays in the local database for the next attempt. */}
        catch(InvalidOperationException){/* The workspace changed while receipts were being drained. */}
        finally{readGate.Release();}
    }
    public async Task SetMediaEnabled(bool enabled)
    {
        CrmStore.Current.SetReceiveMedia(account,enabled);
        if(enabled)syncStatus="WAHA 接入当前只收录文字，附件不会自动下载。";
        WsDeviceSession.NotifyPrivateState();
    }
    public async Task SendMedia(string phone,string kind,string name,string mime,byte[] bytes)
    {
        if(State!="online" || bytes.Length is <1 or >CrmStore.MediaLimit)throw new InvalidOperationException("无法发送附件，请检查连接和文件大小。");
        CrmStore.Current.CheckPrivatePeer(account,phone);
        if(kind=="document" && CrmStore.Current.BlocksChinese(account) && BlocksChinese(name))
            throw new ArgumentException("当前助理禁止发送中文，请先修改消息正文或文件名。");
        var settings=Required()??throw new SendNotDeliveredException("WAHA 尚未配置接入地址，附件未发出。");
        string id=Guid.NewGuid().ToString("N").ToUpperInvariant();
        int status;
        try{
            using var client=new WahaClient(settings);
            status=await client.SendFile(settings.ChatId(phone),mime,name,bytes,CancellationToken.None);
        }catch(Exception ex) when(ex is HttpRequestException or TaskCanceledException){
            throw new SendUnconfirmedException(id,ex);
        }catch(WahaRefusedException ex){
            throw new SendNotDeliveredException(ex.Message);
        }
        if(status>=400)throw new SendNotDeliveredException("WAHA 拒绝发送附件，文件未发出。");
        await Task.Run(()=>CrmStore.Current.StorePrivateMedia(account,phone,id,true,Now,kind,name,mime,bytes,localSend:true));
        RefreshCounts();
        WsDeviceSession.NotifyPrivateData(account,phone);
    }
}
