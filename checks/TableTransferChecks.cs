using WSNexus;

internal static class TableTransferChecks
{
    internal static int Run()
    {
        var root=CrmQaWorkspace.Data;
        var source=new CrmStore(Path.Combine(root,"source"),seedCustomers:false);
        var target=new CrmStore(Path.Combine(root,"target"),seedCustomers:false);
        int checks=0;
        void Check(bool ok,string test){
            if(!ok)throw new Exception(test);Console.WriteLine("PASS "+test);checks++;
        }
        var profiles=Enumerable.Range(0,72).Select(i=>new CrmStore.ProfileRow("+12025550"+i.ToString("000"),"客户 "+i,null,null,null,null,null,"备注，带引号 \"x\"\n第二行",true,false)).ToArray();
        source.ImportProfiles(profiles,true,false);
        var customers=source.Customers();
        var statuses=LedgerCatalog.Statuses(Section.Deposit);
        foreach(var c in customers)source.Register(c.Id,Section.Deposit,"入金资料",statuses[0],DateTime.Today,12.34m,"USD");
        source.Register(customers[0].Id,Section.Deposit,"二次入金",statuses[0],DateTime.Today,56.78m,"EUR");
        var view=new DirectoryView(Section.Deposit,"",0,0,DirectoryFilters.Any);
        var headers=CrmStore.TransferHeaders(view.Category);
        var rows=source.TransferRows(view).ToArray();
        Check(rows.Length==73 && rows.All(r=>r.Length==headers.Length),"跨页导出 72 位客户的 73 笔入金");
        Check(source.TransferRows(view with{Query="二次入金"}).Single()[Array.IndexOf(headers,"币种")]=="EUR","筛选与币种");
        foreach(var ext in TabularFiles.OutputTypes){
            string path=Path.Combine(root,"deposit"+ext);TabularFiles.Write(path,headers,rows);
            var read=TabularFiles.Read(path).ToList();
            Check(read.Count==73 && read.Select(x=>x["业务编号"]).SequenceEqual(rows.Select(r=>r[Array.IndexOf(headers,"业务编号")])) &&
                read.All(x=>x["备注"]==profiles[0].Notes && x["标准号码"].TrimStart('\'').StartsWith("+")),"往返 "+ext);
        }
        var records=TabularFiles.Read(Path.Combine(root,"deposit.xlsx")).ToList();
        var preview=target.ImportTable(Section.Deposit,records,null,true);
        Check(preview.Entries==73 && !target.TransferRows(view).Any() && target.Customers().Length==0,"预览回滚");
        target.ImportTable(Section.Deposit,records,null,false,preview);
        Check(target.TransferRows(view).Count()==73 && target.ImportTable(Section.Deposit,records,null,false).Existing==73,"导入且重复导入幂等");
        var bad=new Dictionary<string,string>(records[0]){["原始号码"]="+12025559999",["标准号码"]="+12025559999",["业务编号"]="NEW-TEST",["申报金额"]="0"};
        try{target.ImportTable(Section.Deposit,[bad],null,false);throw new Exception("非法金额通过");}catch(InvalidDataException){}
        Check(target.Customers().Length==72,"非法入金整批回滚，未残留新主档");
        var list=target.SaveCustomerList(null,"测试名单");
        var member=new Dictionary<string,string>{{"号码",profiles[0].Raw}};
        target.ImportTable(Section.Vip,[member],list,false);
        Check(target.TransferRows(view with{Category=Section.Vip,Scope=new("自定义分类",list)}).Count()==1,"VIP 与自定义分类");
        var txt=Path.Combine(root,"phones.txt");File.WriteAllLines(txt,["+12025550001","+12025550002"]);
        Check(TabularFiles.Read(txt,true).Count()==2,"无表头号码保留首行");
        var vcf=Path.Combine(root,"phones.vcf");TabularFiles.Write(vcf,["号码","手机位置","编号","所属角色","渠道"],[["+12025550001","A","001","助理","A;B"]]);
        Check(TabularFiles.Read(vcf,true).Single()["渠道"]=="A;B","通讯录往返");
        Console.WriteLine($"{checks} checks passed");return 0;
    }
}
