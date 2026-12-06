using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;

namespace WSNexus;

internal sealed record LedgerProof(string Name,byte[] Data);
internal sealed record LedgerSheet(int Version,Dictionary<string,string> Fields,string ProofName);
internal sealed partial class CrmStore
{
    // SQLite JSON paths use the literal field names, including Chinese characters.
    private static readonly JsonSerializerOptions LedgerJson = new()
    {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.Create(System.Text.Unicode.UnicodeRanges.All)
    };
    private const string LedgerSchema="""
        CREATE TABLE ledger_sheet(ref TEXT PRIMARY KEY REFERENCES entry(ref),version INTEGER NOT NULL,fields TEXT NOT NULL CHECK(json_valid(fields)));
        CREATE TABLE ledger_proof(ref TEXT PRIMARY KEY REFERENCES entry(ref),name TEXT NOT NULL,body BLOB NOT NULL);
        CREATE INDEX entry_owner_kind ON entry(customer_id,kind);
        CREATE TRIGGER ledger_single BEFORE INSERT ON entry WHEN NEW.kind IN (4,5) AND EXISTS
            (SELECT 1 FROM entry WHERE customer_id=NEW.customer_id AND kind=NEW.kind)
            BEGIN SELECT RAISE(ABORT,'该客户在此台账已有登记，请打开原记录'); END;
        CREATE TRIGGER ledger_owner BEFORE UPDATE OF kind,customer_id,ref ON entry WHEN OLD.kind<>NEW.kind OR OLD.customer_id<>NEW.customer_id OR OLD.ref<>NEW.ref
            BEGIN SELECT RAISE(ABORT,'登记归属不可更改'); END;
        PRAGMA user_version=10;
        """;
    internal static string[] LedgerFields(Section kind)=>kind switch{
        Section.Stock=>["标的代码","申报数量","单位","数量更正原因","备注"],
        Section.Registration=>["报名渠道","回表日期","审核备注","取消原因"],
        Section.Account=>["资料状态","待补项目","办理结果说明","取消原因"],
        Section.Deposit=>["关联开户","外部流水号","核实说明","差异原因","撤销原因"],
        _=>throw new ArgumentException("未知台账")
    };
    internal const string RemovedLedgerFilter="已移出名单";
    private const string RemovedLedgerPrefix="directory.withdrawn/";
    private const string RemovedLedgerPredicate="EXISTS(SELECT 1 FROM preference hidden WHERE hidden.name='"+RemovedLedgerPrefix+"'||e.ref)";
    internal void MoveLedgerRow(Entry row,bool restore)=>Write(db=>{
        RequireActive(db,row.CustomerId);
        var state=Scalar(db,"SELECT status FROM entry WHERE ref=$p0 AND customer_id=$p1 AND kind=$p2",row.Reference,row.CustomerId,(int)row.Section) as string;
        if(state==null || state!=row.Status)throw new InvalidOperationException("原单状态已变化，请刷新名单。");
        if(!restore && state!=LedgerCatalog.Statuses(row.Section)[^1])throw new ArgumentException("请先结束、取消或撤销这笔登记，再移出名单。");
        int written=restore?Run(db,"DELETE FROM preference WHERE name=$p0",RemovedLedgerPrefix+row.Reference):
            Run(db,"INSERT OR IGNORE INTO preference VALUES($p0,'1')",RemovedLedgerPrefix+row.Reference);
        if(written>0){
            string action=restore?"恢复台账名单记录":"移出台账名单";
            RecordHistory(db,row.CustomerId,action,row.Reference,row.Reference);
            Audit(db,action,row.Reference);
        }
    });
    internal LedgerSheet Sheet(string reference){
        var row=Query("SELECT COALESCE(s.version,0),COALESCE(s.fields,'{}'),p.name FROM entry e JOIN current_customer c ON c.id=e.customer_id LEFT JOIN ledger_sheet s USING(ref) LEFT JOIN ledger_proof p USING(ref) WHERE e.ref=$p0",reference).Single();
        return new(int.Parse(row[0]),JsonSerializer.Deserialize<Dictionary<string,string>>(row[1])!,row[2]);
    }
    internal string[][] SingleLedgerRows(int owner,Section kind)=>Query("SELECT ref,detail,status,day FROM entry WHERE customer_id=$p0 AND kind=$p1 ORDER BY day DESC,ref",owner,(int)kind);
    internal byte[] ProofBytes(string reference){
        using var db=Open(readOnly:true);
        return Scalar(db,"SELECT body FROM ledger_proof p JOIN entry e ON e.ref=p.ref JOIN current_customer c ON c.id=e.customer_id WHERE e.ref=$p0",reference) as byte[]??throw new InvalidOperationException("找不到此凭证");
    }
    internal static void ValidateProof(LedgerProof p){
        string ext=Path.GetExtension(p.Name).ToLowerInvariant();
        bool valid=ext switch{
            ".pdf"=>p.Data.AsSpan().StartsWith("%PDF-"u8),
            ".png"=>p.Data.AsSpan().StartsWith(new byte[]{137,80,78,71,13,10,26,10}),
            ".jpg" or ".jpeg"=>p.Data.AsSpan().StartsWith(new byte[]{255,216,255}),_=>false};
        if(!valid || p.Data.Length>10*1024*1024 || Path.GetFileName(p.Name)!=p.Name)
            throw new ArgumentException("凭证须为 10 MB 以内的 PDF、PNG 或 JPEG 文件。");
    }
    internal string Register(int customer,Section kind,string detail,string status,DateTime day,decimal? amount,string currency,decimal? confirmed=null,
        Dictionary<string,string>? fields=null,LedgerProof? proof=null,bool duplicateReviewed=false)=>
        SaveEntry(customer,kind,detail,status,day,amount,currency,confirmed,fields??new(),proof,null,0,duplicateReviewed);

