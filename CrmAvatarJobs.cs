using System;
using System.IO;
using System.Security.Cryptography;
using Microsoft.Data.Sqlite;

namespace WSNexus;

internal sealed partial class CrmStore
{
    // An ordinary member event grants no access to an image. Only the local demo
    // provider supplies one of the compiled fixture asset IDs below.
    private const string AvatarJobSchema = """
        CREATE TABLE avatar_job(customer_id INTEGER NOT NULL REFERENCES customer,account TEXT NOT NULL,
            source_event TEXT NOT NULL,fixture TEXT,status TEXT NOT NULL DEFAULT '待来源',
            PRIMARY KEY(customer_id,account));
        CREATE INDEX avatar_job_status ON avatar_job(status,customer_id);
        CREATE TABLE avatar_thumbnail(customer_id INTEGER PRIMARY KEY REFERENCES avatar(customer_id) ON DELETE CASCADE,
            image BLOB NOT NULL,original_sha256 TEXT NOT NULL);
        """;

    private static void UpgradeAvatarJobs(SqliteConnection db)
    {
        Run(db, AvatarJobSchema);
        Run(db, "PRAGMA user_version=5");
    }

    internal void DemoMemberArrival() => Write(db => {
        RequireDemo();
        var arrival = new LocalEvent("专用 A","SG-01","demo-portrait-join","+14155550198","进群",
            new DateTimeOffset(2026,12,5,9,0,0,TimeSpan.Zero));
        ReceiveMember(db, arrival);
        AttachFixture(db, arrival, "harbor");
    });

    private static void AttachFixture(SqliteConnection db, LocalEvent arrival, string fixture)
    {
        Run(db, """
            UPDATE avatar_job SET fixture=$p0,status='待处理' WHERE customer_id=(
                SELECT m.customer_id FROM member_event m JOIN reporting_customer c ON c.id=m.customer_id
                WHERE account=$p1 AND group_id=$p2 AND event_id=$p3 AND c.phone=$p4 AND kind='进群')
                AND account=$p1 AND status='待来源'
            """, fixture,arrival.Account,arrival.Group,arrival.Key,Normalize(arrival.Raw));
    }

    private static byte[] ReadFixture(string fixture, int width)
    {
        if (fixture is not ("harbor" or "dune" or "ridge")) throw new InvalidDataException("未知合成头像。");
        using var input = typeof(CrmStore).Assembly.GetManifestResourceStream($"WSNexus.Demo.{fixture}-{width}.png")
            ?? throw new InvalidDataException("缺少演示头像资源。");
        using var output = new MemoryStream();
        input.CopyTo(output);
        return output.ToArray();
    }

    public int RunDemoAvatarJobs()
    {
        RequireDemo();
        var jobs = Query("SELECT customer_id,account,fixture FROM avatar_job WHERE status='待处理' ORDER BY customer_id LIMIT 8");
        int saved = 0;
        foreach (var row in jobs)
        {
            var original = ReadFixture(row[2], 512);
            var thumbnail = ReadFixture(row[2], 96);
            var hash = Convert.ToHexString(SHA256.HashData(original));
            Write(db => {
                if (Run(db,"UPDATE avatar_job SET status='已处理' WHERE customer_id=$p0 AND account=$p1 AND fixture=$p2 AND status='待处理'",
                        row[0],row[1],row[2]) == 0) return;
                if (Scalar(db,"SELECT id FROM reporting_customer WHERE id=$p0",row[0]) == null)
                {
                    Run(db,"UPDATE avatar_job SET status='已停用' WHERE customer_id=$p0 AND account=$p1",row[0],row[1]);
                    return;
                }
                if (Run(db,"INSERT OR IGNORE INTO avatar VALUES($p0,$p1,$p2,512,512,$p3)",
                    row[0],original,"本地合成图 · "+row[2],Now)==0) return;
                Run(db,"INSERT INTO avatar_thumbnail VALUES($p0,$p1,$p2)",row[0],thumbnail,hash);
                Audit(db,"合成头像已归档",row[0]);
                saved++;
            });
        }
        return saved;
    }

    internal void SavePrivatePortrait(string account,string phone,int customer,byte[] original,uint width,uint height,byte[] thumbnail)
        =>Write(db=>{
            CheckPrivatePeer(db,account,phone);
            var added=Run(db,"""
                INSERT OR IGNORE INTO avatar(customer_id,image,source,width,height,at)
                SELECT id,$p2,$p3,$p4,$p5,$p6 FROM reporting_customer WHERE id=$p0 AND phone=$p1
                """,customer,phone,original,"私聊头像 · "+account,(long)width,(long)height,Now);
            if(added==0)return;
            Run(db,"INSERT INTO avatar_thumbnail VALUES($p0,$p1,$p2)",customer,thumbnail,Convert.ToHexString(SHA256.HashData(original)));
            Audit(db,"归档私聊原尺寸头像",customer.ToString());
        });

    internal byte[]? Thumbnail(int id)
    {
        using var db = Open();
        return Scalar(db,"SELECT image FROM avatar_thumbnail JOIN reporting_customer c ON c.id=customer_id WHERE c.id=$p0",id) as byte[];
    }
}
