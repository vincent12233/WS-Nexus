using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace WSNexus;

public sealed partial class AppShell
{
    private async Task CheckAutomationLinks(string docs)
    {
        var passed=new List<string>();
        void Check(bool result,string label){if(!result)throw new InvalidOperationException(label);passed.Add(label);}
        var store=CrmStore.Current;
        long Rule(string title,string condition){
            store.AddLocalRule(title,condition,1);
            return store.LocalRules().Single(r=>r.Title==title).Id;
        }
        const string phone="+12025550187",group="QA-AUTO",account="专用 A";
        int Add(string number,string name){
            store.AddCustomer(number,name);return int.Parse(store.Query("SELECT id FROM customer WHERE phone=$p0",number).Single()[0]);
        }
        int owner=Add(phone,"自动化验收甲"),other=Add("+12025550188","自动化验收乙");
        var day=DateTime.Today;
        string first=store.Register(owner,Section.Stock,"合成标的一","跟进中",day,null,"");
        string second=store.Register(owner,Section.Stock,"合成标的二","跟进中",day,null,"");
        string outside=store.Register(other,Section.Deposit,"其他客户入金","待核实",day,10m,"USD");
        store.SetCustomerFlag(owner,Section.Vip,true);
        long vip=Rule("合成VIP复核","VIP");
        store.SaveStartupSettings("本地自动化",false);
        int matches=store.PreviewLocalRule(vip).Length;
        Check(matches>0 && store.RunAutomaticRules(vip)==0,"暂停规则只预览，不生成任务");
        store.EnableLocalRule(vip,true);
        int[] concurrent=await Task.WhenAll(Enumerable.Range(0,3).Select(_=>Task.Run(()=>store.RunAutomaticRules(vip))));
        Check(concurrent.Sum()==matches && store.RuleHistory(new(vip),0,100).Length==matches && store.PreviewLocalRule(vip).Length==0,"同一客户并发执行同一规则仅产生一条待办");
        long join=Rule("合成入群复核","进群"),leave=Rule("合成退群复核","退群"),read=Rule("合成阅读复核","确认阅读");
        foreach(long r in new[]{join,leave,read})store.EnableLocalRule(r,true);
        store.SaveStartupSettings("本地自动化",true);
        var at=DateTimeOffset.UtcNow.AddHours(-1);
        CrmStore.GroupInput Event(string key,string kind,int n,string number=phone)=>new(account,group,key,kind,at.AddMinutes(n),number);
        string Deliver(CrmStore.GroupInput e)=>store.ProcessGroupEvent(store.QueueSynthetic(e));
        Deliver(Event("catalog","群组登记",0,"") with{Value="合成自动化群"});
        var arrival=Event("arrival-1","进群",1);Deliver(arrival);
        var original=store.RuleHistory(new(join),0,10).Single();
        var reopen=new CrmStore(CrmQaWorkspace.Data,true);
        reopen.ProcessGroupEvent(reopen.QueueSynthetic(arrival));
        await Task.WhenAll(Enumerable.Range(0,3).Select(_=>Task.Run(()=>Deliver(arrival))));
        Check(store.RuleHistory(new(join),0,10).Single().Task==original.Task && store.Query("SELECT count(*) FROM task WHERE title='合成入群复核'").Single()[0]=="1","事件并发重放及重开数据库均不新增任务");
        Deliver(Event("snapshot","成员快照",2,"") with{Complete=true,Phones=[phone]});
        Deliver(Event("track","登记追踪",3,"") with{Message="notice",Value="阅读验收"});
        Deliver(Event("read-1","阅读回执",4) with{Message="notice",Value="已读"});
        Deliver(Event("read-2","阅读回执",5) with{Message="notice",Value="已读"});
        Check(store.RuleHistory(new(read),0,10).Single().Event=="阅读/notice","同一成员重复已读回执只生成一次阅读待办");
        Deliver(Event("left","退群",6));Deliver(Event("arrival-2","进群",7));
        Check(store.RuleHistory(new(join),0,10).Length==2 && store.RuleHistory(new(leave),0,10).Length==1,"真实的新进退事件各自保留独立执行记录");
        Check(CrmStore.RuleConditions.SequenceEqual(new[]{"VIP","热聊","待补城市","进群","退群","确认阅读"}),"六种原触发条件保留");
        var list=(ListView)Operations.FindName("Items");var bar=(CommandBar)Operations.FindName("Commands");
        AppBarButton Cmd(string label)=>bar.PrimaryCommands.OfType<AppBarButton>().Single(b=>b.Label==label);
        async Task Press(string label){Invoke(Cmd(label));await NextPaint();await AwaitCenterState(()=>!Operations.IsWorking,label);}
        void Select(string key){list.SelectedItem=list.Items.OfType<ActivityItem>().Single(x=>x.Key==key);}
        string SelectedKey()=>(list.SelectedItem as ActivityItem)?.Key??"";
        async Task<ContentDialog> Dialog(string title){
            ContentDialog? Find()=>VisualTreeHelper.GetOpenPopupsForXamlRoot(XamlRoot).SelectMany(p=>Under<ContentDialog>(p.Child)).FirstOrDefault(d=>Equals(d.Title,title) && Under<Button>(d).Any(b=>b.IsLoaded && Equals(b.Content,d.CloseButtonText)));
            await AwaitCenterState(()=>Find()!=null,title);return Find()!;
        }
        async Task Submit(ContentDialog d){Invoke(Under<Button>(d).Single(b=>Equals(b.Content,d.PrimaryButtonText)));await NextPaint();await AwaitCenterState(()=>!Operations.IsWorking,"保存"+d.Title);}
        OpenCenterPage(CenterPage.Find("本地自动化","规则"));Select(join.ToString());await Press("本规则执行记录");
        Check(list.Items.Count==2 && list.Items.OfType<ActivityItem>().All(x=>x.Detail.Contains(group)),"从规则只显示本规则来源事件");
        Invoke(Cmd("筛选执行记录"));var filter=await Dialog("筛选执行记录");
        Under<ComboBox>(filter).Single(b=>Equals(b.Header,"触发条件")).SelectedItem="进群";
        Under<ComboBox>(filter).Single(b=>Equals(b.Header,"任务状态")).SelectedItem="待跟进";await Submit(filter);
        string key=original.Task.ToString();Select(key);
        Check(!Cmd("打开关联原单").IsEnabled && Cmd("关联原单").IsEnabled,"无关联待办保留空归属，允许人工选择");
        Invoke(Cmd("关联原单"));var picker=await Dialog("关联业务原单");var choices=Under<ComboBox>(picker).Single();
        Check(!picker.IsPrimaryButtonEnabled && choices.Items.Count==2 && choices.Items.Cast<string>().All(s=>!s.Contains(outside)),"候选原单只属于当前客户且不默认选择");
        picker.Hide();await NextPaint();await AwaitCenterState(()=>!Operations.IsWorking,"取消关联");
        Check(store.RuleHistory(new(join),0,10).Single(r=>r.Task==original.Task).Reference==null,"取消关联不写入");
        Invoke(Cmd("关联原单"));picker=await Dialog("关联业务原单");choices=Under<ComboBox>(picker).Single();
        choices.SelectedItem=choices.Items.Cast<string>().Single(s=>s.Contains(second));await Submit(picker);
        Check(Cmd("打开关联原单").IsEnabled && !Cmd("关联原单").IsEnabled,"显式选中同一客户第二笔原单后激活原单入口");
        void Refused(Action action,string label){try{action();}catch(InvalidOperationException){Check(true,label);return;}throw new InvalidOperationException(label);}
        Refused(()=>store.LinkRuleTask(original.Task,owner,first),"不同原单不能覆盖既有关联");
        var newRun=store.RuleHistory(new(join),0,10).Single(r=>r.Event=="arrival-2");
        Refused(()=>store.LinkRuleTask(newRun.Task,owner,outside),"跨客户原单关联在写入层拒绝");
        store.LinkRuleTask(original.Task,owner,second);
        Invoke(Cmd("打开关联原单"));var ledger=await Dialog("更新业务状态");
        Check(Under<TextBox>(ledger).Any(t=>t.Text=="合成标的二"),"执行记录直接打开指定原单的共用表单");ledger.Hide();await NextPaint();await AwaitCenterState(()=>!Operations.IsWorking,"关闭原单");
        Check(SelectedKey()==key && list.Items.Count==2,"关闭原单后保留筛选和选中记录");
        await Press("打开客户");await Customers.DirectoryReady;
        Check(Customers.DetailCustomerId==owner,"执行记录打开正确客户");
        Invoke(ReturnToGroup);await NextPaint();
        string summary=((TextBlock)Operations.FindName("Summary")).Text;
        Check(SelectedKey()==key && summary.Contains("合成入群复核") && summary.Contains("进群") && summary.Contains("待跟进"),"从客户返回还原规则、条件、任务状态及选中项");
        await Press("查看触发规则");Check(SelectedKey()==join.ToString(),"执行记录定位来源规则");
        await Press("返回执行记录");Check(SelectedKey()==key,"来源规则返回原执行记录");
        await CaptureCenter(Path.Combine(docs,"自动化执行记录.png"));
        await Press("打开跟进任务");Check(Operations.ActiveTab=="待跟进" && list.Items.Count==1 && SelectedKey()==key,"只打开本次执行生成的待办");
        await Press("返回执行记录");Check(SelectedKey()==key,"从待办返回原筛选和执行记录");
        await Press("打开跟进任务");await Press("标记完成");await Press("返回执行记录");
        Check(list.Items.Count==1 && list.Items.OfType<ActivityItem>().All(x=>x.Key!=key),"任务完成后按原待跟进筛选移出记录");
        await Press("清除筛选");Select(key);await Press("打开跟进任务");
        Check(Operations.ActiveTab=="已完成" && SelectedKey()==key,"完成的执行记录定位已完成任务");
        await Press("返回执行记录");Select(key);
        Check(Cmd("打开关联原单").IsEnabled && store.RuleHistory(new(join,Done:1),0,10).Single().Reference==second,"已完成仍能打开已关联原单");
        store.SetExcluded(phone,true);
        Check(!store.RuleHistory(new(),0,100).Any(r=>r.Customer==owner),"执行记录遵循排除名单");
        Refused(()=>store.GetRuleRun(original.Task),"客户已排除后拒绝从旧执行记录再次打开");
        store.ImportCustomers(Enumerable.Range(0,52).Select(i=>("+1202544"+i.ToString("D4"),"分页合成"+i)).ToArray());
        var missing=Rule("城市补录","待补城市");store.EnableLocalRule(missing,true);
        store.RunAutomaticRules(missing);
        OpenCenterPage(CenterPage.Find("本地自动化","规则"));Select(missing.ToString());await Press("本规则执行记录");
        Check(list.Items.Count==50,"待补城市规则按客户建待办，执行记录每页最多50条");
        await Press("下一页");var pageKey=SelectedKey();await Press("打开客户");await Customers.DirectoryReady;
        Invoke(ReturnToGroup);await NextPaint();
        Check(((TextBlock)Operations.FindName("Summary")).Text.Contains("第 2 页") && SelectedKey()==pageKey,"跨页从客户返回保留第二页和原任务");
        store.SetCustomerFlag(other,Section.Active,true);
        var hot=Rule("热聊安排","热聊");store.EnableLocalRule(hot,true);store.RunAutomaticRules(hot);
        Check(store.RuleHistory(new(hot),0,100).Any(r=>r.Customer==other) && store.RunAutomaticRules(hot)==0,"热聊标记命中后不重复安排");
        File.WriteAllText(Path.Combine(docs,"automation-links.json"),JsonSerializer.Serialize(passed));
    }
}