    internal void ChangeStatus(Entry original,string status,decimal? confirmed=null){
        var sheet=Sheet(original.Reference);
        SaveEntry(original.CustomerId,original.Section,original.Detail,status,DateTime.ParseExact(original.Date,"yyyy-MM-dd",CultureInfo.InvariantCulture),
            original.AmountMinor/100m,original.Currency,confirmed,sheet.Fields,null,original,sheet.Version);
    }

    internal string SaveEntry(int owner,Section kind,string title,string status,DateTime day,decimal? amount,string currency,decimal? confirmed,
        Dictionary<string,string> input,LedgerProof? proof,Entry? original,int expectedVersion,bool duplicateReviewed=false,SqliteConnection? batch=null,string? importReference=null)
    {
        var fields=input.Where(f=>!string.IsNullOrWhiteSpace(f.Value)).ToDictionary(f=>f.Key,f=>f.Value.Trim());
        string Get(string key)=>fields.GetValueOrDefault(key,"");
        void Require(string key){if(Get(key)=="")throw new ArgumentException("请填写"+key+"。");}
        var allowed=LedgerFields(kind);
        if(fields.Keys.Except(allowed).Any() || fields.Values.Any(x=>x.Length>2000))throw new ArgumentException("台账字段不适用或超过 2000 字。");
        if(proof!=null){if(kind!=Section.Deposit)throw new ArgumentException("仅入金支持凭证。");ValidateProof(proof);}
        if(kind==Section.Stock && Get("申报数量")!=""){
            if(!decimal.TryParse(Get("申报数量"),NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var q)||q<=0)throw new ArgumentException("申报数量须为正数。");
            Require("单位");fields["申报数量"]=q.ToString("G29",CultureInfo.InvariantCulture);
        }
        if(kind==Section.Account && Get("资料状态")=="待补")Require("待补项目");
        if(kind==Section.Registration){
            if(status!="已确认")fields.Remove("回表日期");
            else{
                string returned=Get("回表日期");
                if(returned=="")returned=original?.Status=="已确认"?original.Date:DateTime.Today.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);
                if(!DateOnly.TryParseExact(returned,"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out var when) || when>DateOnly.FromDateTime(DateTime.Today))
                    throw new ArgumentException("请选择有效的实际回表日期，不能晚于今天。");
                fields["回表日期"]=returned;
            }
        }
        var states=LedgerCatalog.Statuses(kind);
        if(!states.Contains(status) && original?.Status!=status)throw new ArgumentException("状态与台账类型不符。");
        if(status=="已取消")Require("取消原因");
        if(status=="已撤销")Require("撤销原因");
        title=title.Trim();currency=currency.Trim().ToUpperInvariant();
        if(kind==Section.Stock && title=="")title=Get("标的代码");
        if(kind==Section.Deposit){
            if(amount is null or <=0 || decimal.Round(amount.Value,2)!=amount || !Regex.IsMatch(currency,"^[A-Z]{3}$"))throw new ArgumentException("请填写正数申报金额（最多两位小数）和三位币种。");
            if(title=="")title="入金 "+currency+" "+amount.Value.ToString("0.00",CultureInfo.InvariantCulture);
            if(status=="已核实" && amount!=confirmed)Require("差异原因");
        }
        if(title.Length==0 || status.Trim().Length==0)throw new ArgumentException(kind switch{Section.Stock=>"请填写标的名称或代码。",Section.Registration=>"请填写活动或项目名称。",_=>"请填写开户平台。"});
        var verified=kind==Section.Deposit?ConfirmedDeposit(status,confirmed):null;
        long? declared=kind==Section.Deposit?checked((long)(amount!.Value*100)):null;
        var reference=original?.Reference??importReference??Guid.NewGuid().ToString("N").ToUpperInvariant();
        string date=day.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);
        void Persist(SqliteConnection db){
            RequireActive(db,owner);
            if(kind==Section.Deposit && Get("关联开户") is {Length:>0} accountReference &&
               Convert.ToInt32(Scalar(db,"SELECT count(*) FROM entry WHERE ref=$p0 AND customer_id=$p1 AND kind=$p2",accountReference,owner,(int)Section.Account))!=1)
                throw new ArgumentException("关联开户须为当前客户的开户登记。");
            var oldJson=Scalar(db,"SELECT fields FROM ledger_sheet WHERE ref=$p0",reference) as string??"{}";
            var old=JsonSerializer.Deserialize<Dictionary<string,string>>(oldJson)!;
            if(original!=null && (original.CustomerId!=owner || original.Section!=kind ||
                Convert.ToInt32(Scalar(db,"SELECT version FROM ledger_sheet WHERE ref=$p0",reference))!=expectedVersion))
                throw new InvalidOperationException("此记录已变化，请重新打开。");
            if(kind==Section.Stock && old.TryGetValue("申报数量",out var before) && (before!=Get("申报数量") || old.GetValueOrDefault("单位")!=Get("单位")))Require("数量更正原因");
            if(kind==Section.Deposit && status=="已核实" && Get("外部流水号")=="" && proof==null && Scalar(db,"SELECT 1 FROM ledger_proof WHERE ref=$p0",reference)==null)
                throw new ArgumentException("核实入金需要外部流水号或本地凭证，至少提供一项。");
            if(kind==Section.Deposit && Get("外部流水号")!="" && !duplicateReviewed && Get("外部流水号")!=old.GetValueOrDefault("外部流水号") &&
                Scalar(db,"SELECT ref FROM ledger_sheet WHERE ref<>$p0 AND json_extract(fields,'$.外部流水号')=$p1 COLLATE NOCASE LIMIT 1",reference,Get("外部流水号"))!=null)
                throw new DuplicateTransferException();
            if(original==null)
                Run(db,"INSERT INTO entry VALUES($p0,$p1,$p2,$p3,$p4,$p5,$p6,$p7)",reference,owner,(int)kind,date,status,title,declared,kind==Section.Deposit?currency:null);
            else if(Run(db,"UPDATE entry SET detail=$p0,day=$p1,status=$p2,amount_minor=$p3,currency=$p4 WHERE ref=$p5 AND customer_id=$p6 AND kind=$p7 AND status=$p8 AND detail=$p9 AND day=$p10",title,date,status,declared,kind==Section.Deposit?currency:null,reference,owner,(int)kind,original.Status,original.Detail,original.Date)!=1)
                throw new InvalidOperationException("此笔登记已变化，请刷新。");
            if(kind==Section.Deposit){
                if(original==null)Run(db,"INSERT INTO deposit_review(ref,confirmed_minor) VALUES($p0,$p1)",reference,verified);
                else if(Run(db,"UPDATE deposit_review SET confirmed_minor=$p1,version=version+1 WHERE ref=$p0 AND version=$p2",reference,verified,original.ReviewVersion)!=1)throw new InvalidOperationException("核实记录已变化。");
            }
            Run(db,"INSERT INTO ledger_sheet VALUES($p0,1,$p1) ON CONFLICT(ref) DO UPDATE SET version=version+1,fields=excluded.fields",reference,JsonSerializer.Serialize(fields,LedgerJson));
            if(original!=null && status!=LedgerCatalog.Statuses(kind)[^1])
                Run(db,"DELETE FROM preference WHERE name=$p0",RemovedLedgerPrefix+reference);
            var changes=new List<string>();
            void Compare(string label,string? a,string? b){if(a!=b)changes.Add(label+" "+(a??"—")+" → "+(b??"—"));}
            Compare("项目",original?.Detail,title);Compare("日期",original?.Date,date);Compare("状态",original?.Status,status);
            if(kind==Section.Deposit){Compare("币种",original?.Currency,currency);Compare("申报",(original?.AmountMinor/100m)?.ToString("0.00"),(declared/100m)?.ToString("0.00"));Compare("核实",(original?.ConfirmedMinor/100m)?.ToString("0.00"),(verified/100m)?.ToString("0.00"));}
            foreach(var key in allowed)Compare(key,old.GetValueOrDefault(key),fields.GetValueOrDefault(key));
            if(proof!=null){
                Run(db,"INSERT OR REPLACE INTO ledger_proof VALUES($p0,$p1,$p2)",reference,proof.Name,proof.Data);
                changes.Add("凭证 "+proof.Name+" · "+Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(proof.Data))[..12]);
            }
            var action=original==null?"台账登记":"台账修订";
            RecordHistory(db,owner,action,reference+" / "+string.Join("；",changes),reference);
            Audit(db,action,reference);
        }
        if(batch==null)Write(Persist);else Persist(batch);
        return reference;
    }
}
internal sealed class DuplicateTransferException():ArgumentException("该外部流水号已有入金记录，请核对是否重复。");
