using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace WSNexus;

internal sealed partial class CrmStore
{
    internal sealed record RetentionPlan(string Account,string Before,string Stamp,int Eligible,int Protected);
    internal RetentionPlan PreviewRetention(string account,DateTimeOffset before)
    {
        using var db=Open();
        return InspectRetention(db,account,before.ToUniversalTime().ToString("O"));
    }
    private static RetentionPlan InspectRetention(SqliteConnection db,string account,string before)
    {
        using var cmd=Command(db,"""
            SELECT m.id,m.at,m.body,(EXISTS(SELECT 1 FROM suggestion s WHERE s.message_id=m.id AND s.status='待审核') OR EXISTS(SELECT 1 FROM suggestion_context x JOIN suggestion s ON s.id=x.suggestion_id WHERE x.question_id=m.id AND s.status='待审核'))
            FROM message m WHERE m.account=$p0 AND m.at<$p1 AND m.body<>'' ORDER BY m.id
            """,account,before);
        using var r=cmd.ExecuteReader();using var digest=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        int eligible=0,held=0;
        while(r.Read())
        {
            bool protect=r.GetBoolean(3);
            if(protect)held++;else eligible++;
            digest.AppendData(JsonSerializer.SerializeToUtf8Bytes(new object[]{r.GetInt64(0),r.GetString(1),r.GetString(2),protect}));
        }
        return new(account,before,Convert.ToHexString(digest.GetHashAndReset()),eligible,held);
    }
    internal void ClearExpired(RetentionPlan plan)=>Write(db=>{
        if(plan!=InspectRetention(db,plan.Account,plan.Before))throw new InvalidOperationException("消息范围或审核状态已变化，请重新预览。");
        if(plan.Eligible==0)return;
        Run(db,"""
            INSERT INTO cleared_message
            SELECT m.id,$p2 FROM message m WHERE m.account=$p0 AND m.at<$p1 AND m.body<>''
            AND NOT (EXISTS(SELECT 1 FROM suggestion s WHERE s.message_id=m.id AND s.status='待审核') OR EXISTS(SELECT 1 FROM suggestion_context x JOIN suggestion s ON s.id=x.suggestion_id WHERE x.question_id=m.id AND s.status='待审核'))
            """,plan.Account,plan.Before,Now);
        // Summaries can include text from another message in the conversation.
        Run(db,"""
            DELETE FROM model_output WHERE message_id IN (SELECT message_id FROM cleared_message)
            OR (action='会话摘要' AND message_id IN (SELECT m.id FROM message m JOIN message old ON old.account=m.account AND old.phone=m.phone
             JOIN cleared_message t ON t.message_id=old.id WHERE m.account=$p0));
            UPDATE message SET body='' WHERE body<>'' AND id IN (SELECT message_id FROM cleared_message);
            """,plan.Account);
        Audit(db,"清理到期私聊",plan.Account+" / "+plan.Before+" / "+plan.Eligible+" 条");
    });
    private const string ContextSql="""
        SELECT direction,body FROM (SELECT id,at,direction,body FROM message WHERE account=$p0 AND phone=$p1 AND body<>'' ORDER BY at DESC,id DESC LIMIT 20)
        ORDER BY at,id
        """;
    private static string ConversationContext(SqliteConnection db,string account,string phone)
    {
        using var cmd=Command(db,ContextSql,account,phone);using var r=cmd.ExecuteReader();
        var lines=new List<string>();while(r.Read())lines.Add(r.GetString(0)+" / "+r.GetString(1));
        return string.Join("\n",lines);
    }
    internal string ConversationContext(string account,string phone)
    {
        using var db=Open();return ConversationContext(db,account,phone);
    }
    private static void CheckMessageUse(SqliteConnection db,long id)
    {
        RequireRole(db,Scalar(db,"SELECT account FROM message WHERE id=$p0",id) as string ?? "","普通 WS");
        var phone=Scalar(db,"SELECT phone FROM message WHERE id=$p0 AND body<>''",id) as string;
        if(phone==null || Excluded(db,phone))
            throw new InvalidOperationException("此消息已清理或其号码已排除。");
    }
    internal void CheckMessageUse(long id){using var db=Open();CheckMessageUse(db,id);}
}
