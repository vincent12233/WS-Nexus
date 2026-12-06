using System.Text.Json;
using System.Security.Cryptography;
using WSNexus;
using Microsoft.Data.Sqlite;

internal static class CatalogDialogueChecks
{
    internal static int Run()
    {
        var s=new CrmStore(CrmQaWorkspace.Data,false);
        var passed=new List<string>();
        void Check(bool ok,string label){if(!ok)throw new Exception(label);passed.Add(label);Console.WriteLine("PASS "+label);}
        void Reject(Action action){try{action();}catch(Exception e) when(e is ArgumentException or InvalidOperationException or InvalidDataException){return;}throw new Exception("应拒绝");}
        string a="普通 A",b="普通 B",g="专用 A",h="专用 B",p="+12025550071",p2="+12025550072";
        var now=DateTimeOffset.UtcNow.AddDays(-2);
        int count=s.ReceiveGroupDirectory(g,now,[new("G1","同名群"),new("G2","同名群")]);
        Check(count==2 && s.Groups(g).Length==2 && s.Groups(h).Length==0,"批量发现空群、同名不同群及账号隔离");
        Check(s.ReceiveGroupDirectory(g,now,[new("G1","同名群")])==0,"重复投递不重复建群");
        s.ReceiveGroupDirectory(h,now,[new("G1","另一个账号")]);
        s.ReceiveGroupDirectory(g,now.AddMinutes(1),[new("G1","新群名")]);s.ReceiveGroupDirectory(g,now,[new("G1","旧名")]);
        Check(s.Groups(g).Single(x=>x[0]=="G1")[3]=="新群名" && s.Groups(g).Length==2 && s.Groups(h).Single()[3]=="另一个账号","改名和乱序目录保持稳定编号，部分目录不移除其他群");
        Reject(()=>s.ReceiveGroupDirectory(g,now,[new("new","临时群"),new("new","重复编号")]));
        Reject(()=>s.ReceiveGroupDirectory(a,now,[new("illegal","禁止")]));
        Check(!s.Groups(g).Any(x=>x[0]=="new") && !s.Groups(a).Any(),"非法目录整页回滚，普通账号禁止群目录写入");
        string folder=Directory.CreateDirectory(Path.Combine(CrmQaWorkspace.Root!,"authorized")).FullName;
        s.SetFeed(g,folder);var file=Path.Combine(folder,"group.json");
        File.WriteAllText(file,JsonSerializer.Serialize(new[]{new{type="群目录页",at=now,groups=new[]{new{group="G3",title="第三群"}}}}));
        s.ProcessFeed(g,"专用 WS",folder,file);
        Check(s.Groups(g).Any(x=>x[0]=="G3") && s.DirectoryCounts()[0]==0,"自动接收目录页，无成员的群不产生客户档案");
        s.ReceiveMember(new(g,"G3","join",p,"进群",now));s.ReceiveMember(new(g,"G3","leave",p,"退群",now.AddSeconds(1)));
        Check(s.Query("SELECT present FROM member WHERE account=$p0 AND group_id='G3'",g).Single()[0]=="0" && s.DirectoryCounts()[0]==1,"发现群后沿用进群建档与退群关系更新");
        CrmStore.PrivateMessage Msg(string key,string text,bool incoming,int min,string account="",string phone="",bool edit=false)=>
            new(account==""?a:account,key,phone==""?p:phone,text,incoming?"收件":"发件",now.AddMinutes(min),edit);
        string[][] Pending()=>s.ReviewEvidence(true,a,p);
        s.ReceiveMessages([Msg("ans","3年",true,2)]);
        Check(Pending().Length==0,"短回答孤立时不补档");
        s.ReceiveMessages([Msg("other","你投资多久了？",false,1,b),Msg("other2","你投资多久了？",false,1,phone:p2)]);
        Check(Pending().Length==0,"不借用另一账号或客户的问题");
        s.ReceiveMessages([Msg("q","你投资多久了？",false,0)]);
        var r=Pending().Single();
        Check(r[1]=="投资年限" && r[2]=="3" && r[6]=="3年" && r[9]=="你投资多久了？","回答先到、问题后到，三年建议保留双方原文");
        s.ReceiveMessages([Msg("q","你投资多久了？",false,0),Msg("ans","3年",true,2)]);
        Check(Pending().Length==1,"重放问答不重复建建议");
        int customer=int.Parse(s.Query("SELECT id FROM customer WHERE phone=$p0",p).Single()[0]);
        Check(s.FindCustomer(customer)!.Years==null,"采纳前客户档案未写入");
        s.ReceiveMessages([Msg("topic","你今年多大了？",false,1)]);
        Check(Pending().Length==0,"迟到的话题切换令旧建议失效");
        s.ReceiveMessages([Msg("age","28岁",true,4),Msg("qage","请问您今年几岁了？",false,3)]);
        Check(Pending().Single()[1]=="年龄" && Pending().Single()[2]=="28","年龄问答不会误判投资年限");
        s.ReceiveMessages([Msg("qq","你投资多久了？",false,6),Msg("nn","不是3年",true,7),Msg("qq2","你投资多久了？",false,8),Msg("unclear","3到5年",true,9)]);
        Check(Pending().Length==1,"否定和区间回答不强行提取");
        s.ReceiveMessages([Msg("ask","你投资多久了",false,10),Msg("answer","三年了",true,11)]);
        Check(Pending().Single(x=>x[1]=="投资年限")[2]=="3","中文数字和简短口语");
        s.ReceiveMessages([Msg("ask","你今年多大了？",false,12,edit:true)]);
        Check(!Pending().Any(x=>x[1]=="投资年限"),"编辑提问时撤销过期建议");
        s.ReceiveMessages([Msg("pause","你投资多久了",false,15),Msg("later","3年",true,1500)]);
        Check(!Pending().Any(x=>x[1]=="投资年限"),"隔天孤立回答不接续旧话题");
        s.ReceiveMessages([Msg("qfinal","你投资多久了",false,1501),Msg("final","3年",true,1502)]);
        var evidence=Pending().Single(x=>x[1]=="投资年限");
        var plan=s.PreviewRetention(a,now.AddDays(5));s.ClearExpired(plan);
        Check(Pending().Single(x=>x[1]=="投资年限")[9]=="你投资多久了","待审时同时保留助理提问和客户回答");
        s.Review(long.Parse(evidence[0]),true);s.AnalyzeStoredConversation(a,p);
        Check(s.FindCustomer(customer)!.Years==3 && !Pending().Any(x=>x[1]=="投资年限"),"采纳入主档，历史重析不复活已审核建议");
        Reject(()=>s.ReceiveMessages([Msg("bad","正文",true,20,g)]));
        Check(s.Query("SELECT count(*) FROM message WHERE account=$p0",g).Single()[0]=="0","专用账号不能写私聊正文");
        var oldBackup=Path.Combine(CrmQaWorkspace.Data,"v11source");
        var old=new CrmStore(oldBackup,false);
        SqliteConnection.ClearAllPools();
        using(var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=old.DatabasePath,Pooling=false,Password=Convert.ToHexString(ProtectedData.Unprotect(File.ReadAllBytes(Path.Combine(oldBackup,"workspace.key")),null,DataProtectionScope.CurrentUser))}.ToString())){
            db.Open();Downgrade(db,11);
        }
        var upgraded=new CrmStore(oldBackup,false);
        Check(upgraded.Query("PRAGMA user_version")[0][0]==CrmStore.CurrentVersion.ToString(),"既有 V11 测试库原地升级");
        var snapshot=Directory.GetFiles(upgraded.BackupFolder,"pre-v12-*.db").Single();
        Check(upgraded.InspectBackup(snapshot).Version==11,"升级前的 V11 加密备份可核验");
        upgraded.Restore(snapshot,upgraded.InspectBackup(snapshot));
        var current=s.Backup();s.Restore(current,s.InspectBackup(current));
        Check(s.FindCustomer(customer)!.Years==3 && s.ReviewEvidence(false,a,p).Any(x=>x[1]=="投资年限" && x[9]=="你投资多久了"),"V11 和 V12 还原成功，问答证据保留");
        s.ReceiveMessages([Msg("qfinal","你多大了",false,1600,edit:true)]);
        Check(s.FindCustomer(customer)!.Years==3 && s.ReviewEvidence(false,a,p).Any(x=>x[3]=="已采纳" && x[9]=="提问原文已更新"),"采纳后更正提问不改人工确认值，审核历史标明原文变化");
        string p3="+12025550073";
        s.ReceiveMessages([Msg("dlg-q","方便问下你做这行多久了吗",false,2000,phone:p3),
                           Msg("dlg-a","4年",true,2001,phone:p3)]);
        Check(s.ReviewEvidence(true,a,p3).Single(x=>x[1]=="投资年限")[2]=="4","提问夹带口语句也能套用短回答");
        s.ReceiveMessages([Msg("dlg-age","你今年多大了？",false,2002,phone:p3),
                           Msg("dlg-age2","方便说下吗",false,2003,phone:p3),
                           Msg("dlg-age-a","30岁",true,2004,phone:p3)]);
        Check(s.ReviewEvidence(true,a,p3).Single(x=>x[1]=="年龄")[2]=="30","助理连发两句后仍接最近的年龄问题");
        string prompt=s.DialoguePrompt(a,p3);
        Check(prompt.Split('\n').Length==5 && prompt.Contains("客户") && prompt.Contains("客服") && prompt.Contains("#"),
            "对话补档提示按消息编号标注角色");
        string answerId=s.Query("SELECT id FROM message WHERE account=$p0 AND phone=$p1 AND source_id='dlg-a'",a,p3).Single()[0];
        string questionId=s.Query("SELECT id FROM message WHERE account=$p0 AND phone=$p1 AND source_id='dlg-q'",a,p3).Single()[0];
        int added=s.AddDialogueSuggestions(a,p3,JsonSerializer.Serialize(new{建议=new object[]{
            new{id=long.Parse(answerId),field="城市",value="杭州"},
            new{id=long.Parse(questionId),field="职业",value="教师"},
            new{id=long.Parse(answerId),field="备注",value="任意"},
            new{id=999999,field="城市",value="南京"}}}));
        Check(added==1 && s.ReviewEvidence(true,a,p3).Any(x=>x[1]=="城市" && x[2]=="杭州" && x[6]=="4年"),
            "对话补档只接受同一会话中客户明确回答的消息");
        File.WriteAllText(Path.Combine(Environment.CurrentDirectory,"catalog-dialog.json"),JsonSerializer.Serialize(new{workspace=s.WorkspaceKind,passed}));
        return 0;
    }

    // Rebuild a closed-down database to an older released schema so the upgrade path is tested for real.
    private static void Downgrade(SqliteConnection db,int version)
    {
        static List<(string Type,string Name,string Sql)> Objects(SqliteConnection source)
        {
            using var cmd=source.CreateCommand();
            cmd.CommandText="SELECT type,name,COALESCE(sql,'') FROM sqlite_schema WHERE name NOT LIKE 'sqlite_%' AND type IN('table','index','view','trigger')";
            using var reader=cmd.ExecuteReader();var rows=new List<(string,string,string)>();
            while(reader.Read())rows.Add((reader.GetString(0),reader.GetString(1),reader.GetString(2)));
            return rows;
        }
        using var target=CrmStore.ExpectedSchema(version);
        var expected=Objects(target).ToDictionary(x=>x.Name,StringComparer.Ordinal);
        var ask=Objects(db);
        using(var off=db.CreateCommand()){off.CommandText="PRAGMA foreign_keys=OFF";off.ExecuteNonQuery();}
        foreach(var type in new[]{"view","trigger","index","table"})
            foreach(var row in ask.Where(x=>x.Type==type &&
                (!expected.TryGetValue(x.Name,out var want) || want.Sql!=x.Sql)))
                using(var cmd=db.CreateCommand()){cmd.CommandText="DROP "+type.ToUpperInvariant()+" "+row.Name;cmd.ExecuteNonQuery();}
        var have=Objects(db).Select(x=>x.Name).ToHashSet(StringComparer.Ordinal);
        foreach(var type in new[]{"table","index","trigger","view"})
            foreach(var row in Objects(target).Where(x=>x.Type==type && !have.Contains(x.Name)))
                using(var cmd=db.CreateCommand()){cmd.CommandText=row.Sql;cmd.ExecuteNonQuery();}
        using var stamp=db.CreateCommand();stamp.CommandText="PRAGMA user_version="+version;
        stamp.ExecuteNonQuery();
    }
}
