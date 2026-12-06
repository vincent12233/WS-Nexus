using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.UI.Xaml.Controls;

namespace WSNexus;

public sealed partial class AppShell
{
    private async Task CheckMonitorLogin(string docs)
    {
        if(CrmQaWorkspace.Root==null || !File.ReadLines(Path.Combine(AppContext.BaseDirectory,"WsLogin","login.mjs")).First().Equals("// WS Nexus synthetic monitor login transport"))
            throw new InvalidOperationException("需要隔离工作区和合成登录组件。");
        var store=CrmStore.Current;
        const string original="专用 A", oldGroup="220011111@g.us", newGroup="220022222@g.us";
        if(store.ResolveMonitorLogin(original,original,new string('a',64))!=original)throw new InvalidOperationException();
        store.ReceiveMonitorDirectory(original,DateTimeOffset.UtcNow,[new(oldGroup,"原号码的群")]);
        store.SetGroupWatch(original,oldGroup,true);
        store.SavePreference("ws.groups.scope/"+original,JsonSerializer.Serialize(new WsDeviceSession.GroupScope("single","原号码的群",oldGroup)));
        NavigateModule("群组监控");
        GroupDesk.SelectAccount(original);await GroupDesk.ContentReady;
        var list=(ListView)GroupDesk.FindName("Groups");
        var session=WsDeviceSession.ForMonitor(original);
        session.Start(original);
        try{
            await AwaitCenterState(()=>GroupDesk.Account!=original && list.Items.OfType<GroupChoice>().Any(g=>g.Id==newGroup),"同一登录位置换号后自动显示新号码的群");
            var selected=GroupDesk.Account;
            if(list.Items.OfType<GroupChoice>().Any(g=>g.Id==oldGroup || g.Watching) ||
                store.GroupWatches(original).Single()[0]!=oldGroup ||
                store.Preference("ws.monitor.active","")!=selected || !WsDeviceSession.ForMonitor(selected).Busy)
                throw new InvalidOperationException("旧目录、勾选或登录归属错误。");
            File.WriteAllText(Path.Combine(docs,"monitor-login.json"),JsonSerializer.Serialize(new{passed=true,switched=true,newDirectory=true,oldWatchPreserved=true}));
        }finally{WsDeviceSession.StopAll();}
    }
}
