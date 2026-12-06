using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace WSNexus;

internal sealed partial class CrmStore
{
    private const string RegistrySchema="""
        CREATE TABLE phone_registry(phone TEXT PRIMARY KEY,device TEXT NOT NULL,code TEXT NOT NULL,role TEXT NOT NULL,channel TEXT NOT NULL,updated TEXT NOT NULL) WITHOUT ROWID;
        PRAGMA user_version=26;
        """;
    internal sealed record RegistryNumber(string Phone,string Device,string Code,string Role,string Channel)
    {
        internal RegistryNumber Validated(){
            if(new[]{Device,Code,Role,Channel}.Any(v=>v.Length>120 || v.Any(char.IsControl)))throw new ArgumentException("位置、编号、角色和渠道每项限 120 个字符。");
            return this with {Phone=Normalize(Phone),Device=Device.Trim(),Code=Code.Trim(),Role=Role.Trim(),Channel=Channel.Trim()};
        }
        internal string[] Fields()=>[Phone,Device,Code,Role,Channel];
        public string Summary=>Phone+"    "+Code+"    "+Device;
        public string Attribution=>string.Join(" · ",new[]{Role,Channel}.Where(s=>s.Length>0));
    }
    internal RegistryNumber[] RegistryRows(string search,int offset,int limit,CancellationToken token=default)=>
        Query(token,"SELECT phone,device,code,role,channel FROM phone_registry WHERE instr(lower(phone||' '||device||' '||code||' '||role||' '||channel),lower($p0))>0 ORDER BY phone LIMIT $p1 OFFSET $p2",search,limit,offset)
        .Select(r=>new RegistryNumber(r[0],r[1],r[2],r[3],r[4])).ToArray();
    internal void SaveRegistry(IReadOnlyList<RegistryNumber> rows,RegistryNumber? original=null,IReadOnlyList<RegistryNumber>? expected=null){
        if(rows.Count==0 || rows.Count>10000 || original!=null && rows.Count!=1)throw new ArgumentException("请一次登记 1 至 10000 个号码。");
        if(expected!=null){
            var incoming=rows.Select(r=>r.Validated().Phone).ToHashSet();
            if(original!=null || expected.Any(r=>!incoming.Contains(r.Phone)))throw new ArgumentException("导入更新必须对应同一号码。");
        }
        Write(db=>{
            if(original!=null)RequireOriginal(original);
            if(expected!=null)foreach(var previous in expected)RequireOriginal(previous);
            void RequireOriginal(RegistryNumber previous){if(RemoveRegistryRow(db,previous)!=1)throw new InvalidOperationException("登记已变更，请重新预览。");}
            foreach(var input in rows){
                var r=input.Validated();
                if(Run(db,"INSERT INTO phone_registry VALUES($p0,$p1,$p2,$p3,$p4,$p5) ON CONFLICT(phone) DO NOTHING",r.Phone,r.Device,r.Code,r.Role,r.Channel,Now)!=1)
                    throw new ArgumentException("号码已登记，请编辑已有记录。");
            }
            Audit(db,expected!=null?"批量导入手机号登记":original==null?"新增手机号登记":"编辑手机号登记",rows.Count.ToString());
        });
    }
    private static int RemoveRegistryRow(Microsoft.Data.Sqlite.SqliteConnection db,RegistryNumber r)=>Run(db,
        "DELETE FROM phone_registry WHERE phone=$p0 AND device=$p1 AND code=$p2 AND role=$p3 AND channel=$p4",r.Phone,r.Device,r.Code,r.Role,r.Channel);
    internal void DeleteRegistry(RegistryNumber row)=>Write(db=>{
        if(RemoveRegistryRow(db,row)!=1)throw new InvalidOperationException("登记已变更，请刷新。");
        Audit(db,"删除手机号登记","1");
    });
    internal void AddThirdFollowUp(int owner,string account,string detail)=>Write(db=>{
        RequireActive(db,owner);RequireRole(db,account,"普通 WS");
        if(!Equals(Scalar(db,"SELECT value FROM preference WHERE name=$p0","ws.third/"+account),"1"))throw new ArgumentException("请选择已启用的三方账号。");
        detail=detail.Trim();
        if(detail.Length is 0 or >2000)throw new ArgumentException("跟进内容限 1 至 2000 个字符。");
        var label=Scalar(db,"SELECT value FROM preference WHERE name=$p0","ws.assistant/"+account) as string??account;
        RecordHistory(db,owner,"三方跟进",label+" · "+detail);
    });
}
