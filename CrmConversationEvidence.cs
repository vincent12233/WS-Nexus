using System;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;

namespace WSNexus;

internal sealed partial class CrmStore
{
    private const string ConversationEvidenceSchema="""
        CREATE TABLE suggestion_context(suggestion_id INTEGER PRIMARY KEY REFERENCES suggestion(id) ON DELETE CASCADE,
            question_id INTEGER NOT NULL REFERENCES message(id),question_at TEXT NOT NULL);
        CREATE INDEX context_question ON suggestion_context(question_id);
        CREATE INDEX msg_conversation_time ON message(account,phone,at,id);
        PRAGMA user_version=12;
        """;
    private const string Number=@"(?:[0-9]{1,3}|[一二两三四五六七八九]?十[一二三四五六七八九]?|[零一二两三四五六七八九])";
    private static readonly Regex ShortAnswer=new(@"^(?:(?:大约|大概|差不多|已经|有)\s*)?(?<n>"+Number+@")\s*(?<unit>年|岁)?(?:多|左右|出头)?(?:了|啦)?[。.!！]?$",RegexOptions.CultureInvariant);
    private const string AskDuration=@"(?:多久|多长时间|多少年|几年|多少时间|多少年头)";
    private const string AskInvestment=@"(?:做投资|投资|炒股|做股票|买股票|做单|交易|入行|这一行|这行)";
    private static readonly Regex InvestmentQuestion=new(@"(?:"+AskInvestment+@"[\s\S]{0,24}?"+AskDuration+@"|"+AskDuration+@"[\s\S]{0,18}?"+AskInvestment+@")");
    private static readonly Regex AgeQuestion=new(@"(?:几岁|多大岁数|多大年纪|多少岁|年龄多大|贵庚|哪年出生|哪一年出生|(?:你|您|今年|现在)\s*多大)");
    private static readonly Regex OwnInvestment=new(@"^我(?:做投资|投资|炒股)(?:已经|有|了)?\s*(?<n>"+Number+@")\s*年(?:了)?[。.!！]?$");
    private static int ParseYears(string text)
    {
        if(int.TryParse(text,NumberStyles.None,CultureInfo.InvariantCulture,out int n))return n;
        int Digit(char c)=>c=='两'?2:"零一二三四五六七八九".IndexOf(c);
        int ten=text.IndexOf('十');
        return ten<0?Digit(text[0]):(ten==0?1:Digit(text[0]))*10+(ten==text.Length-1?0:Digit(text[^1]));
    }

    // Insertion, late history and edits affect answers at the changed time and at its immediate successor.
    private static void ReconcileNeighbors(SqliteConnection db,string account,string phone,string at)
    {
        using var cmd=Command(db,"""
            SELECT id,body,at FROM message WHERE account=$p0 AND phone=$p1 AND direction='收件'
            AND at IN($p2,(SELECT MIN(at) FROM message WHERE account=$p0 AND phone=$p1 AND at>$p2))
            """,account,phone,at);
        foreach(var row in ReadRows(cmd))AnalyzeAnswer(db,account,phone,row);
    }

    private static void AnalyzeAnswer(SqliteConnection db,string account,string phone,string[] row)
    {
        long answer=long.Parse(row[0],CultureInfo.InvariantCulture);
        string body=row[1].Trim();
        var shortAnswer=body.Length<=32?ShortAnswer.Match(body):Match.Empty;
        if(!shortAnswer.Success)return;
        string? field=null,value=null;
        long? question=null;
        string? questionAt=null;
        if(Equals(Scalar(db,"SELECT count(*) FROM message WHERE account=$p0 AND phone=$p1 AND at=$p2",account,phone,row[2]),1L)){
            // A short answer follows the nearest question; agent filler lines may sit between them.
            using var cmd=Command(db,"SELECT id,at,direction,body FROM message WHERE account=$p0 AND phone=$p1 AND at<$p2 ORDER BY at DESC,id DESC LIMIT 8",account,phone,row[2]);
            string? prompt=null,askedId=null,askedAt=null;
            var answeredAt=DateTimeOffset.Parse(row[2],CultureInfo.InvariantCulture);
            foreach(var prior in ReadRows(cmd)){
                if(prior[2]!="发件")break;
                if(answeredAt-DateTimeOffset.Parse(prior[1],CultureInfo.InvariantCulture)>TimeSpan.FromDays(1))break;
                string candidate=prior[3].Trim();
                if(candidate.Length>80 || !(InvestmentQuestion.IsMatch(candidate) || AgeQuestion.IsMatch(candidate)))continue;
                prompt=candidate;askedId=prior[0];askedAt=prior[1];break;
            }
            if(prompt!=null){
                string unit=shortAnswer.Groups["unit"].Value;
                if(unit!="岁" && InvestmentQuestion.IsMatch(prompt))field="投资年限";
                else if(unit!="年" && AgeQuestion.IsMatch(prompt))field="年龄";
                int n=ParseYears(shortAnswer.Groups["n"].Value);
                if(field!=null && n is >=0 and <=120){
                    question=long.Parse(askedId!,CultureInfo.InvariantCulture);
                    questionAt=askedAt;
                    value=n.ToString(CultureInfo.InvariantCulture);
                }
            }
        }
        Run(db,"""
            UPDATE suggestion SET status='原文已更新' WHERE message_id=$p0 AND status='待审核' AND id IN
              (SELECT suggestion_id FROM suggestion_context WHERE question_id IS NOT $p1 OR suggestion.field IS NOT $p2 OR suggestion.value IS NOT $p3 OR question_at IS NOT $p4)
            """,answer,question,field,value,questionAt);
        if(question==null)return;
        SaveSuggestion(db,answer,field!,value!);
        Run(db,"""
            INSERT INTO suggestion_context(suggestion_id,question_id,question_at)
            SELECT id,$p3,$p4 FROM suggestion WHERE message_id=$p0 AND field=$p1 AND value=$p2 AND status='待审核'
            ON CONFLICT(suggestion_id) DO UPDATE SET question_id=excluded.question_id,question_at=excluded.question_at
            """,answer,field,value,question,questionAt);
    }
    private static void SaveSuggestion(SqliteConnection db,long message,string field,string value)=>Run(db,"""
        INSERT INTO suggestion(message_id,field,value) VALUES($p0,$p1,$p2)
        ON CONFLICT(message_id,field,value) DO UPDATE SET status='待审核' WHERE suggestion.status='原文已更新'
        """,message,field,value);

    internal void AnalyzeStoredConversation(string account,string phone)=>Write(db=>{
        if(Scalar(db,LinkedAccountQuery+" AND m.account=$p1 LIMIT 1",phone,account)==null)
            throw new InvalidOperationException("此账号下的私聊不可用。");
        long last=0;
        while(true){
            using var cmd=Command(db,"SELECT id,body,at FROM message WHERE account=$p0 AND phone=$p1 AND direction='收件' AND id>$p2 ORDER BY id LIMIT 200",account,phone,last);
            var rows=ReadRows(cmd);if(rows.Length==0)break;
            foreach(var row in rows){last=long.Parse(row[0],CultureInfo.InvariantCulture);Propose(db,last,row[1]);AnalyzeAnswer(db,account,phone,row);}
        }
        Audit(db,"分析本地历史问答",account);
    });
}
