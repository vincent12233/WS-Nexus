using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace WSNexus;

public sealed partial class AppShell
{
    private async Task CheckOverview(string docs)
    {
        var passed=new List<string>();var store=CrmStore.Current;
        void Check(bool valid,string label){if(!valid)throw new InvalidOperationException(label);passed.Add(label);}
        const string phone="+12025550165",group="OV-QA",ordinary="普通 B",special="专用 B";
        store.AddCustomer(phone,"总览合成甲");
        int owner=int.Parse(store.Query("SELECT id FROM customer WHERE phone=$p0",phone).Single()[0]);
        var day=DateTime.Today;var now=DateTimeOffset.UtcNow;
        store.AddTask(owner,"总览今天回访",day);store.AddTask(owner,"总览昨天回访",day.AddDays(-1));store.AddTask(owner,"总览明天回访",day.AddDays(1));
        store.ReceiveMessages([new(ordinary,"ov-b",phone,"城市：南京","收件",now),new("普通 A","ov-a",phone,"职业：工程师","收件",now)]);
        store.SetGroup(special,group,"总览专项组",true);
        store.SetGroup(special,"OV-OTHER","其他专项组",true);
        store.ApplySyntheticBatch([new(special,group,"ov-join","进群",now,phone),new(special,"OV-OTHER","ov-other","进群",now,phone)]);
        string folder=Directory.CreateDirectory(Path.Combine(CrmQaWorkspace.Data,"overview-feed")).FullName;
        string file=Path.Combine(folder,"batch.json");store.SetFeed(ordinary,folder);File.WriteAllText(file,"[");
        try{store.ProcessFeed(ordinary,"普通 WS",folder,file);throw new InvalidOperationException("损坏的合成批次应拒绝");}
        catch(JsonException){store.FailFeed(ordinary,"batch.json · JSON格式错误");}
        var otherFolder=Directory.CreateDirectory(Path.Combine(CrmQaWorkspace.Data,"overview-other")).FullName;
        store.SetFeed("普通 A",otherFolder);store.FailFeed("普通 A","其他来源错误");
        var list=(ListView)Operations.FindName("Items");var bar=(CommandBar)Operations.FindName("Commands");
        var cards=(Grid)Operations.FindName("QueueCards");
        AppBarButton Cmd(string label)=>bar.PrimaryCommands.OfType<AppBarButton>().Single(b=>b.Label==label);
        Button Card(string label)=>cards.Children.OfType<Button>().Single(b=>AutomationProperties.GetName(b).StartsWith(label+"，"));
        int Count(string label)=>int.Parse(AutomationProperties.GetName(Card(label)).Split('，')[1]);
        async Task Open(string label){
            int count=Count(label);Invoke(Card(label));await NextPaint();
            await AwaitCenterState(()=>ReturnOverview.Visibility==Visibility.Visible && Operations.ActiveTab!="待办总览","打开"+label);
            Check(list.Items.Count==count,label+"卡片数量等于当前明细行数");
        }
        async Task Back(){
            Invoke(ReturnOverview);await NextPaint();await AwaitCenterState(()=>Operations.ActiveTab=="待办总览" && ReturnOverview.Visibility==Visibility.Collapsed,"返回总览并刷新");
        }
        async Task Press(string label){Invoke(Cmd(label));await NextPaint();await AwaitCenterState(()=>!Operations.IsWorking,label);}
        async Task<ContentDialog> Dialog(string title){
            ContentDialog? Find()=>VisualTreeHelper.GetOpenPopupsForXamlRoot(XamlRoot).SelectMany(p=>Under<ContentDialog>(p.Child)).FirstOrDefault(d=>Equals(d.Title,title) && Under<Button>(d).Any(b=>b.IsLoaded && Equals(b.Content,d.CloseButtonText)));
            await AwaitCenterState(()=>Find()!=null,title);return Find()!;
        }
        async Task Submit(ContentDialog d){Invoke(Under<Button>(d).Single(b=>Equals(b.Content,d.PrimaryButtonText)));await NextPaint();await AwaitCenterState(()=>!Operations.IsWorking,"保存"+d.Title);}
        OpenCenterPage(CenterPage.Find("今日工作台","待办总览"));
        Invoke(Cmd("筛选总览"));var filter=await Dialog("筛选运营总览");
        void Choice(string header,string value){
            var combo=Under<ComboBox>(filter).Single(b=>Equals(b.Header,header));
            combo.SelectedIndex=Enumerable.Range(0,combo.Items.Count).Single(i=>Equals(combo.Items[i],value));
        }
        Choice("到期跟进","今天到期");Choice("群提醒账号",special);Choice("补档审核账号",ordinary);Choice("接收失败账号",ordinary);
        Under<TextBox>(filter).Single(b=>Equals(b.Header,"群编号")).Text=group;await Submit(filter);
        string scope=string.Join(" | ",cards.Children.OfType<Button>().Select(AutomationProperties.GetName));
        Check(scope.Contains("今天到期") && scope.Contains(group) && Count("接收失败")==1 && Count("群组提醒")==1,"四个队列分别显示所选范围，其他群和接收账号排除 · "+scope);
        await CaptureCenter(Path.Combine(docs,"运营总览.png"));
        int tasks=Count("到期跟进");await Open("到期跟进");
        Check(list.Items.OfType<ActivityItem>().Any(r=>r.Title=="总览今天回访") && !list.Items.OfType<ActivityItem>().Any(r=>r.Title is "总览昨天回访" or "总览明天回访"),"今天到期明细排除逾期与未来任务");
        list.SelectedItem=list.Items.OfType<ActivityItem>().Single(r=>r.Title=="总览今天回访");
        Invoke(Cmd("登记回访"));var visit=await Dialog("登记回访");visit.Hide();await NextPaint();await AwaitCenterState(()=>!Operations.IsWorking,"取消回访");await Back();
        Check(Count("到期跟进")==tasks,"取消处理后数量不变");
        await Open("到期跟进");list.SelectedItem=list.Items.OfType<ActivityItem>().Single(r=>r.Title=="总览今天回访");
        Invoke(Cmd("登记回访"));visit=await Dialog("登记回访");
        Under<TextBox>(visit).Single(b=>Equals(b.Header,"沟通记录")).Text="总览专项回访";await Submit(visit);await Back();
        Check(Count("到期跟进")==tasks-1 && store.History(owner).Any(r=>r[1]=="回访记录" && r[2].Contains("总览专项回访")),"登记回访完成目标待办，返回即时减一");
        await Open("群组提醒");Invoke(Cmd("筛选"));var notices=await Dialog("通知筛选");
        Under<ComboBox>(notices).Single(b=>Equals(b.Header,"类型")).SelectedIndex=1;await Submit(notices);
        await Press("查看群组事件");await AwaitCenterState(()=>GroupDesk.Visibility==Visibility.Visible,"打开群组事件");
        await GroupDesk.ContentReady;
        var returnList=(Button)GroupDesk.FindName("BackToNotices");Invoke(returnList);
        await AwaitCenterState(()=>Operations.ActiveTab=="待处理" && list.SelectedItem is ActivityItem,"从群组返回筛选后的提醒");
        Check(list.Items.Count==1 && ((ActivityItem)list.SelectedItem).Key==new GroupNotice(special,group,"ov-join",owner).ListKey,"群组事件返回原筛选并定位原提醒");
        await Back();Check(AutomationProperties.GetName(Card("群组提醒")).Contains("进群"),"从事件返回保留在明细中添加的群提醒条件");
        await Open("群组提醒");await Press("标记处理");await Back();
        Check(Count("群组提醒")==0 && store.Query("SELECT handled FROM member_notice WHERE event_id='ov-other'").Single()[0]=="0","处理提醒只更新当前群的事件，空队列显示零");
        int review=Count("补档审核");await Open("补档审核");
        Check(list.Items.OfType<ActivityItem>().All(r=>r.Detail.StartsWith(ordinary)),"补档明细仅列所选普通账号");
        list.SelectedItem=list.Items.OfType<ActivityItem>().Single(r=>r.Detail.Contains(phone) && r.Title.Contains("南京"));
        await Press("采纳并补档");await Back();
        Check(Count("补档审核")==review-1 && store.FindCustomer(owner)!.City=="南京" && store.ReviewEvidence(true,"普通 A",phone).Length==1,"采纳写入客户档案，其他账号建议保持待审");
        await Open("接收失败");Check(list.Items.OfType<ActivityItem>().Single().Key==ordinary,"失败明细定位所选接收账号");
        await Press("查看接收批次");Check(Operations.ActiveTab=="处理批次" && ReturnOverview.Visibility==Visibility.Visible,"查看批次后仍可直接返回总览");await Back();
        File.WriteAllText(file,JsonSerializer.Serialize(new[]{new{account=ordinary,id="ov-retry",phone,body="已收到",direction="收件",at=now}}));
        await Open("接收失败");await Press("恢复或重试");await Back();
        Check(Count("接收失败")==0 && store.Query("SELECT state FROM feed_state WHERE account='普通 A'").Single()[0]=="失败","重试只恢复选中账号，返回保留失败账号筛选");
        var deadline=System.Diagnostics.Stopwatch.StartNew();
        while(deadline.Elapsed.TotalSeconds<20 && store.Query("SELECT id FROM message WHERE source_id='ov-retry'").Length==0)await Task.Delay(150);
        Check(store.Query("SELECT account FROM message WHERE source_id='ov-retry'").Single()[0]==ordinary,"后台接收器实际重读更正后的本地批次");
        await Open("群组提醒");Check(list.Items.Count==0 && !bar.PrimaryCommands.OfType<AppBarButton>().Any(b=>b.Label=="标记处理"),"零数量卡可打开空明细");await Back();
        await Press("清除筛选");Check(Count("接收失败")==1 && Count("群组提醒")>0 && Count("到期跟进")>0,"清除筛选后恢复其他账号、群组和逾期跟进");
        File.WriteAllText(Path.Combine(docs,"overview.json"),JsonSerializer.Serialize(passed));
    }
}
