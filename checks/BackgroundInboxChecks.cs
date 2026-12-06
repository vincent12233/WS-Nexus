using WSNexus;

internal static class BackgroundInboxChecks
{
    private static readonly string[] Owners=["普通 A","普通 B",CrmStore.SupportInbox,CrmStore.VipInbox];
    private static CrmStore OpenFixture(){
        if(!File.Exists(Path.Combine(CrmQaWorkspace.Root!,"docs","cold-toast.txt")))throw new InvalidOperationException("需要通知专项合成库");
        CrmQaWorkspace.VerifyPrimary(CrmQaWorkspace.Data,"普通",false);
        return new CrmStore(CrmQaWorkspace.Data,false,false);
    }
    internal static int ColdRead(string expected){
        if(!Owners.Contains(expected))return 64;
        var counts=OpenFixture().UnreadCounts();
        Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(counts));
        return counts.Length==3 && Owners.Where(a=>a!=expected).All(a=>counts.Any(c=>
            c.Account==a && c.Count==1 && c.Peer==(CrmStore.IsGroupInbox(a)?"12345678@g.us":"+12025550139")))?0:1;
    }
    internal static int BackgroundReceive(){
        var rows=OpenFixture().Query("""
            SELECT u.account,u.peer FROM visible_inbox_unread u LEFT JOIN message m ON m.id=u.private_id
            WHERE u.group_key=$p0 OR m.source_id=('WS-CHAT/' || $p0)
            ""","QA-TRAY-AFTER-RECONNECT");
        Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(rows));
        return rows.Length==4 && Owners.All(a=>rows.Any(r=>r[0]==a && r[1]==(CrmStore.IsGroupInbox(a)?"12345678@g.us":"+12025550139")))?0:1;
    }
}
