using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace WSNexus;

// A loopback-only WAHA subset. The check runs the real adapter against these responses, so the REST
// mapping, the stored rows and the delivery states are exercised without a WhatsApp account or a
// running WAHA service. Nothing leaves 127.0.0.1.
internal sealed class FakeWahaServer : IDisposable
{
    private readonly TcpListener listener;
    private readonly CancellationTokenSource stop=new();
    private readonly Task loop;
    private readonly object gate=new();
    private readonly List<(string Method,string Path,string Key,string Body)> log=new();
    internal string Status="WORKING";
    internal string Me="12025550121@c.us";
    internal string ChatsBody="[]";
    internal string MessagesBody="[]";
    internal string? RequiredKey;
    internal string Url{get;}
    internal FakeWahaServer()
    {
        listener=new TcpListener(IPAddress.Loopback,0);
        listener.Start();
        Url="http://127.0.0.1:"+((IPEndPoint)listener.LocalEndpoint).Port;
        loop=Task.Run(AcceptLoop);
    }
    internal bool Hit(string method,string pathPart)=>Snapshot().Any(r=>r.Method==method && r.Path.Contains(pathPart,StringComparison.Ordinal));
    internal bool HitExact(string method,string path)=>Snapshot().Any(r=>r.Method==method && r.Path==path);
    internal string? LastBody(string method,string pathPart)=>Snapshot().LastOrDefault(r=>r.Method==method && r.Path.Contains(pathPart,StringComparison.Ordinal)).Body;
    internal string? LastKey(string method,string pathPart)=>Snapshot().LastOrDefault(r=>r.Method==method && r.Path.Contains(pathPart,StringComparison.Ordinal)).Key;
    internal int Count(string method,string pathPart)=>Snapshot().Count(r=>r.Method==method && r.Path.Contains(pathPart,StringComparison.Ordinal));
    private (string Method,string Path,string Key,string Body)[] Snapshot(){lock(gate)return log.ToArray();}
    private async Task AcceptLoop()
    {
        while(!stop.IsCancellationRequested)
        {
            TcpClient client;
            try{client=await listener.AcceptTcpClientAsync(stop.Token);}
            catch(OperationCanceledException){break;}
            catch(ObjectDisposedException){break;}
            catch(SocketException){break;}
            _=Task.Run(()=>Handle(client));
        }
    }
    private async Task Handle(TcpClient client)
    {
        using(client)
        {
            try
            {
                using var stream=client.GetStream();
                var head=new List<byte>();
                var buffer=new byte[4096];
                int headerEnd=-1;
                while(headerEnd<0)
                {
                    int read=await stream.ReadAsync(buffer,stop.Token);
                    if(read<=0)return;
                    head.AddRange(buffer.Take(read));
                    headerEnd=IndexOf(head,"\r\n\r\n");
                    if(head.Count>131072)return;
                }
                string header=Encoding.ASCII.GetString(head.ToArray(),0,headerEnd);
                var lines=header.Split("\r\n");
                var requestLine=lines[0].Split(' ');
                if(requestLine.Length<2)return;
                string method=requestLine[0],path=requestLine[1];
                string key="";
                int length=0;
                foreach(var line in lines.Skip(1))
                {
                    int colon=line.IndexOf(':');
                    if(colon<=0)continue;
                    string name=line[..colon].Trim(),value=line[(colon+1)..].Trim();
                    if(name.Equals("X-Api-Key",StringComparison.OrdinalIgnoreCase))key=value;
                    if(name.Equals("Content-Length",StringComparison.OrdinalIgnoreCase))int.TryParse(value,out length);
                }
                var body=new List<byte>(head.Skip(headerEnd+4));
                while(body.Count<length)
                {
                    int read=await stream.ReadAsync(buffer,stop.Token);
                    if(read<=0)break;
                    body.AddRange(buffer.Take(read));
                }
                string text=Encoding.UTF8.GetString(body.Take(length).ToArray());
                lock(gate)log.Add((method,path,key,text));
                bool denied=RequiredKey!=null && key!=RequiredKey;
                bool found=TryRoute(method,path,text,out string response);
                await Write(stream,denied?401:found?200:404,denied?"{\"error\":\"unauthorized\"}":found?response:"{}");
            }
            catch(Exception){/* A closed test connection is not a failure. */}
        }
    }
    private bool TryRoute(string method,string path,string body,out string response)
    {
        const string session="wsnexus-test";
        response="";
        if(method=="GET" && path=="/api/sessions/"+session){
            response=JsonSerializer.Serialize(new{name=session,status=Status,me=new{id=Me}});
            return true;
        }
        if(method=="POST" && path=="/api/sessions/start"){response="{\"name\":\""+session+"\"}";return true;}
        if(method=="POST" && path=="/api/sessions/"+session+"/stop"){response="{}";return true;}
        if(method=="GET" && path=="/api/"+session+"/chats"){response=ChatsBody;return true;}
        if(method=="GET" && path.Contains("/chats/",StringComparison.Ordinal) && path.Contains("/messages",StringComparison.Ordinal)){
            response=MessagesBody;return true;
        }
        if(method=="POST" && path=="/api/sendText"){response="{\"id\":\"sent-1\"}";return true;}
        if(method=="POST" && path=="/api/sendSeen"){response="{}";return true;}
        if(method=="POST" && path=="/api/sendFile"){response="{\"id\":\"file-1\"}";return true;}
        if(method=="GET" && path.Contains("/auth/qr",StringComparison.Ordinal)){response="{\"data\":\"\"}";return true;}
        return false;
    }
    private static int IndexOf(List<byte> bytes,string needle)
    {
        var pattern=Encoding.ASCII.GetBytes(needle);
        for(int i=0;i<=bytes.Count-pattern.Length;i++){
            bool match=true;
            for(int j=0;j<pattern.Length;j++)if(bytes[i+j]!=pattern[j]){match=false;break;}
            if(match)return i;
        }
        return -1;
    }
    private static async Task Write(NetworkStream stream,int status,string body)
    {
        byte[] bytes=Encoding.UTF8.GetBytes(body);
        string head=$"HTTP/1.1 {status} {(status==200?"OK":status==401?"Unauthorized":"Not Found")}\r\n"+
            "Content-Type: application/json\r\nContent-Length: "+bytes.Length+"\r\nConnection: close\r\n\r\n";
        await stream.WriteAsync(Encoding.ASCII.GetBytes(head));
        await stream.WriteAsync(bytes);
        await stream.FlushAsync();
    }
    public void Dispose()
    {
        stop.Cancel();
        try{listener.Stop();}catch(Exception){}
        try{loop.Wait(TimeSpan.FromSeconds(2));}catch(Exception){}
        stop.Dispose();
    }
}

