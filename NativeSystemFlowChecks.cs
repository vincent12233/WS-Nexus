using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using System.Xml.Linq;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.Windows.AppNotifications;

namespace WSNexus;

public sealed partial class AppShell
{
    private async Task CheckSystemFlow(string docs)
    {
        var results=new List<string>();
        var store=CrmStore.Current;
        const string ordinary="普通 B",dedicated="专用 B",file="同名批次.json",phone="+12025550173";
        string Fixture(string account,string body){
            var folder=Directory.CreateDirectory(Path.Combine(CrmQaWorkspace.Data,account)).FullName;
            store.SetFeed(account,folder);var path=Path.Combine(folder,file);File.WriteAllText(path,body);return path;
        }
        var ordinaryPath=Fixture(ordinary,"""[{"account":"普通 A","id":"wrong","phone":"+12025550173","body":"合成","direction":"收件","at":"2026-12-01T00:00:00Z"}]""");
        var dedicatedPath=Fixture(dedicated,"""[{"type":"进群","id":"wrong","body":"不允许的合成正文"}]""");
        void Check(bool ok,string label){if(!ok)throw new InvalidOperationException(label);results.Add(label);}
        async Task Until(Func<bool> ready,string label){
            var timer=System.Diagnostics.Stopwatch.StartNew();
            while(!ready()){if(timer.Elapsed.TotalSeconds>25)throw new TimeoutException(label);await Task.Delay(120);}
        }
        var rows=(ListView)Operations.FindName("Items");var commands=(CommandBar)Operations.FindName("Commands");
        string Summary()=>((TextBlock)Operations.FindName("Summary")).Text;
        AppBarButton Cmd(string label)=>commands.PrimaryCommands.OfType<AppBarButton>().Single(x=>x.Label==label);
        async Task Press(string label){Invoke(Cmd(label));await NextPaint();await Until(()=>!Operations.IsWorking,label);}
        async Task Filter(string kind,string state,string name){
            Invoke(Cmd("筛选账号"));
            ContentDialog? Find()=>VisualTreeHelper.GetOpenPopupsForXamlRoot(XamlRoot).SelectMany(p=>Under<ContentDialog>(p.Child))
                .FirstOrDefault(d=>Equals(d.Title,"筛选本地账号") && Under<Button>(d).Any(b=>b.IsLoaded && Equals(b.Content,d.PrimaryButtonText)));
            await Until(()=>Find()!=null,"账号筛选表单");var dialog=Find()!;
            foreach(var box in Under<ComboBox>(dialog)){
                var value=Equals(box.Header,"账号类型")?kind:state;box.SelectedIndex=Enumerable.Range(0,box.Items.Count).Single(i=>Equals(box.Items[i],value));
            }
            Under<TextBox>(dialog).Single(t=>Equals(t.Header,"账号名称包含")).Text=name;
            Invoke(Under<Button>(dialog).Single(x=>Equals(x.Content,dialog.PrimaryButtonText)));await NextPaint();await Until(()=>!Operations.IsWorking,"筛选应用");
        }
        ActivityItem One()=>rows.Items.OfType<ActivityItem>().Single();
        await Until(()=>store.AccountAudit(ordinary,true).Length==1 && store.AccountAudit(dedicated,true).Length==1,"两个实际失败批次");
        Check(!store.FailFeed(ordinary,"重复错误") && store.AccountAudit(ordinary,true).Length==1,"同一次失败不重复生成记录");
        Check(store.Query("SELECT id FROM message WHERE source_id='wrong'").Length==0 &&
            store.AccountAudit(dedicated,true).Single()[5].Contains("元数据"),"普通账号拒绝异账号消息，专用账号拒绝私聊正文");
        OpenCenterPage(CenterPage.Find("系统管理","账号管理"));
        await Filter("普通 WS","失败","B");
        Check(One().Key==ordinary && One().Detail.Contains(file),"账号按类型、名称与接收状态联合筛选");
        await Press("管理本地接收");
        Check(One().Key==ordinary && One().Detail.Contains(Path.GetDirectoryName(ordinaryPath)!) && Summary().Contains("私聊"),"账号定位本地授权目录和接收权限");
        await Press("失败批次与原因");
        Check(One().Title==file && One().Detail.Contains("账号与授权") && !One().Detail.Contains("元数据"),"同名失败批次按账号展示真实文件和原因");
        await CaptureCenter(Path.Combine(docs,"失败批次与原因.png"));
        File.WriteAllText(ordinaryPath,JsonSerializer.Serialize(new[]{new{account=ordinary,id="admin-fixed",phone,body="已核对",direction="收件",at=DateTimeOffset.UtcNow}}));
        await Press("恢复或重试");
        Check(One().Title==file && Summary().Contains("接收中"),"重试保留原失败证据并刷新当前接收状态");
        await Press("返回账号管理");
        Check(rows.Items.Count==0 && rows.SelectedItem==null && Summary().Contains("普通 WS") && Summary().Contains("失败"),"返回保留原筛选，已恢复的账号移出失败名单");
        await Until(()=>store.Query("SELECT account FROM message WHERE source_id='admin-fixed'").Length==1,"接收器读入更正批次");
        await Filter("普通 WS","全部状态","B");await Press("账号操作日志");
        var logs=rows.Items.OfType<ActivityItem>().ToArray();
        Check(logs.Any(r=>r.Title=="本地批次入库" && r.Detail.Contains(file)) && logs.Any(r=>r.Title=="本地接收失败") &&
            logs.Any(r=>r.Title=="接收中") && logs.All(r=>!r.Detail.Contains(dedicated)),"账号日志可追溯失败、重试和入库且不串号");
        await Press("管理本地接收");await Press("查看接收批次");Check(One().Title.StartsWith(ordinary),"成功批次复用原有接收历史");
        await Press("返回账号管理");
        Check((rows.SelectedItem as ActivityItem)?.Key==ordinary && One().Detail.Contains("接收中"),"状态仍匹配时返回定位原账号");
        await Filter("专用 WS","失败","B");await Press("管理本地接收");
        Check(Summary().Contains("群组名册") && One().Detail.Contains(Path.GetDirectoryName(dedicatedPath)!),"专用账号仅展示群资料接收范围");
        await Press("失败批次与原因");Check(One().Detail.Contains("元数据"),"处理普通账号后专用账号仍保留自己的失败原因");
        await Press("返回账号管理");await CaptureCenter(Path.Combine(docs,"账号管理.png"));
        var eventTime=DateTimeOffset.UtcNow;
        store.SetGroup(dedicated,"SYS-QA","专项合成群",true);
        store.ApplySyntheticBatch([new(dedicated,"SYS-QA","sys-join","进群",eventTime,phone),
            new(dedicated,"SYS-QA","sys-leave","退群",eventTime.AddSeconds(1),phone)]);
        await Until(()=>store.Query("SELECT event_id FROM notice_delivery WHERE account=$p0 AND group_id='SYS-QA'",dedicated).Length==2,"成员提醒实际送达队列");
        if(windowsNoticeError!=null)throw new InvalidOperationException("Windows 通知注册："+windowsNoticeError);
        var recent=await AppNotificationManager.Default.GetAllAsync();
        Dictionary<string,string> Args(AppNotification n){
            var launch=XElement.Parse(n.Payload).Attribute("launch")?.Value??"";
            // AppNotificationBuilder separates launch arguments with semicolons; a flag has no value.
            return launch.Split(';').Select(entry=>entry.Split('=',2)).ToDictionary(parts=>parts[0],parts=>parts.Length==2?parts[1]:"");
        }
        var wait=System.Diagnostics.Stopwatch.StartNew();
        while(!recent.Any(n=>n.Group==store.WorkspaceId && Args(n).GetValueOrDefault("kind")=="groups") && wait.Elapsed.TotalSeconds<8){
            await Task.Delay(150);recent=await AppNotificationManager.Default.GetAllAsync();
        }
        var ours=recent.Where(n=>n.Group==store.WorkspaceId).Select(Args).ToArray();
        var groupRoute=ours.FirstOrDefault(a=>a.GetValueOrDefault("kind")=="groups");
        Check(groupRoute!=null && OpenWindowsNotice(groupRoute) && Operations.ActiveTab=="待处理","Windows 成员提醒可打开待处理群组通知");
        var routes=ours.Where(a=>a.GetValueOrDefault("kind")=="failure").ToArray();
        Check(routes.Count(a=>a.GetValueOrDefault("account")==ordinary)==1 && routes.Count(a=>a.GetValueOrDefault("account")==dedicated)==1,
            "Windows 通知中心收到两个账号各一条真实失败通知");
        var route=routes.Single(a=>a["account"]==dedicated);
        Check(OpenWindowsNotice(route) && Operations.ActiveTab=="接收失败" && One().Detail.Contains("元数据"),"实际系统通知携带的参数能打开对应账号的失败记录");
        route["workspace"]="other";
        Check(!OpenWindowsNotice(route),"拒绝其他工作区的通知跳转");
        await AppNotificationManager.Default.RemoveByGroupAsync(store.WorkspaceId);
        File.WriteAllText(Path.Combine(docs,"system-flow.json"),JsonSerializer.Serialize(results));
    }
}
