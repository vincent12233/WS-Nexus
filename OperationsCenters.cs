using System;
using System.Linq;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace WSNexus;

public sealed partial class OperationsPage
{
    private string center="";
    internal event Action? DepositRequested;
    internal event Action<CenterPage>? CenterPageRequested;
    internal void OpenDestination(string route,string title)
    {
        if(route=="消息工作台"){
            if(LiveChats.Visibility==Visibility.Visible)return;
            ClearReviewLinks();
            LeaveWorkspace();
            module="普通 WS";center=title;tab="多账号收件箱";
            ShowPrivateDesk();
            return;
        }
        var section=route switch
        {
            "业务管理"=>("数据中心","业务流水"),"AI 与翻译"=>("GPT 助手","运营问答"),
            "运营总览"=>("今日工作台","待办总览"),
            "自动化中心"=>("本地自动化","规则"),_ => (route,"")
        };
        if(section.Item2.Length>0)lastTab[section.Item1]=section.Item2;
        string owner=route switch
        {
            "本地自动化" or "采集任务"=>"自动化",
            "系统设置" or "账号管理"=>"系统管理",
            "GPT 助手"=>"AI 与翻译",
            _=>title
        };
        Display(section.Item1,owner);
    }
    internal void UseGroupAccount(string account)=>AccountPicker.SelectedItem=account;
    internal string ActiveRoute=>module;
    internal string ActiveTab=>tab;
    internal void OpenPage(CenterPage page)
    {
        lastTab[page.Route]=page.Tab;
        Display(page.Route,page.Center);
    }
    private void SizeCenter()
    {
        if(ContextPane!=null)ContextPane.Visibility=LiveChats?.Visibility!=Visibility.Visible && ActualWidth>=920 && ContextHeading.Text.Length>0?Visibility.Visible:Visibility.Collapsed;
    }
    private void SetBrief(string title,string scope,string value)
    {
        BriefKicker.Text=scope;BriefTitle.Text=title;BriefValue.Text=value;Brief.Visibility=Visibility.Visible;
    }
    private void RefreshCenter()
    {
        Brief.Visibility=Visibility.Collapsed;
        BusinessPulse.Visibility=Visibility.Collapsed;
        ContextActions.Children.Clear();ContextHeading.Text=ContextMetric.Text=ContextFacts.Text="";
        void Link(string label,Action action)
        {
            var button=new Button{Content=label,HorizontalAlignment=HorizontalAlignment.Stretch};
            button.Click+=(_,_)=>action();ContextActions.Children.Add(button);
        }
        void SectionLink(string label,string route,string page)=>Link(label,()=>CenterPageRequested?.Invoke(CenterPage.Find(route,page)));
        string Count(string query,params object[] args)=>Store.Query(query,args).Single()[0];
        switch(center)
        {
            case "运营总览" when tab=="待办总览":
                ContextHeading.Text="队列范围";
                ContextFacts.Text="到期跟进按本地日期统计；补档审核按来源普通账号统计；群组提醒和接收失败分别按事件与账号统计。";
                Link("查看到期队列",()=>OpenOverviewQueue(OverviewQueue.Tasks));
                Link("查看群组提醒",()=>OpenOverviewQueue(OverviewQueue.Notices));break;
            case "运营总览":
                ContextHeading.Text="今日到期跟进";
                ContextMetric.Text=Count("SELECT COUNT(*) FROM task t JOIN reporting_customer c ON t.customer_id=c.id WHERE done=0 AND due<=$p0",TodayKey);
                ContextFacts.Text=string.Join(Environment.NewLine,Store.Query("SELECT c.name,t.title,t.due FROM task t JOIN reporting_customer c ON t.customer_id=c.id WHERE done=0 AND due<=$p0 ORDER BY due,t.id LIMIT 5",TodayKey).Select(r=>string.Join("  ·  ",r)));
                SectionLink("查看到期队列","跟进任务","已到期");SectionLink("查看群组提醒","通知","待处理");break;
            case "业务管理":
                ContextHeading.Text="业务跟进";
                ContextMetric.Text=Count("SELECT count(*) FROM task_entry l JOIN task t ON t.id=l.task_id JOIN current_customer c ON c.id=t.customer_id WHERE t.done=0");
                ContextFacts.Text="四个台账中已安排、尚未完成的原单待办。";
                SectionLink("全部待跟进","跟进任务","待跟进");SectionLink("到期队列","跟进任务","已到期");
                Link("打开入金登记与核实",()=>DepositRequested?.Invoke());break;
            case "AI 与翻译" when module=="AI 智能中心":
                break;
            case "AI 与翻译":
                ContextHeading.Text="语言与审核";ContextMetric.Text=Store.Preference("language","简体中文");
                ContextFacts.Text="目标语言"+Environment.NewLine+"问答服务 · "+(Store.Preference("assistant.provider","local")!="local"?"外部服务已选，调用需会话授权":"本地引擎或工作区查询")+Environment.NewLine+"知识库和术语导入待实现。";
                SectionLink("建议审核","AI 智能中心","待审核");SectionLink("模型与语言配置","系统设置","工作区设置");break;
            case "数据分析" when tab is "业务走势" or "业务转化" or "入金汇总":
                ContextHeading.Text="统计口径";
                ContextFacts.Text=tab switch{
                    "业务走势"=>"按登记日期统计笔数。本周截至今天，高低相同的日期取首次出现日。",
                    "业务转化"=>"每种业务和状态分别统计客户数与原单笔数。同一客户可以参与多种业务。",
                    _=>"金额使用已核实入金的核实金额。每种币种分别汇总。"};
                if(tab=="入金汇总")Link("同期入金转化（全部币种）",()=>OpenRelatedAnalysis("业务转化"));
                if(tab=="业务转化")Link("查看同期已核实入金",()=>OpenRelatedAnalysis("入金汇总"));
                SectionLink("查看业务流水","数据中心","业务流水");break;
            case "数据分析":
                ContextHeading.Text="业务类型分布";ContextMetric.Text=Count("SELECT count(*) FROM entry e JOIN reporting_customer c ON c.id=e.customer_id");
                ContextFacts.Text="当前主档 · 全部登记"+Environment.NewLine+string.Join(Environment.NewLine,Store.Query("SELECT kind,count(*) FROM entry e JOIN reporting_customer c ON c.id=e.customer_id GROUP BY kind ORDER BY kind").Select(r=>LedgerCatalog.Name((Section)int.Parse(r[0]))+"   "+r[1]+" 笔"));
                SectionLink("查看业务流水","数据中心","业务流水");break;
            case "自动化" when adminAccount is {} owner:
                ContextHeading.Text="当前接收账号";
                ContextMetric.Text=owner;
                var account=Store.Query("SELECT kind,folder,receiving FROM ("+CrmStore.AccountStates+") WHERE name=$p0",owner).Single();
                ContextFacts.Text=account[0]+" · "+account[2]+Environment.NewLine+(account[1].Length>0?account[1]:"尚未授权本地目录");
                break;
            case "自动化":
                ContextHeading.Text="规则执行";ContextMetric.Text=Store.VisibleRuleRunCount();
                ContextFacts.Text="累计创建的跟进任务"+Environment.NewLine+"后台规则 · "+(Store.Preference("automation.background","on")=="on"?"已启用":"已暂停");
                SectionLink("打开执行历史","本地自动化","执行记录");SectionLink("查看本地接收","采集任务","接收范围");break;
            case "系统管理":
                ContextHeading.Text="工作区与权限";ContextMetric.Text="SQLCipher v"+Count("PRAGMA user_version");
                ContextFacts.Text=(CrmStore.DemoMode?"演示工作区":"普通工作区")+Environment.NewLine+string.Join(Environment.NewLine,Store.Query("SELECT kind,count(*) FROM account WHERE name NOT IN(SELECT name FROM disabled_account) GROUP BY kind").Select(r=>r[0]+"  ·  "+r[1]+" 个启用账号"));
                SectionLink("手机号登记","手机号登记","号码台账");SectionLink("备份与恢复","数据中心","加密备份");SectionLink("日志与诊断","系统管理","操作记录");break;
        }
        SizeCenter();
    }
}
