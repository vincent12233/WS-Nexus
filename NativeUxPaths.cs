using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;

namespace WSNexus;

public sealed partial class AppShell
{
    private async Task CheckUxPaths(string docs)
    {
        const string phone="+12025550188",group="SG-01",account="专用 A";
        var store=CrmStore.Current;
        store.AddCustomer(phone,"图标回归客户");
        int owner=int.Parse(store.Query("SELECT id FROM customer WHERE phone=$p0",phone).Single()[0]);
        var start=DateTimeOffset.UtcNow;
        store.ApplySyntheticBatch([new(account,group,"ux-join","进群",start,phone)]);
        var cases=new List<object>();
        var actions=new List<string>();
        var fields=new List<string>();
        int clicks=0,jumps=0;
        string Page()=>Customers.Visibility==Visibility.Visible?"客户":GroupDesk.Visibility==Visibility.Visible?"群组":Operations.ActiveRoute+"/"+Operations.ActiveTab;
        string previous="";
        void Begin(){clicks=jumps=0;actions.Clear();fields.Clear();previous=Page();}
        void Observe(){string next=Page();if(next!=previous){jumps++;previous=next;}}
        void Finish(string name,bool valid)
        {
            Observe();if(!valid)throw new InvalidOperationException(name);
            cases.Add(new{name,buttonOrRowActivations=clicks,pageTransitions=jumps,inputs=fields.ToArray(),steps=actions.ToArray()});
            File.WriteAllText(Path.Combine(docs,"ux-paths.json"),JsonSerializer.Serialize(cases));
        }
        void Fill(TextBox box,string label,string value){box.Text=value;fields.Add(label);actions.Add("输入 "+label);}
        async Task Press(Button button,string label){Invoke(button);clicks++;actions.Add(label);await NextPaint();Observe();}
        async Task Toggle(ToggleButton button,string label)
        {
            var peer=FrameworkElementAutomationPeer.CreatePeerForElement(button);
            ((IToggleProvider)peer.GetPattern(PatternInterface.Toggle)).Toggle();
            clicks++;actions.Add(label);await NextPaint();Observe();
        }
        NavigateModule("客户运营中心");Customers.Navigate(Section.Master);await Customers.DirectoryReady;
        Begin();
        Fill((TextBox)Customers.FindName("SearchBox"),"手机号",phone);
        await AwaitCenterState(()=>((ListView)Customers.FindName("RowList")).Items.Count==1 && ((TextBox)Customers.FindName("SearchBox")).Text==phone,"搜索命中一位客户");
        await Customers.DirectoryReady;
        await ClickDirectoryRow((ListView)Customers.FindName("RowList"),0);actions.Add("打开搜索结果");clicks++;
        Finish("搜索并打开客户",Customers.DetailCustomerId==owner);
        Begin();await WaitForFlagLayout(owner);
        await Toggle(VisibleFlag(owner,Section.Vip),"添加 VIP");await Customers.DirectoryReady;
        bool marked=store.FindCustomer(owner)!.Vip;
        await WaitForFlagLayout(owner);await Toggle(VisibleFlag(owner,Section.Vip),"取消 VIP");await Customers.DirectoryReady;
        Finish("设置和取消 VIP",marked && !store.FindCustomer(owner)!.Vip);
        var area=(ComboBox)Customers.FindName("RecordArea");
        ContentDialog? Dialog()=>VisualTreeHelper.GetOpenPopupsForXamlRoot(XamlRoot).SelectMany(p=>Under<ContentDialog>(p.Child)).FirstOrDefault();
        foreach(var kind in new[]{Section.Stock,Section.Registration,Section.Account,Section.Deposit})
        {
            Begin();var name=LedgerCatalog.Name(kind);
            area.SelectedIndex=(int)kind-2;actions.Add("选择客户记录 / "+name);
            await Customers.RecordsReady;
            await Press((Button)Customers.FindName("RecordAdd"),"新增"+name);
            await AwaitCenterState(()=>Dialog()!=null && Under<TextBox>(Dialog()!).Any(),"打开当前客户的登记表");
            var form=Dialog()!;
            if(Under<ComboBox>(form).Any(b=>Equals(b.Header,"关联主档")))throw new InvalidOperationException("客户身份被要求重复输入");
            string label=kind switch{Section.Stock=>"标的代码",Section.Registration=>"活动或项目名称",Section.Account=>"开户平台",_=>"客户申报金额"};
            Fill(Under<TextBox>(form).Single(t=>Equals(t.Header,label)),label,kind==Section.Deposit?"25":"合成"+name);
            await Press(Under<Button>(form).First(b=>Equals(b.Content,form.PrimaryButtonText)),"保存登记");
            await AwaitCenterState(()=>Dialog()==null,"保存"+name);
            var row=store.SingleLedgerRows(owner,kind).Single();
            bool linked=kind!=Section.Deposit || store.Sheet(row[0]).Fields.GetValueOrDefault("关联开户")==store.SingleLedgerRows(owner,Section.Account).Single()[0];
            Finish("当前客户登记"+name,linked && Customers.DetailCustomerId==owner);
        }
        Begin();area.SelectedIndex=0;actions.Add("客户记录 / 档案资料");await NextPaint();
        Finish("从业务记录返回主档",Customers.DetailCustomerId==owner && ((FrameworkElement)Customers.FindName("ArchiveBody")).Visibility==Visibility.Visible);
        NavigateModule("群组监控");await GroupDesk.OpenGroup(account,group,0);
        var roster=(ListView)GroupDesk.FindName("Rows");
        Button? Profile()=>Under<Button>(roster).FirstOrDefault(b=>b.IsLoaded && Equals(b.Content,"查看主档") && b.DataContext is GroupDetail row && row.CustomerId==owner);
        await AwaitCenterState(()=>Profile()!=null,"合成成员名册");
        Begin();await Press(Profile()!,"成员名册 / 查看主档");Finish("从成员打开主档",Customers.DetailCustomerId==owner);
        store.ApplySyntheticBatch([new(account,group,"ux-leave","退群",start.AddMinutes(1),phone)]);
        OpenCenterPage(CenterPage.Find("通知","待处理"));await NextPaint();
        var list=(ListView)Operations.FindName("Items");
        var notice=list.Items.OfType<ActivityItem>().Single(r=>r.Title.Contains("退群") && (r.Detail.Contains(phone)||r.Title.Contains(phone)));
        Begin();list.SelectedItem=notice;actions.Add("选中合成退群提醒");await NextPaint();
        var bar=(CommandBar)Operations.FindName("Commands");
        var cmd=bar.PrimaryCommands.OfType<AppBarButton>().Single(b=>b.Label=="打开成员主档");
        var provider=(IInvokeProvider)new AppBarButtonAutomationPeer(cmd).GetPattern(PatternInterface.Invoke);
        provider.Invoke();clicks++;actions.Add(cmd.Label);await AwaitCenterState(()=>Customers.DetailCustomerId==owner && Customers.Visibility==Visibility.Visible,"从提醒定位主档");
        Finish("从退群提醒打开主档",Customers.DetailCustomerId==owner);
        NavigateModule("运营总览");await NextPaint();Begin();
        var card=Under<Button>((Grid)Operations.FindName("QueueCards")).Single(b=>AutomationProperties.GetName(b).StartsWith("群组提醒，"));
        await Press(card,"群组提醒数字");await AwaitCenterState(()=>Operations.ActiveTab=="待处理","统计下钻");
        Finish("从数字查看明细",list.Items.Count>0);
        NavigateModule("群组监控");await GroupDesk.ContentReady;Begin();
        await Toggle(AccountB,"切换至 B");await GroupDesk.ContentReady;
        Finish("切换账号数据范围",GroupDesk.Account=="专用 B" && !roster.Items.OfType<GroupDetail>().Any(r=>r.CustomerId==owner));
        NavigateModule("客户运营中心");Customers.OpenMaster(owner);await Customers.DirectoryReady;
        Begin();var saved=((TextBox)Customers.FindName("SearchBox")).Text;
        var style=Under<Button>(StyleStrip).Single(b=>Equals(b.Tag,"2"));
        await Press(style,"切换深色主题");
        Finish("切换主题保留上下文",Customers.DetailCustomerId==owner && ((TextBox)Customers.FindName("SearchBox")).Text==saved && AccountB.IsChecked==true);
    }
}
