using System;
using System.IO;
using System.Linq;
using Microsoft.Data.Sqlite;

namespace WSNexus;

internal sealed partial class CrmStore
{
    internal const int MediaLimit=8*1024*1024;
    private const string PrivateMediaSchema="""
        CREATE TABLE private_media(message_id INTEGER PRIMARY KEY REFERENCES message(id) ON DELETE CASCADE,
          kind TEXT NOT NULL CHECK(kind IN ('image','document','audio')),name TEXT NOT NULL,mime TEXT NOT NULL,
          payload BLOB NOT NULL CHECK(length(payload) BETWEEN 1 AND 8388608));
        CREATE TRIGGER clear_private_media AFTER UPDATE OF body ON message WHEN NEW.body='' BEGIN
          DELETE FROM private_media WHERE message_id=NEW.id;
        END;
        PRAGMA user_version=18;
        """;
    private static bool ReceiveMediaEnabled(SqliteConnection db,string account)=>Equals(Scalar(db,
        "SELECT COALESCE((SELECT value FROM preference WHERE name=$p0),(SELECT value FROM preference WHERE name=$p1),'0')",
        "ws.private.media/"+account,"ws.third/"+account),"1");
    internal bool ReceiveMediaEnabled(string account){using var db=Open(readOnly:true);return ReceiveMediaEnabled(db,account);}
    internal void SetReceiveMedia(string account,bool enabled)=>Write(db=>{
        RequireRole(db,account,"普通 WS");
        Run(db,"INSERT OR REPLACE INTO preference VALUES($p0,$p1)","ws.private.media/"+account,enabled?"1":"0");
        Audit(db,enabled?"接收私聊附件":"暂停接收私聊附件",account);
    });
    private static bool MediaAllowed(SqliteConnection db,string account,string phone)
    {
        RequireRole(db,account,"普通 WS");
        return Normalize(phone)==phone && !Excluded(db,phone) &&
            ReceiveMediaEnabled(db,account) &&
            (AutoPrivate(db,account) || Scalar(db,"SELECT 1 FROM private_chat_scope WHERE account=$p0 AND phone=$p1",account,phone)!=null);
    }
    internal bool ShouldFetchMedia(string account,string phone,string key)
    {
        using var db=Open(readOnly:true);
        return MediaAllowed(db,account,phone) && Scalar(db,"SELECT 1 FROM message WHERE account=$p0 AND phone=$p1 AND source_id=$p2",account,phone,"WS-MEDIA/"+key)==null;
    }
    internal static string MediaName(string name,string kind){
        var clean=new string(Path.GetFileName(name).Where(c=>!char.IsControl(c) && char.GetUnicodeCategory(c)!=System.Globalization.UnicodeCategory.Format && !Path.GetInvalidFileNameChars().Contains(c)).Take(140).ToArray()).Trim().TrimEnd('.');
        return clean.Length>0?clean:kind switch{"image"=>"图片","audio"=>"语音",_=>"附件"};
    }
    internal int StorePrivateMedia(string account,string phone,string key,bool outgoing,long at,string kind,string name,string mime,byte[] bytes,bool localSend=false,bool notify=false,string caption="")
    {
        if(caption.Length>2048 || key.Length is <1 or >160 || bytes.Length is <1 or >MediaLimit || kind is not ("image" or "document" or "audio") ||
           mime.Length is 0 or >120 || mime.Any(char.IsControl) || (localSend && !outgoing))throw new InvalidDataException("附件格式或大小不受支持。");
        var safeName=MediaName(name,kind);
        var label=kind switch{"image"=>"图片","audio"=>"语音",_ when mime.StartsWith("video/",StringComparison.OrdinalIgnoreCase)=>"视频",_=>"文件"};
        int added=0;
        Write(db=>{
            if(localSend)CheckPrivatePeer(db,account,phone);
            else{
                if(!MediaAllowed(db,account,phone))return;
                Run(db,"INSERT OR IGNORE INTO private_chat_scope VALUES($p0,$p1)",account,phone);
            }
            added=Run(db,"INSERT INTO message(account,source_id,phone,body,at,direction) VALUES($p0,$p1,$p2,$p3,$p4,$p5) ON CONFLICT(account,phone,source_id) DO NOTHING",
                account,"WS-MEDIA/"+key,phone,label+" · "+safeName+(string.IsNullOrWhiteSpace(caption)?"":"\n"+caption.Trim()),DateTimeOffset.FromUnixTimeSeconds(at).ToUniversalTime().ToString("O"),outgoing?"发件":"收件");
            if(added!=0)Run(db,"INSERT INTO private_media VALUES(last_insert_rowid(),$p0,$p1,$p2,$p3)",kind,safeName,mime,bytes);
            if(added>0 && notify && !outgoing)AddPrivateUnread(db,account,phone,"WS-MEDIA/"+key);
        });
        if(added>0 && notify && !outgoing)UnreadChanged?.Invoke(account,phone,true);
        return added;
    }
    internal byte[] MediaBytes(string account,string phone,string key)
    {
        using var db=Open(readOnly:true);CheckPrivatePeer(db,account,phone);
        return Scalar(db,"SELECT p.payload FROM message m JOIN private_media p ON m.id=p.message_id WHERE m.account=$p0 AND m.phone=$p1 AND m.source_id=$p2 AND m.body<>''",account,phone,key) as byte[] ??
            throw new InvalidDataException("此会话中没有可用的附件。");
    }
}
