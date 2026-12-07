using System;
using System.Collections.Generic;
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
    internal sealed record DialogueTask(string Account,string Phone,long Through);
    // Every collected one-to-one conversation whose latest incoming text has not been analyzed yet.
    // The workbench sweeps this list in the background, so collecting history is enough to get suggestions.
    internal DialogueTask[] DialogueQueue(int limit=8)=>Query("""
        SELECT s.account,s.phone,MAX(m.id)
        FROM private_chat_scope s
        JOIN account a ON a.name=s.account AND a.kind='普通 WS'
        JOIN message m ON m.account=s.account AND m.phone=s.phone AND m.direction='收件' AND m.body<>''
        WHERE NOT EXISTS(SELECT 1 FROM disabled_account d WHERE d.name=s.account)
          AND NOT EXISTS(SELECT 1 FROM customer p JOIN archived ar ON ar.customer_id=p.id WHERE p.phone=s.phone)
        GROUP BY s.account,s.phone
        HAVING MAX(m.id) > COALESCE((SELECT CAST(value AS INTEGER) FROM preference p
            WHERE p.name='chat.ai/'||s.account||'/'||s.phone),0)
        ORDER BY MAX(m.id) DESC LIMIT $p0
        """,limit)
        .Select(r=>new DialogueTask(r[0],r[1],long.Parse(r[2],CultureInfo.InvariantCulture))).ToArray();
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

    // Applies the customer's own answers to empty profile fields without opening a review dialog.
    // An existing value is never overwritten, and suggestions without a profile stay in the queue,
    // so automation cannot replace a verified field or invent a customer.
    internal (int Applied,int Held) AutoApplyDialogue(string account,string phone)
    {
        int applied=0,held=0;
        Write(db=>{
            RequireRole(db,account,"普通 WS");
            List<(long Id,string Field,string Value,long Message,int Customer,string Current)> rows=[];
            using(var cmd=Command(db,"""
                SELECT s.id,s.field,s.value,m.id,c.id,c.city,c.profession,c.age,c.years
                FROM suggestion s JOIN message m ON m.id=s.message_id
                JOIN customer c ON c.phone=m.phone
                WHERE s.status='待审核' AND m.account=$p0 AND m.phone=$p1
                ORDER BY s.field,m.at DESC,m.id DESC,s.id DESC
                """,account,phone))
            using(var r=cmd.ExecuteReader())
                while(r.Read()){
                    string field=r.GetString(1);
                    string current=field switch{
                        "城市"=>r.IsDBNull(5)?"":r.GetString(5),
                        "职业"=>r.IsDBNull(6)?"":r.GetString(6),
                        "年龄"=>r.IsDBNull(7)?"":r.GetString(7),
                        "投资年限"=>r.IsDBNull(8)?"":r.GetString(8),
                        _=>""};
                    rows.Add((r.GetInt64(0),field,r.GetString(2),r.GetInt64(3),r.GetInt32(4),current));
                }
            var appliedValues=new Dictionary<string,string>();
            foreach(var row in rows){
                string? column=row.Field switch{"城市"=>"city","职业"=>"profession","年龄"=>"age","投资年限"=>"years",_=>null};
                if(column==null)continue;
                if(row.Current.Length>0){held++;continue;}
                if(appliedValues.TryGetValue(row.Field,out var already)){
                    // The same answer from another message is already in the profile; clear the duplicate.
                    if(already==row.Value)Run(db,"UPDATE suggestion SET status='已采纳' WHERE id=$p0",row.Id);
                    else held++;
                    continue;
                }
                try{CheckMessageUse(db,row.Message);}catch(InvalidOperationException){continue;}
                if(Run(db,$"UPDATE customer SET {column}=$p0 WHERE id=$p1 AND ({column} IS NULL OR {column}='')",row.Value,row.Customer)!=1){held++;continue;}
                Run(db,"UPDATE suggestion SET status='已采纳' WHERE id=$p0",row.Id);
                RecordHistory(db,row.Customer,"自动补档 · "+row.Field,row.Value+" / 建议编号 "+row.Id);
                appliedValues[row.Field]=row.Value;
                applied++;
            }
            if(applied>0||held>0)Audit(db,"自动应用补档建议",account+" / "+phone+" / 写入 "+applied+" 项 / 待核对 "+held+" 项");
        });
        return(applied,held);
    }
}
