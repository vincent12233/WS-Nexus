using System;
using System.Linq;

namespace WSNexus;

// Synthetic message workbench used for screenshots and manual walkthroughs. It only runs in a temporary demo store.
public sealed partial class AppShell
{
    internal const string WorkbenchShared="+12025550155";
    internal static (string A,string B,string Third) SeedWorkbench(CrmStore store)
    {
        string a=store.SaveAssistantName("普通 A","Ava 助理"),b=store.SaveAssistantName("普通 B","Ben 助理");
        string third=store.SaveAssistantName(null,"协作伙伴",true);
        long now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        store.AddCustomer(WorkbenchShared,"顾宁");
        store.AddCustomer("+447700900123","Oliver Grant");
        var peers=new (string Account,string Phone,string Name,(string Key,string Body,bool Out,int Ago)[] Lines)[]{
            (a,WorkbenchShared,"顾宁",[
                ("a1","Hi Ava, I saw the seminar notes you shared last week.",false,3400),
                ("a2","Glad they helped. Which part would you like to go through?",true,3300),
                ("a3","Mostly the risk section. I have been investing for about 3 years, mainly index funds.",false,3200),
                ("a4","Could we talk on Wednesday afternoon? I am free after 3 pm.",false,120)]),
            (b,WorkbenchShared,"顾宁",[
                ("b1","Ben, please send me the account opening checklist.",false,5400),
                ("b2","Sure, sending it over shortly.",true,5300)]),
            (a,"+447700900123","Oliver Grant",[
                ("o1","Thanks for the update, talk tomorrow.",false,86400)]),
            (a,"+6591234567","Mei Lin",[
                ("m1","Is the VIP group open this month?",false,600)]),
            (b,"+12025550177","Daniel Park",[
                ("d1","Deposit receipt attached in the other chat.",false,1800)]),
            (third,"+12025550188","Sofia Ruiz",[
                ("s1","Partner desk: the client asked for a call back.",false,900)])
        };
        foreach(var owner in new[]{a,b,third})store.EnableAccountHistory(owner);
        foreach(var p in peers){
            store.AllowPrivatePeer(p.Account,p.Phone);
            store.AcceptPrivateHistory(p.Account,[new(p.Phone,p.Name,now)],[]);
            foreach(var line in p.Lines)
                store.AcceptPrivateText(p.Account,p.Phone,line.Key,line.Body,line.Out,now-line.Ago,notify:!line.Out && line.Ago<1000);
        }
        long translated=long.Parse(store.Query("SELECT id FROM message WHERE account=$p0 AND phone=$p1 AND source_id='WS-CHAT/a3'",a,WorkbenchShared)[0][0]);
        store.SaveOutput(translated,"翻译","简体中文","demo-translator","主要想了解风险部分。我投资大约 3 年了，主要是指数基金。",
            "Mostly the risk section. I have been investing for about 3 years, mainly index funds.");
        store.SaveDraft(b,WorkbenchShared,"清单已发送，请查收后告诉我还缺哪些材料。");
        return (a,b,third);
    }

    internal void OpenWorkbenchDemo()
    {
        var (a,_,_)=SeedWorkbench(CrmStore.Current);
        NavigateModule("消息工作台");
        Operations.MessageInbox.OpenPeer(a,WorkbenchShared);
    }
}
