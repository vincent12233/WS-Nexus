using Microsoft.Data.Sqlite;
using System;
using System.IO;
using System.Linq;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Collections.Generic;

namespace WSNexus;

internal sealed partial class CrmStore
{
    private sealed class FeedReceiptError(string group,string message,string member,Exception cause):ArgumentException(cause.Message,cause)
    {
        internal string Group=>group;
        internal string MessageKey=>message;
        internal string Member=>member;
    }
    internal void SetFeed(string account,string folder)
    {
        var path=folder.Length==0?"":Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        if(path.Length>0)CrmQaWorkspace.ValidateFolder(path);
        if(path.Length>0&&!Directory.Exists(path))throw new DirectoryNotFoundException(path);
        Write(db=>{
            if(path.Length>0 && Scalar(db,"SELECT 1 FROM disabled_account WHERE name=$p0",account)!=null)throw new InvalidOperationException("账号已停用。");
            if(path.Length>0&&Scalar(db,"SELECT 1 FROM account WHERE folder=$p0 COLLATE NOCASE AND name<>$p1",path,account)!=null)
                throw new ArgumentException("此目录已分配给其他账号。");
            if(Run(db,"UPDATE account SET folder=$p0 WHERE name=$p1",path,account)!=1)throw new ArgumentException("账号不存在。");
            Run(db,"INSERT OR REPLACE INTO feed_state VALUES($p0,$p1,'')",account,path.Length==0?"已取消":"接收中");
            Audit(db,path.Length==0?"停止本地目录接收":"启用本地目录接收",account);
        });
    }
    public string ProcessFeed(string account,string kind,string folder,string file)
    {
        string granted=Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        CrmQaWorkspace.ValidateInputFile(file);
        var info=new FileInfo(file);
        if(!string.Equals(info.DirectoryName,granted,StringComparison.OrdinalIgnoreCase) ||
           (info.Attributes & FileAttributes.ReparsePoint)!=0 || !info.Extension.Equals(".json",StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("批次不在所授权的 JSON 接收目录。");
        using(var authorization=Open(readOnly:true))
            if(Scalar(authorization,"SELECT 1 FROM account JOIN feed_state ON name=account WHERE name=$p0 AND kind=$p1 AND folder=$p2 AND state='接收中' AND name NOT IN (SELECT name FROM disabled_account)",account,kind,granted)==null)return "";
        if(info.Length>16*1024*1024)throw new InvalidDataException("单批文件上限为 16 MB。");
        var bytes=File.ReadAllBytes(file);
        var digest=Convert.ToHexString(SHA256.HashData(bytes));
        using var lookup=Open();
        if(Scalar(lookup,"SELECT 1 FROM ingest_file WHERE account=$p0 AND digest=$p1",account,digest)!=null)return "";
        using var json=JsonDocument.Parse(bytes);
        var input=json.RootElement.EnumerateArray().ToArray();
        string Field(JsonElement row,string name)=>row.GetProperty(name).GetString()??throw new ArgumentException("缺少 "+name);
        DateTimeOffset Time(JsonElement row)=>DateTimeOffset.Parse(Field(row,"at"),CultureInfo.InvariantCulture,DateTimeStyles.AssumeUniversal);
        // Keep directory authorization, all records and checkpoint inside the same write transaction.
        string notice="";
        try{Write(db=>{
            if(Scalar(db,"SELECT 1 FROM account JOIN feed_state ON name=account WHERE name=$p0 AND kind=$p1 AND folder=$p2 AND state='接收中'",account,kind,folder)==null)return;
            RequireRole(db,account,kind);
            int added=0;
            if(Scalar(db,"SELECT 1 FROM ingest_file WHERE account=$p0 AND digest=$p1",account,digest)!=null)return;
            if(kind=="普通 WS")
            {
                foreach(var record in input)
                    if(record.TryGetProperty("account",out var declared) &&
                        (declared.ValueKind!=JsonValueKind.String || declared.GetString()!=account))
                        throw new InvalidDataException("批次内账号与授权的接收目录不一致。");
                var batch=input.Select(r=>new PrivateMessage(account,Field(r,"id"),Field(r,"phone"),Field(r,"body"),Field(r,"direction"),Time(r),r.TryGetProperty("edit",out var edit)&&edit.GetBoolean())).ToArray();
                var n=ReceiveMessages(db,batch);added=n;
                if(n>0)notice=$"{account} 已接收 {n} 条本地私聊。";
            }
            else
            {
                var lastNotice=Convert.ToInt64(Scalar(db,"SELECT IFNULL(MAX(rowid),0) FROM member_notice"));
                foreach(var r in input)
                {
                    string category=Field(r,"type");
                    if(category=="群组事件"){
                        foreach(var e in new FileGroupSource(account,r).Read()){
                            long seq=EnqueueGroup(db,e,"授权文件");
                            if(ApplyQueued(db,seq)=="已处理")added++;
                            else notice=account+" 有异常群组事件，请查看处理记录。";
                        }
                        continue;
                    }
                    if(category is "群目录" or "群目录页")
                    {
                        DirectoryGroup[] groups;
                        if(category=="群目录"){
                            AllowedFields(r,"type","group","title","at");
                            groups=[new(Field(r,"group"),Field(r,"title"))];
                        }else{
                            AllowedFields(r,"type","groups","at");
                            groups=r.GetProperty("groups").EnumerateArray().Select(item=>{
                                AllowedFields(item,"group","title");
                                return new DirectoryGroup(Field(item,"group"),Field(item,"title"));
                            }).ToArray();
                        }
                        added+=MergeGroupDirectory(db,account,Time(r),groups,"授权旧格式");
                        continue;
                    }
                    if(category=="成员快照")
                    {
                        if(ApplySnapshot(db,account,r,Time(r))){
                            RecordHandled(db,new(account,Field(r,"group"),Field(r,"id"),"成员快照",Time(r),Complete:r.GetProperty("complete").GetBoolean(),
                                Phones:r.GetProperty("members").EnumerateArray().Select(x=>Field(x,"phone")).ToArray()),"授权旧格式","名册已处理");added++;
                        }
                        continue;
                    }
                    if(r.EnumerateObject().Any(p=>p.Name is not ("type" or "group" or "id" or "phone" or "member" or "at" or "status")))
                        throw new InvalidDataException("专用账号只接收成员事件与回执元数据。");
                    string group=Field(r,"group"),key=Field(r,"id"),raw=r.TryGetProperty("phone",out var p)?p.GetString()??"":"",type=Field(r,"type");
                    string member=r.TryGetProperty("member",out var m)?m.GetString()??"":"";
                    if(type=="回执")
                    {
                        try{var number=Normalize(raw);
                        if(Excluded(db,number))continue;
                        var id=Scalar(db,"SELECT id FROM customer WHERE phone=$p0",number)??throw new ArgumentException("回执尚无对应主档。");
                        RecordReceipt(db,account,group,key,Convert.ToInt32(id),Field(r,"status"),r.TryGetProperty("at",out _)?Time(r).ToUniversalTime().ToString("O"):null);
                        added+=Convert.ToInt32(Scalar(db,"SELECT changes()"));
                        RecordHandled(db,new(account,group,key+"/"+number+"/"+Field(r,"status")+"/"+(r.TryGetProperty("at",out var stamp)?stamp.GetString():digest),"阅读回执",
                            r.TryGetProperty("at",out _)?Time(r):DateTimeOffset.UtcNow,number,Message:key,Value:Field(r,"status")),"授权旧格式","成员回执已处理");
                        }catch(Exception err) when(err is ArgumentException or InvalidOperationException or SqliteException){throw new FeedReceiptError(group,key,raw,err);}
                    }
                    else{
                        var ev=new LocalEvent(account,group,key,raw,type,Time(r));
                        if(Observe(db,ev,member)){RecordHandled(db,MemberInput(ev,member),"授权旧格式","成员来源已处理");added++;}
                    }
                }
                int notices=Convert.ToInt32(Scalar(db,"SELECT COUNT(*) FROM member_notice WHERE rowid>$p0 AND account=$p1",lastNotice,account));
                if(notices>0)notice=$"{account} 有 {notices} 条新的成员提醒。";
                else if(added>0)notice=$"{account} 已更新 {added} 条群组数据。";
            }
            var times=input.Where(r=>r.TryGetProperty("at",out _)).Select(r=>Time(r).UtcDateTime.ToString("O")).Order().ToArray();
            Run(db,"INSERT INTO ingest_file VALUES($p0,$p1,$p2,$p3,$p4,$p5,$p6)",account,digest,Now,input.Length,added,times.FirstOrDefault(),times.LastOrDefault());
            RecordFeedAudit(db,account,"本地批次入库",info.Name,"接收 "+input.Length+" 条，新增或更新 "+added+" 条",digest);
        });}
        catch(FeedReceiptError err)
        {
            Write(db=>RejectReceipt(db,account,err.Group,err.MessageKey,err.Member,err.Message));throw;
        }
        return notice;
    }
}

