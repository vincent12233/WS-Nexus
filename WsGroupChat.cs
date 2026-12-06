using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;

namespace WSNexus;

internal sealed partial class WsDeviceSession
{
    private readonly Dictionary<string,string> groupTargets=new();
    internal event Action<string>? GroupTextChanged;
    internal async Task SendGroupText(string jid,string token,string body){
        if(!GroupInbox || State!="online" || string.IsNullOrWhiteSpace(body) || body.Length>16000 ||
            CrmStore.Current.CurrentWatch(jid,token,owner)==null)throw new InvalidOperationException("请连接账号，并启用当前群聊。");
        var id=Guid.NewGuid().ToString("N").ToUpperInvariant();
        var connectionId=SendingConnection();
        var done=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        sends.Add(id,done);groupTargets.Add(id,jid);
        try{
            await Command(new{action="group-send",connectionId,jid,token,id,text=body});
            await done.Task.WaitAsync(TimeSpan.FromSeconds(55));
        }finally{sends.Remove(id);groupTargets.Remove(id);}
    }
    private async Task AcceptGroupPacket(string state,JsonElement p){
        string id=p.GetProperty("id").GetString()!;
        sends.TryGetValue(id,out var pending);
        if(state=="group-send-error"){
            pending?.TrySetException(new IOException("群发送结果未确认，请核对消息后再试。"));
            return;
        }
        string jid=p.GetProperty("jid").GetString()!;
        bool outgoing=p.GetProperty("outgoing").GetBoolean();
        bool mine=outgoing && groupTargets.GetValueOrDefault(id)==jid;
        try{
            bool stored=await Task.Run(()=>CrmStore.Current.StoreGroupText(owner,jid,p.GetProperty("token").GetString()!,id,
                p.GetProperty("author").GetString()!,p.GetProperty("body").GetString()!,p.GetProperty("at").GetInt64(),outgoing,IsNewMessage(p)));
            if(stored){GroupTextChanged?.Invoke(jid);if(mine)pending?.TrySetResult(true);}
            else if(mine)pending?.TrySetException(new IOException("群聊范围已变更，请核对发送结果。"));
        }catch(Exception e){
            if(mine)pending?.TrySetException(e);
            DirectoryStatus="群消息未能保存，请检查本地资料库。";Changed?.Invoke();
        }
    }
}
