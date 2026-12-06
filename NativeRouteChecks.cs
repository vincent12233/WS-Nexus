using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace WSNexus;

public sealed partial class AppShell
{
    private async Task CheckRoutes(string docs,Action<bool,string> check)
    {
        var dir=Directory.CreateDirectory(Path.Combine(docs,"routes")).FullName;
        var catalog=new List<object>();
        string[] panels=["QueueBoard","ReadingGrid","AssistantPanel","WeeklyTrend","Preferences","GroupReportPanel","RegistryPanel","DirectoryHost"];
        string[] Active()=>panels.Where(n=>((FrameworkElement)Operations.FindName(n)).Visibility==Visibility.Visible).ToArray();
        foreach(var route in new[]{"今日工作台","普通 WS","专用 WS","跟进任务","AI 智能中心","数据分析","来源管理","账号管理","数据中心","系统管理","分类视图","GPT 助手","本地自动化","系统设置","采集任务","通知"}){
            NavigateModule(route);await NextPaint();
            var labels=CenterPage.All.Where(p=>p.Route==route).Select(p=>p.Tab).ToHashSet();
            foreach(var tab in ((StackPanel)Operations.FindName("Tabs")).Children.OfType<ToggleButton>().Where(t=>labels.Contains((string)t.Content))){
                tab.IsChecked=true;UpdateLayout();await NextPaint();
                string label=(string)tab.Content;
                string expected=(route,label) switch{
                    ("今日工作台","待办总览")=>"QueueBoard",("数据分析","业务走势")=>"WeeklyTrend",("数据分析","群组入金明细")=>"GroupReportPanel",("来源管理","来源明细")=>"DirectoryHost",
                    ("GPT 助手",_)=>"AssistantPanel",(_,"工作区设置")=>"Preferences",_=>"ReadingGrid"};
                if(!Active().SequenceEqual(new[]{expected}))throw new InvalidOperationException(route+" / "+label+" 主面板不符（实际 "+string.Join("、",Active())+"）");
                var file=route+"-"+label+".png";await SaveWindowImage(Path.Combine(dir,file));
                var commands=((CommandBar)Operations.FindName("Commands")).PrimaryCommands.OfType<AppBarButton>().Select(b=>b.Label).ToArray();
                catalog.Add(new{route,tab=label,expected,screenshot=file,commands});
            }
        }
        File.WriteAllText(Path.Combine(dir,"pages.json"),System.Text.Json.JsonSerializer.Serialize(catalog));
        check(catalog.Count==51,"16 条运营路由和 51 个页签逐页独占面板并截图");
        NavigateModule("数据分析");
        ((StackPanel)Operations.FindName("Tabs")).Children.OfType<ToggleButton>().Single(t=>Equals(t.Content,"业务走势")).IsChecked=true;
        for(int i=0;i<50;i++){
            NavigateModule("GPT 助手");if(!Active().SequenceEqual(new[]{"AssistantPanel"}))throw new InvalidOperationException("助手面板状态");
            NavigateModule("数据分析");if(!Active().SequenceEqual(new[]{"WeeklyTrend"}))throw new InvalidOperationException("走势面板状态");
        }
        check(true,"GPT 与业务走势往返 50 次均独占面板");
    }
}
