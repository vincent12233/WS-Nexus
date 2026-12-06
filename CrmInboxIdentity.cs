using System;
using System.Text.RegularExpressions;

namespace WSNexus;

internal sealed partial class CrmStore
{
    // Ordinary sessions receive direct messages. The two group seats receive group messages.
    // Keep one owner per incoming stream even when two linked devices supply the same history.
    private const string InboxSourcePrefix="ws.inbox.source/";
    internal bool ClaimInboxIdentity(string account,string fingerprint){
        if(!Regex.IsMatch(fingerprint,@"\A[0-9a-f]{64}\z"))throw new ArgumentException("登录身份格式无效。");
        bool accepted=false;
        Write(db=>{
            bool group=IsGroupInbox(account);
            RequireRole(db,account,group?"专用 WS":"普通 WS");
            if(group && !BoundGroupInbox(db,account))throw new InvalidOperationException("未绑定群聊专席。");
            string key=InboxSourcePrefix+account,source=(group?"group/":"private/")+fingerprint;
            if(Scalar(db,"SELECT 1 FROM preference WHERE substr(name,1,length($p0))=$p0 AND name<>$p1 AND value=$p2 LIMIT 1",
                InboxSourcePrefix,key,source)!=null)return;
            string? saved=Scalar(db,"SELECT value FROM preference WHERE name=$p0",key) as string;
            string binding="ws.device.binding/"+account;
            if((saved!=null && saved!=source) || (Scalar(db,"SELECT value FROM preference WHERE name=$p0",binding) is string original && original!=source))return;
            Run(db,"INSERT OR IGNORE INTO preference VALUES($p0,$p1)",binding,source);
            if(saved!=source){
                Run(db,"INSERT OR REPLACE INTO preference VALUES($p0,$p1)",key,source);
                Audit(db,"关联收件账号身份",account);
            }
            accepted=true;
        });
        return accepted;
    }
    internal void ReleaseInboxIdentity(string account)=>Write(db=>{
        if(Run(db,"DELETE FROM preference WHERE name=$p0",InboxSourcePrefix+account)>0)Audit(db,"设备已解除关联",account);
    });
}
