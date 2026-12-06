using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Microsoft.Data.Sqlite;

namespace WSNexus;

internal sealed partial class CrmStore
{
    internal sealed record ProfileRow(string Raw,string Name,string? Job,string? City,int? Age,bool? Investor,int? Years,string Notes,bool Active,bool Vip,
        string Channel="",string Page="",string Assistant="",string Stage="");
    internal sealed record ImportResult(int Added,int Filled,int Skipped);
    internal static ProfileRow ParseProfile(IReadOnlyDictionary<string,string> data)
    {
        string Read(params string[] keys)
        {
            foreach(var key in keys)
                if(data.TryGetValue(key,out string? value)&&!string.IsNullOrWhiteSpace(value))
                    return value.StartsWith("'")&&value.Length>1&&"=+-@".Contains(value[1])?value[1..]:value;
            return "";
        }
        string? Optional(params string[] keys)=>Read(keys) is {Length:>0} v?v:null;
        int? Number(string text,int max,string field)=>text==""?null:
            int.TryParse(text,NumberStyles.None,CultureInfo.InvariantCulture,out int n)&&n<=max?n:throw new ArgumentException(field+"不在有效范围。");
        bool? Flag(string text)=>text.Trim().ToLowerInvariant() switch{
            "" or "未知"=>null,"1" or "是" or "true"=>true,"0" or "否" or "false"=>false,_=>throw new ArgumentException("无法识别是否值 "+text)};
        var raw=Read("原始号码","号码","raw","phone","标准号码");
        var standard=Read("标准号码");
        if(standard!=""&&Normalize(raw)!=Normalize(standard))throw new ArgumentException("原始号码与标准号码不匹配。");
        Normalize(raw);
        var combined=Read("是否股民 / 投资年限");
        var parts=combined.Split('·',StringSplitOptions.TrimEntries);
        if(parts.Length>2)throw new ArgumentException("股民身份与投资年限格式无效。");
        var investor=Flag(combined==""?Read("是否股民","investor"):parts[0]);
        var years=Number(parts.Length==2?parts[1].TrimEnd('年').Trim():Read("投资年限","years"),120,"投资年限");
        return new(raw,Read("客户","姓名","昵称","name"),Optional("职业","profession"),Optional("所在城市","城市","city"),
            Number(Read("年龄","age"),120,"年龄"),investor,years,
            Read("备注","notes"),Flag(Read("热聊","active"))??false,Flag(Read("VIP","vip"))??false,
            Read("渠道"),Read("页面"),Read("助理"),Read("客户阶段"));
    }
    internal ImportResult ImportProfiles(ProfileRow[] rows,bool fill,bool preview,ImportResult? expected=null)
    {
        using var gate=LockWorkspace();using var db=Open();Run(db,"BEGIN IMMEDIATE");
        try
        {
            var result=ApplyProfiles(db,rows,fill);
            if(expected!=null&&expected!=result)throw new InvalidOperationException("导入范围已变化，请重新预览。");
            if(!preview)Audit(db,"导入客户",$"新建 {result.Added} / 补全 {result.Filled} / 跳过 {result.Skipped}");
            Run(db,preview?"ROLLBACK":"COMMIT");return result;
        }
        catch{Run(db,"ROLLBACK");throw;}
    }
    private static ImportResult ApplyProfiles(SqliteConnection db,ProfileRow[] rows,bool fill)
    {
        int added=0,filled=0,skipped=0;
        var numbers=new Dictionary<string,ProfileRow>();
        foreach(var r in rows)
        {
            var phone=Normalize(r.Raw);
            if(numbers.TryGetValue(phone,out var prior))
            {
                if((prior with{Raw=r.Raw})!=r)throw new ArgumentException("表格内相同号码的资料不一致："+phone);
                skipped++;continue;
            }
            numbers.Add(phone,r);
            if(Excluded(db,phone)){skipped++;continue;}
            if(Run(db,"""
                INSERT INTO customer(raw,phone,name,profession,city,age,investor,years,notes,active,vip)
                VALUES($p0,$p1,$p2,$p3,$p4,$p5,$p6,$p7,$p8,$p9,$p10) ON CONFLICT(phone) DO NOTHING
                """,r.Raw,phone,r.Name,r.Job,r.City,r.Age,r.Investor,r.Years,r.Notes,r.Active,r.Vip)>0)
            {
                FirstSource(db,phone,"表格导入");
                Run(db,"UPDATE customer_ops SET channel=$p1,source_page=$p2,assistant=$p3,stage=$p4 WHERE customer_id=(SELECT id FROM customer WHERE phone=$p0)",
                    phone,r.Channel,r.Page,r.Assistant,r.Stage);
                added++;continue;
            }
            if(!fill){skipped++;continue;}
            bool changed=false;
            var id=Convert.ToInt32(Scalar(db,"SELECT id FROM customer WHERE phone=$p0",phone));
            foreach(var (column,value,label) in new (string,object?,string)[]{("name",r.Name,"姓名"),("profession",r.Job,"职业"),
                ("city",r.City,"城市"),("age",r.Age,"年龄"),("investor",r.Investor,"是否股民"),("years",r.Years,"投资年限"),("notes",r.Notes,"备注")})
            {
                if(value==null||value is "")continue;
                if(Run(db,$"UPDATE customer SET {column}=$p0 WHERE id=$p1 AND ({column} IS NULL OR {column}='')",value,id)==0)continue;
                RecordHistory(db,id,"表格补全 · "+label,value.ToString()!);changed=true;
            }
            foreach(var (column,value,label) in new[]{("channel",r.Channel,"渠道"),("source_page",r.Page,"页面"),
                ("assistant",r.Assistant,"助理"),("stage",r.Stage,"客户阶段")})
            {
                if(value==""||Run(db,$"UPDATE customer_ops SET {column}=$p0 WHERE customer_id=$p1 AND {column}=''",value,id)==0)continue;
                RecordHistory(db,id,"表格补全 · "+label,value);changed=true;
            }
            if(changed)filled++;else skipped++;
        }
        return new ImportResult(added,filled,skipped);
    }
}
