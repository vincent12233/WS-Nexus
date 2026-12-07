using System;
using System.Linq;
using Microsoft.Data.Sqlite;

namespace WSNexus;

// Message-level actions. A quote keeps the original source id, a deletion keeps the row so both sides
// can show the placeholder, and a reaction is one row per person per message.
internal sealed partial class CrmStore
{
    internal const string ReactionMine="我";
    private const string MessageActionsSchema="""
        ALTER TABLE message ADD COLUMN reply_to TEXT NOT NULL DEFAULT '';
        ALTER TABLE message ADD COLUMN deleted_at TEXT NOT NULL DEFAULT '';
        ALTER TABLE message ADD COLUMN deleted_scope TEXT NOT NULL DEFAULT '';
        ALTER TABLE message ADD COLUMN edited_at TEXT NOT NULL DEFAULT '';
        ALTER TABLE message ADD COLUMN starred INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE message ADD COLUMN forwarded INTEGER NOT NULL DEFAULT 0;
        CREATE TABLE reaction(message_id INTEGER NOT NULL REFERENCES message,author TEXT NOT NULL,emoji TEXT NOT NULL,at TEXT NOT NULL,
            PRIMARY KEY(message_id,author)) WITHOUT ROWID;
        PRAGMA user_version=31;
        """;

    // Callers pass either the transport id or the stored source id; both name the same row.
    private static string SourceKey(string key)=>key.StartsWith("WS-CHAT/",StringComparison.Ordinal) ||
        key.StartsWith("WS-MEDIA/",StringComparison.Ordinal)?key:"WS-CHAT/"+key;

    private static long MessageId(SqliteConnection db,string account,string phone,string key)
    {
        key=SourceKey(key);
        var id=Scalar(db,"SELECT id FROM message WHERE account=$p0 AND phone=$p1 AND source_id=$p2",account,phone,key)
            ?? throw new InvalidOperationException("这条消息已不可用，请刷新会话。");
        return Convert.ToInt64(id);
    }

    internal void SetMessageReply(string account,string phone,string key,string replyTo)=>Write(db=>{
        CheckPrivatePeer(db,account,phone);
        Run(db,"UPDATE message SET reply_to=$p0 WHERE account=$p1 AND phone=$p2 AND source_id=$p3",
            SourceKey(replyTo),account,phone,SourceKey(key));
    });

    internal void SetMessageForwarded(string account,string phone,string key)=>Write(db=>{
        CheckPrivatePeer(db,account,phone);
        Run(db,"UPDATE message SET forwarded=1 WHERE account=$p0 AND phone=$p1 AND source_id=$p2",account,phone,SourceKey(key));
    });

    internal void SetMessageStar(string account,string phone,string key,bool starred)=>Write(db=>{
        CheckPrivatePeer(db,account,phone);
        if(Run(db,"UPDATE message SET starred=$p0 WHERE account=$p1 AND phone=$p2 AND source_id=$p3",starred?1:0,account,phone,SourceKey(key))!=1)
            throw new InvalidOperationException("这条消息已不可用，请刷新会话。");
    });

    // "仅本机" hides a message everywhere this workspace shows it. "所有设备" is offered only in a
    // synthetic workspace, because revoking a message on the phone needs bridge support.
    internal void DeleteMessage(string account,string phone,string key,bool everyone)=>Write(db=>{
        CheckPrivatePeer(db,account,phone);
        var id=MessageId(db,account,phone,key);
        string direction=Scalar(db,"SELECT direction FROM message WHERE id=$p0",id) as string ?? "";
        if(everyone && direction!="发件")throw new InvalidOperationException("只能撤回自己发送的消息。");
        Run(db,"UPDATE message SET deleted_at=$p0,deleted_scope=$p1 WHERE id=$p2",Now,everyone?"所有设备":"仅本机",id);
        Run(db,"DELETE FROM suggestion WHERE message_id=$p0 AND status='待审核'",id);
        Run(db,"DELETE FROM reaction WHERE message_id=$p0",id);
        Audit(db,everyone?"撤回消息":"删除本机消息",account+" / "+phone);
    });

