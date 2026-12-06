using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace WSNexus;

internal sealed partial class CrmStore
{
    internal static readonly string[] TransferNames=["主档案","热聊","VIP","跟票","报名","开户","入金"];
    private static string FieldHeader(string name)=>name=="备注"?"业务备注":name;
    internal static string[] TransferHeaders(Section section)
    {
        var profile=Customer.MasterColumns.Select(x=>x.Title);
        if(section<Section.Stock)return profile.ToArray();
        return [..profile,"台账","业务编号","登记日期","业务内容","状态",
            ..(section==Section.Deposit?new[]{"币种","申报金额","已核实金额","凭证文件名"}:Array.Empty<string>()),
            ..LedgerFields(section).Select(FieldHeader)];
    }

    // Keep a single read snapshot across the whole export, independently of UI paging.
    internal IEnumerable<string[]> TransferRows(DirectoryView view)
    {
        using var db=Open(readOnly:true);
        using var tx=db.BeginTransaction(deferred:true);
        var (from,filter,order,values)=DirectoryQuery(db,view);
        bool ledger=view.Category>=Section.Stock;
        var projection=CustomerProjection+(ledger?EntryProjection+",sheet.fields,p.name":"");
        var joins=" JOIN customer_ops o ON o.customer_id=c.id"+(ledger?
            " LEFT JOIN ledger_sheet sheet ON sheet.ref=e.ref LEFT JOIN deposit_review d ON d.ref=e.ref LEFT JOIN ledger_proof p ON p.ref=e.ref":"");
        using var cmd=Command(db,projection+from+joins+filter+" ORDER BY "+order,values.ToArray());
        using var r=cmd.ExecuteReader();
        while(r.Read()){
            var row=ReadDirectoryRow(r,ledger);
            var profile=row.Customer.MasterValues();
            if(row.Entry is not {} entry){yield return profile;continue;}
            var fields=r.IsDBNull(28)?new():JsonSerializer.Deserialize<Dictionary<string,string>>(r.GetString(28))!;
            string Money(long? value)=>(value/100m)?.ToString("0.00",CultureInfo.InvariantCulture)??"";
            yield return [..profile,TransferNames[(int)entry.Section],entry.Reference,entry.Date,entry.Detail,entry.Status,
                ..(entry.Section==Section.Deposit?new[]{entry.Currency,Money(entry.AmountMinor),Money(entry.ConfirmedMinor),r.IsDBNull(29)?"":r.GetString(29)}:Array.Empty<string>()),
                ..LedgerFields(entry.Section).Select(key=>fields.GetValueOrDefault(key,""))];
        }
    }

    internal sealed record TransferResult(ImportResult Customers,int Entries,int Existing,int Excluded,int Memberships)
    {
        public override string ToString()=>$"新建主档 {Customers.Added}，补全主档 {Customers.Filled}，分类新增 {Memberships}。新建业务单 {Entries}，已有业务单保留 {Existing}，排除号码跳过 {Excluded} 行。";
    }
    internal TransferResult ImportTable(Section section,IReadOnlyList<Dictionary<string,string>> data,string? listId,bool preview,TransferResult? expected=null)
    {
        if(data.Count==0)throw new InvalidDataException("文件中没有客户记录。");
        using var gate=LockWorkspace();using var db=Open();using var tx=db.BeginTransaction(deferred:false);
        var batches=new Dictionary<string,ProfileRow>();
        var profiles=new List<(Dictionary<string,string> Data,string Phone,int Line)>();
        int line=1,excluded=0,added=0,existing=0,members=0;
        try{
            foreach(var row in data){
                line++;
                var profile=ParseProfile(row);var phone=Normalize(profile.Raw);
                if(Excluded(db,phone)){excluded++;continue;}
                if(batches.TryGetValue(phone,out var prior) && prior with{Raw=profile.Raw}!=profile)
                    throw new InvalidDataException("同一号码的客户资料不一致。");
                batches[phone]=profile;profiles.Add((row,phone,line));
            }
            var result=ApplyProfiles(db,batches.Values.ToArray(),true);
            foreach(var (row,phone,rowNumber) in profiles){
                line=rowNumber;
                var owner=Convert.ToInt32(Scalar(db,"SELECT id FROM current_customer WHERE phone=$p0",phone)??throw new InvalidDataException("客户当前不可用。"));
                if(listId!=null)members+=Run(db,"INSERT OR IGNORE INTO customer_list_member VALUES($p0,$p1)",listId,owner);
                if(section is Section.Active or Section.Vip){
                    string flag=section==Section.Active?"active":"vip";
                    if(Convert.ToInt32(Scalar(db,$"SELECT {flag} FROM customer WHERE id=$p0",owner))==0){SetCustomerFlag(db,owner,section,true);members++;}
                }
                string Get(string key)=>row.GetValueOrDefault(key,"");
                if(Get("台账")!="" && Get("台账")!=TransferNames[(int)section])throw new InvalidDataException("文件中的台账与目标分类不一致。");
                if(section<Section.Stock)continue;
                string reference=Get("业务编号");
                if(reference==""){
                    string identity=JsonSerializer.Serialize(new[]{phone,TransferNames[(int)section],Get("登记日期"),Get("业务内容"),Get("状态"),Get("币种"),Get("申报金额"),Get("已核实金额")}.Concat(LedgerFields(section).Select(k=>Get(FieldHeader(k)))));
                    reference=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity)))[..32];
                }
                if(reference.Length>128 || reference.Any(char.IsControl))throw new InvalidDataException("无效业务编号。");
                if(Scalar(db,"SELECT 1 FROM entry WHERE ref=$p0",reference)!=null){
                    if(Scalar(db,"SELECT 1 FROM entry WHERE ref=$p0 AND customer_id=$p1 AND kind=$p2",reference,owner,(int)section)==null)
                        throw new InvalidDataException("该业务编号属于其他客户或台账。");
                    existing++;continue;
                }
                if(!DateTime.TryParseExact(Get("登记日期"),"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out var day))throw new InvalidDataException("登记日期须为 yyyy-MM-dd。");
                decimal? Money(string key)=>Get(key)==""?null:decimal.Parse(Get(key),NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture);
                var fields=LedgerFields(section).ToDictionary(k=>k,k=>Get(FieldHeader(k)));
                SaveEntry(owner,section,Get("业务内容"),Get("状态"),day,Money("申报金额"),Get("币种"),Money("已核实金额"),fields,null,null,0,batch:db,importReference:reference);
                added++;
            }
            var totals=new TransferResult(result,added,existing,excluded,members);
            if(expected!=null && totals!=expected)throw new InvalidOperationException("数据已变更，请重新预览。");
            if(!preview){Audit(db,"客户表格导入",TransferNames[(int)section]+" · "+totals);tx.Commit();}
            return totals;
        }catch(Exception ex)when(ex is not OutOfMemoryException){throw new InvalidDataException($"第 {line} 行：{ex.Message}",ex);}
    }
}
