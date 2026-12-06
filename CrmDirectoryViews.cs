using System;
using System.Linq;
using System.Text.Json;

namespace WSNexus;

internal enum DirectoryFollowUp { Any,Pending,Overdue,Unrecorded }

internal sealed record DirectoryFilters(string Channel,string Owner,string Assistant,DirectoryFollowUp FollowUp=DirectoryFollowUp.Any)
{
    internal static readonly DirectoryFilters Any=new("","","");
    internal static readonly string[] FollowUpLabels=["全部客户","有待跟进任务","有逾期任务","尚无回访记录"];
    internal string Caption=>string.Join(" · ",new[]{Channel.Length>0?"渠道 "+Channel:"",Owner.Length>0?"负责人 "+Owner:"",Assistant.Length>0?"助理 "+Assistant:"",FollowUp==DirectoryFollowUp.Any?"":FollowUpLabels[(int)FollowUp]}.Where(s=>s.Length>0));
}

internal sealed record DirectoryView(Section Category,string Query,int Investor,int Sort,DirectoryFilters Attribution,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] DirectoryScope? Scope=null,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? LedgerState=null);
internal sealed record NamedDirectoryView(string Name,DirectoryView View)
{
    public override string ToString()=>Name;
}

internal sealed partial class CrmStore
{
    private const string ViewPrefix="directory.view/";
    internal NamedDirectoryView[] DirectoryViews()=>Query("SELECT substr(name,length($p0)+1),value FROM preference WHERE instr(name,$p0)=1 ORDER BY name COLLATE NOCASE,name",ViewPrefix)
        .Select(row=>new NamedDirectoryView(row[0],JsonSerializer.Deserialize<DirectoryView>(row[1])??throw new InvalidOperationException("名单视图配置无效。"))).ToArray();

    internal void AddDirectoryView(string name,DirectoryView view)
    {
        name=name.Trim();
        if(name.Length is 0 or >64)throw new ArgumentException("视图名称需为 1 到 64 个字符。");
        Write(db=>{
            if(Run(db,"INSERT INTO preference(name,value) VALUES($p0,$p1) ON CONFLICT(name) DO NOTHING",ViewPrefix+name,JsonSerializer.Serialize(view))!=1)
                throw new ArgumentException("此名称已使用，请换一个名称。");
        });
    }
    internal void RemoveDirectoryView(NamedDirectoryView saved)=>Write(db=>{
        if(Run(db,"DELETE FROM preference WHERE name=$p0 AND value=$p1",ViewPrefix+saved.Name,JsonSerializer.Serialize(saved.View))!=1)
            throw new InvalidOperationException("此视图已变更，请重新打开。");
    });
}