    internal void EditMessage(string account,string phone,string key,string body)=>Write(db=>{
        CheckPrivatePeer(db,account,phone);
        var id=MessageId(db,account,phone,key);
        string text=body.Trim();
        if(text.Length is <1 or >16000)throw new ArgumentException("请输入 1 至 16000 个字符。");
        if(Scalar(db,"SELECT deleted_at FROM message WHERE id=$p0",id) as string is {Length:>0})
            throw new InvalidOperationException("已删除的消息不能再编辑。");
        if(Scalar(db,"SELECT 1 FROM message WHERE id=$p0 AND direction='发件'",id)==null)
            throw new InvalidOperationException("只能编辑自己发送的消息。");
        Run(db,"UPDATE message SET body=$p0,edited_at=$p1 WHERE id=$p2",text,Now,id);
        Run(db,"DELETE FROM reaction WHERE message_id=$p0",id);
        Audit(db,"编辑消息",account+" / "+phone);
    });

    // One emoji per person per message; choosing the same emoji again removes it.
    internal bool ToggleReaction(string account,string phone,string key,string emoji)
    {
        bool added=false;
        Write(db=>{
            CheckPrivatePeer(db,account,phone);
            var id=MessageId(db,account,phone,key);
            if(Scalar(db,"SELECT deleted_at FROM message WHERE id=$p0",id) as string is {Length:>0})
                throw new InvalidOperationException("已删除的消息不能回应。");
            if(emoji.Length is 0 or >8 || emoji.Any(char.IsControl))throw new ArgumentException("表情无效。");
            var current=Scalar(db,"SELECT emoji FROM reaction WHERE message_id=$p0 AND author=$p1",id,ReactionMine) as string;
            if(current==emoji){
                Run(db,"DELETE FROM reaction WHERE message_id=$p0 AND author=$p1",id,ReactionMine);
                added=false;
                return;
            }
            Run(db,"INSERT INTO reaction(message_id,author,emoji,at) VALUES($p0,$p1,$p2,$p3) ON CONFLICT(message_id,author) DO UPDATE SET emoji=excluded.emoji,at=excluded.at",
                id,ReactionMine,emoji,Now);
            added=true;
        });
        return added;
    }

    internal void RemoveReaction(string account,string phone,string key)=>Write(db=>{
        CheckPrivatePeer(db,account,phone);
        Run(db,"DELETE FROM reaction WHERE message_id=(SELECT id FROM message WHERE account=$p0 AND phone=$p1 AND source_id=$p2) AND author=$p3",
            account,phone,SourceKey(key),ReactionMine);
    });

    // The quoted body is read at render time so an edit or deletion of the original shows through.
    internal DeskMessage? QuotedMessage(string account,string phone,string key)
    {
        var rows=Query(DeskRows+"AND m.source_id=$p2 LIMIT 1",account,phone,key);
        return rows.Length==0?null:DeskRow(rows[0]);
    }

    // One query for every quote in the rendered window instead of one per bubble.
    internal System.Collections.Generic.Dictionary<string,(string Author,string Text)> ReplyPreviews(
        string account,string phone,string[] keys)
    {
        var wanted=keys.Where(k=>k.Length>0).Select(SourceKey).Distinct().ToArray();
        var result=new System.Collections.Generic.Dictionary<string,(string,string)>(StringComparer.Ordinal);
        if(wanted.Length==0)return result;
        var values=new object?[wanted.Length+2];
        values[0]=account;values[1]=phone;
        var placeholders=new string[wanted.Length];
        for(int i=0;i<wanted.Length;i++){values[i+2]=wanted[i];placeholders[i]="$p"+(i+2);}
        var rows=Query("""
            SELECT source_id,body,direction,deleted_at FROM message
            WHERE account=$p0 AND phone=$p1 AND source_id IN(
            """+string.Join(",",placeholders)+")",values);
        foreach(var row in rows){
            string author=row[2]=="发件"?"我":"对方";
            string text=row[3].Length>0?"原消息已删除":row[1];
            if(text.Length>90)text=text[..90]+"…";
            result[row[0]]=(author,text);
        }
        return result;
    }
}
