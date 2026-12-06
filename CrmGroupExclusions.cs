using System;
using System.Collections.Generic;
using System.Linq;

namespace WSNexus;

internal sealed partial class CrmStore
{
    private const string GroupExclusionSchema = """
        CREATE TABLE group_exclusion(account TEXT NOT NULL REFERENCES account(name), phone TEXT NOT NULL,
            PRIMARY KEY(account,phone)) WITHOUT ROWID;
        CREATE TABLE excluded_join_event(account TEXT NOT NULL REFERENCES account(name),group_id TEXT NOT NULL,
            event_id TEXT NOT NULL,phone TEXT NOT NULL,kind TEXT NOT NULL,at TEXT NOT NULL,
            PRIMARY KEY(account,group_id,event_id)) WITHOUT ROWID;
        PRAGMA user_version=13;
        """;
    internal sealed record ExclusionPreview(string[] Add,int Duplicate,int Invalid);
    internal string[] GroupExclusions(string account)
    {
        using var db=Open();
        RequireRole(db,account,"专用 WS");
        return Query("SELECT phone FROM group_exclusion WHERE account=$p0 ORDER BY phone",account).Select(row=>row[0]).ToArray();
    }
    internal ExclusionPreview PreviewGroupExclusions(string account,IEnumerable<string> raw)
    {
        var known=GroupExclusions(account).ToHashSet(StringComparer.Ordinal);
        var add=new List<string>();
        int duplicate=0,invalid=0,count=0;
        foreach(var value in raw)
        {
            if(++count>10000)throw new ArgumentException("每批最多导入 10,000 个号码。");
            try
            {
                string phone=Normalize(value);
                if(known.Add(phone))add.Add(phone);else duplicate++;
            }
            catch(ArgumentException){invalid++;}
        }
        return new(add.ToArray(),duplicate,invalid);
    }
    internal int ChangeGroupExclusions(string account,string[] numbers,bool add)
    {
        if(numbers.Length>10000)throw new ArgumentException("每批最多变更 10,000 个号码。");
        int changed=0;
        Write(db=>{
            RequireRole(db,account,"专用 WS");
            foreach(string raw in numbers)
                changed+=Run(db,add?"INSERT INTO group_exclusion VALUES($p0,$p1) ON CONFLICT DO NOTHING":
                    "DELETE FROM group_exclusion WHERE account=$p0 AND phone=$p1",account,Normalize(raw));
            if(changed>0 && add)
                Run(db,"""
                    INSERT OR IGNORE INTO notice_delivery(account,group_id,event_id,at)
                    SELECT n.account,n.group_id,n.event_id,$p1 FROM member_notice n JOIN member_event e USING(account,group_id,event_id)
                    JOIN customer c ON c.id=e.customer_id JOIN group_exclusion x ON x.account=n.account AND x.phone=c.phone
                    WHERE n.account=$p0 AND n.handled=0 AND e.kind='进群'
                    """,account,Now);
            if(changed>0)Audit(db,add?"添加建档白名单":"移除建档白名单",account+" / "+changed);
        });
        if(changed>0)GroupDirectoryChanged?.Invoke(account);
        return changed;
    }
}