public sealed partial class AppShell
{
    // WAHA is the first non-device bridge. The check drives the real adapter against a loopback server:
    // session state, identity binding, directory sync, polling, send, receipts, attachments, dedupe and
    // the honest states for a missing endpoint or a refused key.
    private async Task CheckWahaBridge(string docs)
    {
        if(CrmQaWorkspace.Root==null)throw new InvalidOperationException("需要隔离工作区");
        var store=CrmStore.Current;
        const string account="普通 A",peer="+12025550121",session="wsnexus-test";
        var checks=new List<string>();
        void Check(bool ok,string label){if(!ok)throw new InvalidOperationException(label);checks.Add(label);}
        async Task<bool> WaitFor(Func<bool> ready,double seconds=15)
        {
            var watch=Stopwatch.StartNew();
            while(!ready() && watch.Elapsed.TotalSeconds<seconds)await Task.Delay(120);
            return ready();
        }
        static string Wire(params (string Id,string Body,bool Out,long At)[] rows)=>
            JsonSerializer.Serialize(rows.Select(r=>new{id=r.Id,body=r.Body,fromMe=r.Out,timestamp=r.At,type="chat"}).ToArray());
        static JsonElement Body(string? json){using var doc=JsonDocument.Parse(string.IsNullOrWhiteSpace(json)?"{}":json!);return doc.RootElement.Clone();}

        Check(!WahaSettings.TryNormalize("ftp://example.test",out _) && !WahaSettings.TryNormalize("http://user:pass@example.test",out _),
            "接入地址只接受不带账号口令的 http/https 地址");
        Check(WahaSettings.TryNormalize("http://127.0.0.1:3000/",out var normalized) && normalized=="http://127.0.0.1:3000",
            "接入地址去掉末尾斜杠");

        using var server=new FakeWahaServer();
        server.ChatsBody=JsonSerializer.Serialize(new[]{new{id="12025550121@c.us",name="林澈",timestamp=1700000000L}});
        long now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        server.MessagesBody=Wire(("MSG-IN-1","WAHA 测试来信",false,now));

        store.AllowPrivatePeer(account,peer);
        store.SavePreference("bridge.kind/"+account,"waha");
        new WahaSettings(server.Url,"k-1",session).Save(account);
        BridgeGateway.Forget(account);
        var transport=BridgeGateway.Private(account);
        Check(transport is WahaTransport && transport.Kind==BridgeKind.Waha,"配置后按账号使用 WAHA 适配器");
        Check(transport.HasSavedSession(),"已配置的 WAHA 接入被视为已有登录");
        Check(!transport.Busy && transport.State=="idle","启动前保持空闲");

        transport.Start();
        Check(await WaitFor(()=>transport.State=="online"),"会话可用后进入已连接");
        Check(server.Hit("GET","/api/sessions/"+session),"通过 REST 读取会话状态");
        Check(server.LastKey("GET","/api/sessions")=="k-1","请求带上 API Key");
        string binding=store.Preference("ws.inbox.source/"+account,"");
        Check(binding.StartsWith("private/",StringComparison.Ordinal),"WAHA 登录号码绑定到账号");
        Check(!server.HitExact("GET","/api/"+session+"/chats"),"未开启会话同步时不主动拉取目录");

        await transport.SyncDirectory();
        Check(await WaitFor(()=>server.HitExact("GET","/api/"+session+"/chats")),"显式同步时拉取会话目录");
        Check(store.PrivatePeers(account).Contains(peer),"目录中的会话进入可收发名单");
        Check(store.PrivateSyncCounts(account)[0]=="1","目录计数写入本机");
        Check(transport.DirectoryCounts.Contains("WAHA 会话"),"状态栏报告 WAHA 目录计数");

        Check(await WaitFor(()=>store.PrivateTimeline(account,peer,20).Any(m=>m.Body=="WAHA 测试来信")),"轮询到的来信写入本机");
        Check(store.UnreadCounts().Any(u=>u.Account==account && u.Peer==peer),"新来信产生未读");
        var incoming=store.PrivateTimeline(account,peer,20).Single(m=>m.Body=="WAHA 测试来信");
        Check(incoming.Direction=="收件","WAHA 来信记为收件");

        await transport.SendText(peer,"WAHA 测试回复","WAHA-TEST-1");
        var sent=Body(server.LastBody("POST","/api/sendText"));
        Check(sent.ValueKind==JsonValueKind.Object &&
            sent.GetProperty("chatId").GetString()=="12025550121@c.us" &&
            sent.GetProperty("text").GetString()=="WAHA 测试回复" &&
            sent.GetProperty("session").GetString()==session,"发送走 WAHA sendText");
        Check(store.PrivateTimeline(account,peer,20).Any(m=>m.Key=="WS-CHAT/WAHA-TEST-1" && m.Direction=="发件"),
            "发出的消息留在本机");
        Check(store.HasSentPrivateMessage(account,peer,"WAHA-TEST-1"),"发送成功后状态可被确认");

        server.MessagesBody=Wire(("MSG-IN-1","WAHA 测试来信",false,now),("true_echo-1","WAHA 测试回复",true,now));
        await Task.Delay(4500);
        Check(store.PrivateTimeline(account,peer,20).Count(m=>m.Body=="WAHA 测试回复")==1,"轮询不会重复本机发出的消息");

        await transport.MarkRead(peer,new[]{"MSG-IN-1"});
        Check(await WaitFor(()=>server.Hit("POST","/api/sendSeen"),5),"已读回执走 WAHA sendSeen");
        var seen=Body(server.LastBody("POST","/api/sendSeen"));
        Check(seen.ValueKind==JsonValueKind.Object &&
            seen.GetProperty("chatId").GetString()=="12025550121@c.us" &&
            seen.GetProperty("messageIds").EnumerateArray().Any(id=>id.GetString()=="MSG-IN-1"),"回执带上会话与消息编号");

        byte[] png=Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==");
        await transport.SendMedia(peer,"image","截图.png","image/png",png);
        var file=Body(server.LastBody("POST","/api/sendFile"));
        Check(file.ValueKind==JsonValueKind.Object &&
            file.GetProperty("file").GetProperty("filename").GetString()=="截图.png" &&
            file.GetProperty("file").GetProperty("data").GetString()==Convert.ToBase64String(png),"附件通过 WAHA sendFile 发送");
        Check(store.PrivateTimeline(account,peer,20).Any(m=>m.Kind=="image" && m.Direction=="发件"),"发出的附件留在本机");

        transport.Stop();
        Check(await WaitFor(()=>transport.State=="idle",6),"停止后回到空闲");

        // A provider choice without an endpoint stays honest instead of borrowing the device bridge.
        store.SavePreference("bridge.kind/普通 B","waha");
        BridgeGateway.Forget("普通 B");
        var bare=BridgeGateway.Private("普通 B");
        Check(bare is WahaTransport && bare.State=="unconfigured","未填地址时明确未配置");
        bare.Start();
        Check(bare.State=="unconfigured" && !bare.Busy,"未配置时不会假装连接");

        // A refused key is reported as such, not as a generic network failure.
        server.RequiredKey="k-1";
        store.SavePreference("bridge.waha/普通 B",JsonSerializer.Serialize(new{url=server.Url,key="wrong",session}));
        BridgeGateway.Forget("普通 B");
        var refused=(WahaTransport)BridgeGateway.Private("普通 B");
        refused.Start();
        Check(await WaitFor(()=>refused.State=="unauthorized",10),"API Key 被拒绝时如实报告");
        Check(refused.ChatSyncStatus.Contains("API Key"),"说明被拒绝的原因");
        refused.Stop();
        server.RequiredKey=null;

        store.SavePreference("bridge.kind/"+account,"device");
        BridgeGateway.Forget(account);BridgeGateway.Forget("普通 B");
        await File.WriteAllLinesAsync(Path.Combine(docs,"waha-bridge.txt"),checks);
    }
}
