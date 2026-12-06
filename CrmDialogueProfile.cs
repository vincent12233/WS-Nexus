using System;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace WSNexus;

internal sealed partial class CrmStore
{
    internal sealed record DialogueTurn(long Id,string Direction,string At,string Body);
    // Only local text is sent to the model; media and attachment names stay on this machine.
    internal DialogueTurn[] DialogueTranscript(string account,string phone,int limit=40)=>Query("""
        SELECT id,direction,at,body FROM (
          SELECT m.id,m.direction,m.at,m.body FROM message m
          WHERE m.account=$p0 AND m.phone=$p1 AND m.body<>''
            AND NOT EXISTS(SELECT 1 FROM private_media p WHERE p.message_id=m.id)
          ORDER BY m.at DESC,m.id DESC LIMIT $p2)
        ORDER BY 3,1
        """,account,phone,limit)
        .Select(r=>new DialogueTurn(long.Parse(r[0],CultureInfo.InvariantCulture),r[1],r[2],r[3])).ToArray();

    internal string DialoguePrompt(string account,string phone,int limit=40)=>string.Join("\n",DialogueTranscript(account,phone,limit).Select(t=>
        "#"+t.Id.ToString(CultureInfo.InvariantCulture)+" "+(t.Direction=="发件"?"客服":"客户")+" "+
        (DateTimeOffset.TryParse(t.At,CultureInfo.InvariantCulture,out var at)?at.ToLocalTime().ToString("yyyy-MM-dd HH:mm"):t.At)+" "+
        t.Body.ReplaceLineEndings(" ")));

    private static string DialogueMark(string account,string phone)=>"chat.ai/"+account+"/"+phone;
    // The workbench analyzes each conversation once per new incoming tail, without asking the operator to start it.
    internal long DialoguePendingThrough(string account,string phone)=>
        long.TryParse(Query("SELECT COALESCE(MAX(id),0) FROM message WHERE account=$p0 AND phone=$p1 AND direction='收件' AND body<>''",
            account,phone)[0][0],CultureInfo.InvariantCulture,out var id)?id:0;
    internal long DialogueAnalyzedThrough(string account,string phone)=>
        long.TryParse(Preference(DialogueMark(account,phone),""),CultureInfo.InvariantCulture,out var id)?id:0;
    internal void MarkDialogueAnalyzed(string account,string phone,long through)
    {
        if(through<=0)return;
        Write(db=>Run(db,"INSERT OR REPLACE INTO preference VALUES($p0,$p1)",DialogueMark(account,phone),through.ToString(CultureInfo.InvariantCulture)));
    }

    // A dialogue-level suggestion cites the customer's own answer so review keeps the original source.
    internal int AddDialogueSuggestions(string account,string phone,string result)
    {
        using var doc=JsonDocument.Parse(result);
        JsonElement list=doc.RootElement;
        if(list.ValueKind==JsonValueKind.Object && list.TryGetProperty("建议",out var inner))list=inner;
        if(list.ValueKind!=JsonValueKind.Array)throw new ArgumentException("模型结果必须为建议数组。");
        int count=0;
        Write(db=>{
            RequireRole(db,account,"普通 WS");
            foreach(var item in list.EnumerateArray())
            {
                if(item.ValueKind!=JsonValueKind.Object)continue;
                if(!TryId(item,out long id))continue;
                string field=Field(item,"field"),value=Field(item,"value").Trim();
                if(field is not ("职业" or "城市" or "年龄" or "投资年限") || value.Length is 0 or >60)continue;
                if(field is "年龄" or "投资年限" && (!int.TryParse(value,out var n)||n<0||n>120))continue;
                if(Scalar(db,"SELECT 1 FROM message WHERE id=$p0 AND account=$p1 AND phone=$p2 AND direction='收件'",id,account,phone)==null)continue;
                count+=Run(db,"INSERT OR IGNORE INTO suggestion(message_id,field,value) VALUES($p0,$p1,$p2)",id,field,value);
            }
            Audit(db,"模型对话补档",account+" / "+phone+" / "+count+" 项");
        });
        return count;
    }
    private static bool TryId(JsonElement item,out long id)
    {
        id=0;
        if(!item.TryGetProperty("id",out var raw))return false;
        return raw.ValueKind switch{
            JsonValueKind.Number=>raw.TryGetInt64(out id),
            JsonValueKind.String=>long.TryParse(raw.GetString(),NumberStyles.Integer,CultureInfo.InvariantCulture,out id),
            _=>false};
    }
    private static string Field(JsonElement item,string name)=>item.TryGetProperty(name,out var value) && value.ValueKind==JsonValueKind.String?value.GetString()??"":"";
}
