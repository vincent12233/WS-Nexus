using System;
using System.Linq;

namespace WSNexus;

internal sealed partial class CrmStore
{
    private const string CustomerListsSchema="""
        CREATE TABLE customer_list(id TEXT PRIMARY KEY,name TEXT NOT NULL COLLATE NOCASE UNIQUE);
        CREATE TABLE customer_list_member(list_id TEXT NOT NULL REFERENCES customer_list(id) ON DELETE CASCADE,
            customer_id INTEGER NOT NULL REFERENCES customer(id),PRIMARY KEY(list_id,customer_id)) WITHOUT ROWID;
        PRAGMA user_version=24;
        """;
    internal sealed record UserList(string Id,string Name,int Count);
    internal UserList[] CustomerLists()=>Query("""
        SELECT l.id,l.name,count(c.id) FROM customer_list l LEFT JOIN customer_list_member m ON m.list_id=l.id
        LEFT JOIN current_customer c ON c.id=m.customer_id GROUP BY l.id ORDER BY l.rowid
        """).Select(r=>new UserList(r[0],r[1],int.Parse(r[2]))).ToArray();

    internal string SaveCustomerList(string? id,string name){
        name=name.Trim();
        if(name.Length is 0 or >32 || name.Any(char.IsControl) ||
           new[]{"主档案","热聊","VIP","跟票","报名","开户","入金"}.Contains(name,StringComparer.OrdinalIgnoreCase))
            throw new ArgumentException("请使用 1 到 32 个字符的独立分类名称。");
        var key=id??Guid.NewGuid().ToString("N");
        Write(db=>{
            if(Scalar(db,"SELECT 1 FROM customer_list WHERE name=$p0 AND id<>$p1",name,key)!=null)throw new ArgumentException("已有同名分类。");
            if(id==null)Run(db,"INSERT INTO customer_list VALUES($p0,$p1)",key,name);
            else if(Run(db,"UPDATE customer_list SET name=$p1 WHERE id=$p0",key,name)!=1)throw new ArgumentException("此分类已删除。");
            Audit(db,id==null?"新增自定义分类":"更名自定义分类",key+" / "+name);
        });
        return key;
    }
    internal void DeleteCustomerList(UserList list)=>Write(db=>{
        if(Run(db,"DELETE FROM customer_list WHERE id=$p0 AND name=$p1",list.Id,list.Name)!=1)throw new InvalidOperationException("分类已变更，请刷新。");
        Audit(db,"删除自定义分类",list.Id+" / "+list.Name);
    });
    internal void SetListMember(string list,int owner,bool add)=>SetListMembers(list,[owner],add);
    internal void SetListMembers(string list,int[] owners,bool add)=>Write(db=>{
        if(Scalar(db,"SELECT 1 FROM customer_list WHERE id=$p0",list)==null)throw new InvalidOperationException("分类已删除。");
        foreach(int owner in owners.Distinct()){
            RequireActive(db,owner);
            int changed=add?Run(db,"INSERT OR IGNORE INTO customer_list_member VALUES($p0,$p1)",list,owner):
                Run(db,"DELETE FROM customer_list_member WHERE list_id=$p0 AND customer_id=$p1",list,owner);
            if(changed>0)Audit(db,add?"加入自定义分类":"移出自定义分类",list+" / "+owner);
        }
    });
}
