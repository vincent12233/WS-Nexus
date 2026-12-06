using System;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;

namespace WSNexus;

public sealed partial class AppShell
{
    private async Task Soak(string docs)
    {
        var store=CrmStore.Current;
        if(!CrmStore.DemoMode||CrmStore.PreviewDataFolder==null)throw new InvalidOperationException("需要隔离演示库");
        var path=Path.Combine(docs,"soak.jsonl");
        var clock=Stopwatch.StartNew();
        double last=0,maxGap=0;int beats=0;
        var pulse=new DispatcherTimer {Interval=TimeSpan.FromMilliseconds(100)};
        pulse.Tick+=(_,_)=>{double now=clock.Elapsed.TotalMilliseconds;maxGap=Math.Max(maxGap,now-last);last=now;beats++;};
        pulse.Start();
        try
        {
            var first=store.InspectBackup(store.Backup());
            if(first.Version!=CrmStore.CurrentVersion)throw new InvalidDataException("初始快照版本错误");
            store.AddLocalRule("长稳合成回访","VIP",1);
            long rule=long.Parse(store.Query("SELECT id FROM local_rule WHERE title=$p0","长稳合成回访")[0][0]);
            store.EnableLocalRule(rule,true);
            int scheduled=store.RunAutomaticRules(rule);
            if(scheduled<=0)throw new InvalidDataException("未生成预期跟进任务");
            int i=0;
            while(true)
            {
                var slot=i%2==0?"A":"B";
                StylePicker.SelectedIndex=i%3;
                NavigateModule("群组监控");
                GroupDesk.SelectAccount("专用 "+slot);await GroupDesk.ContentReady;
                GroupDesk.SelectTab(i%3);await GroupDesk.ContentReady;
                if(GroupDesk.Account!="专用 "+slot)throw new InvalidOperationException("群组账号状态不符");
                var group=GroupDesk.Group;
                NavigateModule("消息工作台");
                Operations.SelectDemoSlot(slot);
                await NextPaint();
                var active=(string?)((Microsoft.UI.Xaml.Controls.ComboBox)Operations.FindName("AccountPicker")).SelectedItem;
                if(active!="普通 "+slot)throw new InvalidOperationException("消息账号状态不符");
                var expected=store.Query("SELECT count(*) FROM member WHERE account=$p0","专用 "+slot)[0][0];
                using var process=Process.GetCurrentProcess();
                File.AppendAllText(path,JsonSerializer.Serialize(new {elapsedMs=clock.ElapsedMilliseconds,utc=DateTimeOffset.UtcNow,slot,group,theme,active,members=expected,beats,maxGap,workingSet=process.WorkingSet64,managed=GC.GetTotalMemory(false),schema=store.Query("PRAGMA user_version")[0][0],ruleRuns=store.Query("SELECT count(*) FROM rule_run")[0][0],feeds=store.Query("SELECT state,count(*) FROM feed_state GROUP BY state")})+Environment.NewLine);
                if(clock.Elapsed>=TimeSpan.FromHours(1))break;
                i++;maxGap=0;
                await Task.Delay(TimeSpan.FromSeconds(30));
            }
            var lastSnapshot=store.InspectBackup(store.Backup());
            if(lastSnapshot.Id!=first.Id||lastSnapshot.Version!=CrmStore.CurrentVersion||store.RunAutomaticRules(rule)!=0||
                int.Parse(store.Query("SELECT count(*) FROM rule_run WHERE rule_id=$p0",rule)[0][0])!=scheduled||
                beats==0||clock.Elapsed.TotalMinutes<60)throw new InvalidDataException("长稳结束时数据库或规则记账不一致");
            File.WriteAllText(Path.Combine(docs,"soak-result.json"),JsonSerializer.Serialize(new {passed=true,elapsedMs=clock.ElapsedMilliseconds,beats,scheduled,schema=lastSnapshot.Version,snapshotVerified=true}));
        }
        finally{pulse.Stop();}
    }
}
