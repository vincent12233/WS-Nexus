using System;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace WSNexus;

internal sealed class WebGroupSession
{
    internal static WebGroupSession? Current {get;private set;}
    private readonly string target;
    private readonly CancellationTokenSource lifetime=new();
    internal string Status {get;private set;}="等待 Chrome 连接测试群";
    internal event Action? Changed;
    private WebGroupSession(string title)=>target=title;
    internal static WebGroupSession Start()
    {
        if(CrmQaWorkspace.Root==null || CrmStore.DemoMode || CrmStore.PreviewDataFolder!=CrmQaWorkspace.Data)
            throw new InvalidOperationException("网页测试群需要已绑定的独立普通工作区。");
        string config=Path.Combine(CrmQaWorkspace.Root,"web-group.txt");
        CrmQaWorkspace.ValidateInputFile(config);
        string title=File.ReadAllText(config).Trim();
        if(title.Length is <1 or >180 || title.Any(char.IsControl))throw new InvalidDataException("测试群名无效。");
        var instance=new WebGroupSession(title);
        var first=Listener();
        Current=instance;
        _=Task.Run(()=>instance.Listen(first));
        return instance;
    }
    private static NamedPipeServerStream Listener()=>new(GroupPipeProtocol.PipeName,PipeDirection.InOut,1,
        PipeTransmissionMode.Byte,PipeOptions.Asynchronous|PipeOptions.CurrentUserOnly|PipeOptions.FirstPipeInstance);
    internal void Stop()=>lifetime.Cancel();
    private void SetStatus(string value)
    {
        if(Status==value)return;
        Status=value;
        Changed?.Invoke();
    }
    private async Task Listen(NamedPipeServerStream pipe)
    {
        using(pipe)
        {
            try
            {
                while(!lifetime.IsCancellationRequested)
                {
                    await pipe.WaitForConnectionAsync(lifetime.Token);
                    using var timeout=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
                    timeout.CancelAfter(TimeSpan.FromSeconds(5));
                    try
                    {
                        byte[] frame=await GroupPipeProtocol.Read(pipe,timeout.Token);
                        object response;
                        try{response=Handle(frame);}
                        catch(Exception ex) when(ex is not OutOfMemoryException)
                        {SetStatus("群目录请求被拒绝，请核对测试群及账号状态");response=new {state="rejected"};}
                        await GroupPipeProtocol.Send(pipe,JsonSerializer.SerializeToUtf8Bytes(response),timeout.Token);
                    }
                    catch(Exception ex) when(ex is IOException or OperationCanceledException){}
                    finally{pipe.Disconnect();}
                }
            }
            catch(OperationCanceledException) when(lifetime.IsCancellationRequested){}
        }
    }
    private object Handle(byte[] bytes)
    {
        using var json=JsonDocument.Parse(bytes);
        var data=json.RootElement;
        string? op=data.GetProperty("op").GetString();
        int fields=data.EnumerateObject().Count();
        if(op=="scope" && fields==1)
        {
            if(Status=="等待 Chrome 连接测试群")SetStatus("Chrome 已连接 · 正在核对测试群目录");
            return new {state="ready",title=target};
        }
        if(op=="waiting" && fields is 1 or 2)
        {
            string reason=fields==1?"连接器 1.0.1 等待可核对的 JID":data.GetProperty("reason").GetString() switch
            {
                "no-row"=>"列表尚未显示指定群",
                "row-changed"=>"目录行正在更新",
                "ambiguous"=>"存在多个候选群编号",
                "no-store"=>"已找到群名，网页缺少可用目录",
                "no-index"=>"已找到群名，目录未提供按群名精确查询的索引",
                "no-key"=>"已找到群名，目录索引无对应编号",
                "invalid-key"=>"已找到群名，目录返回的键不是群 JID",
                "lookup-error"=>"已找到群名，浏览器目录查询失败",
                _=>throw new InvalidDataException()
            };
            SetStatus("Chrome 已连接 · "+reason);
            return new {state="waiting"};
        }
        if(op!="observe" || fields!=3 || data.GetProperty("title").GetString()!=target)throw new InvalidDataException();
        string jid=data.GetProperty("jid").GetString()??throw new InvalidDataException();
        CrmStore.Current.ReceiveTargetDirectory("专用 A",target,jid,"本地会话目录");
        SetStatus("Chrome 已识别测试群 · "+jid);
        return new {state="saved"};
    }
}
