using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace WSNexus;

public sealed partial class AppShell
{
    private async Task CheckGroupDeposits(string docs)
    {
        var store=CrmStore.Current;
        const string a="专用 A",g="220011001@g.us",h="220011002@g.us",phone="+12025550141",other="+12025550142";
        var day=DateTime.Today.AddDays(-2);
        var time=new DateTimeOffset(day.AddHours(8));
        int first=store.AddCustomer(phone,"群报表甲"),second=store.AddCustomer(other,"群报表乙");
        store.ReceiveTargetDirectory(a,"一群",g,"合成目录");store.ReceiveTargetDirectory(a,"二群",h,"合成目录");
        store.SaveGroupChannel(a,g,"合成渠道");
        store.SavePreference("report.group.tier/"+g,"一梯队");
        void Member(string group,string number,int min,string kind)=>store.ReceiveMember(new(a,group,"事件"+min,number,kind,time.AddMinutes(min)));
        Member(g,phone,1,"进群");Member(g,phone,2,"退群");Member(g,phone,3,"进群");Member(g,other,4,"进群");Member(h,phone,5,"进群");
        var signup=store.Register(first,Section.Registration,"活动","待确认",day,null,"");
        store.Register(first,Section.Account,"平台开户","已开户",day,null,"");
        store.Register(second,Section.Account,"待办理平台","待办理",day,null,"");
        string Deposit(string coin,int amount,string key)=>store.Register(first,Section.Deposit,key,"已核实",day,amount,coin,amount,new(){["外部流水号"]=key});
        var usd=new[]{Deposit("USD",10,"usd1"),Deposit("USD",20,"usd2")};Deposit("EUR",40,"eur1");
        store.Register(first,Section.Deposit,"待核实","待核实",day,800,"USD");
        var unassigned=store.AddCustomer("+12025550143","无群来源");
        store.Register(unassigned,Section.Registration,"未归属报名","待确认",day,null,"");
        var checks=new List<string>();
        void Check(bool ok,string label){if(!ok)throw new InvalidOperationException(label);checks.Add(label);}
        var scope=new GroupReportFilter(Channel:"合成渠道",Tier:"一梯队");
        var report=store.GroupReportTotals(scope,default);
        Check(report.Length==2 && report.All(r=>r[0]==g && r[4]=="2" && r[5]=="1" && r[6]=="0" && r[7]=="1" && r[8]=="1"),"同群重进按人去重，报名、回表、开户独立，渠道与梯队过滤");
        Check(store.GroupReportTotals(new(From:DateTime.Today.ToString("yyyy-MM-dd")),default).All(r=>r.Skip(4).Take(5).All(s=>s=="0")),"日期范围分别作用于首次接粉和登记日期");
        OpenCenterPage(CenterPage.Find("数据分析","群组入金明细"));
        var groups=(ListView)Operations.FindName("ReportGroups");
        var details=(ListView)Operations.FindName("ReportDetails");
        async Task Ready(){await NextPaint();await Operations.AnalysisReady;UpdateLayout();}
        async Task Back(){
            Invoke((Button)Operations.FindName("GroupReportBack"));
            await AwaitCenterState(()=>groups.Items.Count>0 && ((Grid)Operations.FindName("GroupReportPanel")).Visibility==Microsoft.UI.Xaml.Visibility.Visible,"恢复群组统计行");
            await Ready();
        }
        async Task Link(Func<HyperlinkButton,bool> match){
            await AwaitCenterState(()=>Under<HyperlinkButton>(groups).Any(match),"可点击的统计数字");
            var link=Under<HyperlinkButton>(groups).First(match);
            ((IInvokeProvider)FrameworkElementAutomationPeer.CreatePeerForElement(link).GetPattern(PatternInterface.Invoke)).Invoke();
            await AwaitCenterState(()=>details.Visibility==Microsoft.UI.Xaml.Visibility.Visible,"展开群组统计明细");await Ready();
        }
        await Ready();
        GroupDepositLine Row(string key)=>groups.Items.OfType<GroupDepositLine>().Single(r=>r.Key==key && !r.Total);
        Check(Row(h).Leads==1 && Row(h).Depositors==0 && Row("").Registrations==1,"跨群客户两群分别接粉，原单只归属一次，另列待归属");
        Check(Row(g).Amounts.Single(m=>m.Currency=="USD").Minor==3000 && Row(g).Amounts.Single(m=>m.Currency=="EUR").Minor==4000,"两笔美元与欧元分别合计，待核实金额排除");
        await Link(b=>b.DataContext is GroupDepositLine {Key:g} && Equals(b.Tag,"0"));
        Check(details.Items.Count==2,"接粉数字打开去重客户名单");
        async Task<ContentDialog> CurrentDialog(){
            ContentDialog? Find()=>VisualTreeHelper.GetOpenPopupsForXamlRoot(XamlRoot).SelectMany(p=>Under<ContentDialog>(p.Child)).FirstOrDefault(d=>Under<Button>(d).Any(x=>x.IsLoaded && Equals(x.Content,d.CloseButtonText)));
            await AwaitCenterState(()=>Find()!=null,"打开原生对话框");return Find()!;
        }
        await Back();
        await Link(b=>b.DataContext is GroupDepositLine {Key:g} && Equals(b.Tag,"1"));
        Invoke(Under<Button>(details).Single(b=>b.DataContext is GroupReportPerson p && p.Owner==first && Equals(b.Content,"确认或查看回表")));
        var dialog=await CurrentDialog();
        Check(Under<ComboBox>(dialog).Any(x=>Equals(x.SelectedItem,"已确认")),"确认操作明确选中已确认");
        Invoke(Under<Button>(dialog).Single(b=>Equals(b.Content,dialog.PrimaryButtonText)));
        await AwaitCenterState(()=>store.GroupReportTotals(scope,default)[0][6]=="1","确认收回后计入回表");await Back();
        await Link(b=>b.DataContext is GroupDepositLine {Key:g} && Equals(b.Tag,"2"));
        Check(details.Items.OfType<GroupReportPerson>().Single().Owner==first,"回表名单只包含已确认报名");
        Invoke(Under<Button>(details).Single(b=>Equals(b.Content,"打开客户")));
        await AwaitCenterState(()=>ReturnToGroup.IsLoaded && ReturnToGroup.Visibility==Microsoft.UI.Xaml.Visibility.Visible,"打开主档并提供返回入口");
        Invoke(ReturnToGroup);await Ready();
        Check(details.Items.OfType<GroupReportPerson>().Single().Owner==first,"从主档返回原群的回表名单");
        var confirmed=store.FindEntry(signup)!;
        store.ChangeStatus(confirmed,"待确认");
        var counts=store.GroupReportTotals(scope,default)[0];
        Check(counts[5]=="1" && counts[6]=="0","撤销确认后仍有报名，回表人数减一");
        await Back();
        await Link(b=>b.DataContext is GroupAmount {Group:g,Currency:"USD"});
        Check(details.Items.OfType<GroupReportPerson>().Select(x=>x.Ref).ToHashSet().SetEquals(usd),"点击美元只列两笔美元原单 · "+((TextBlock)Operations.FindName("GroupReportCaption")).Text+" · "+string.Join(",",details.Items.OfType<GroupReportPerson>().Select(r=>r.Ref)));
        var open=Under<Button>(details).First(b=>Equals(b.Content,"打开原单"));
        string expected=((GroupReportPerson)open.DataContext).Ref;
        Invoke(open);
        var order=await CurrentDialog();
        Check(Equals(order.Title,"更新业务状态") && Under<TextBlock>(order).Any(t=>t.Text.Contains(expected)) &&
              Under<TextBox>(order).Any(t=>Equals(t.Header,"币种") && t.Text=="USD"),"打开入金原单");
        Invoke(Under<Button>(order).Single(b=>Equals(b.Content,order.CloseButtonText)));await Back();
        await Link(b=>b.DataContext is GroupAmount {Total:true,Currency:"USD"});
        Check(details.Items.OfType<GroupReportPerson>().Select(x=>x.Ref).ToHashSet().SetEquals(usd),"合计金额可追溯到全部对应原单");
        await Back();
        await CheckCategoryCommands(first,signup,checks);
        OpenCenterPage(CenterPage.Find("数据分析","群组入金明细"));await Ready();
        await CaptureCenter(Path.Combine(docs,"群组入金明细.png"));
        File.WriteAllText(Path.Combine(docs,"group-deposit.json"),JsonSerializer.Serialize(checks));
    }
}
