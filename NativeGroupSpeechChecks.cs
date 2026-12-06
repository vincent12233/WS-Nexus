using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using System.Xml.Linq;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Windows.AppNotifications;

namespace WSNexus;

public sealed partial class AppShell
{
    private async Task CheckGroupSpeech(string docs)
    {
        if(CrmQaWorkspace.Root==null)throw new InvalidOperationException("需要隔离工作区");
        var store=CrmStore.Current;
        const string account=CrmStore.SpeechMonitorAccount,group="220011101@g.us",other="220011102@g.us",
            phone="+12025550151",excluded="+12025550152",body="合成验收正文，只在群发言页展示";
        var checks=new List<string>();
        void Check(bool ok,string note){if(!ok)throw new InvalidOperationException(note);checks.Add(note);}
        var now=DateTimeOffset.UtcNow;
        store.AddCustomer(phone,"合成发言人");store.AddCustomer(excluded,"合成白名单");
        store.ReceiveTargetDirectory(account,"合成监控群",group,"合成目录");
        store.ReceiveTargetDirectory(account,"合成其他群",other,"合成目录");
        store.SetGroupWatch(account,group,true);
        var pin=store.CurrentWatch(group,store.GroupWatches(account).Single(r=>r[0]==group)[1],account)!;
        bool Receive(CrmStore.MemberScopePin scope,string id,string number)=>store.ReceiveGroupSpeech(scope,id,
            new(number[1..]+"@s.whatsapp.net",number),body,now);
        store.ChangeGroupExclusions(account,[excluded],true);
        Check(!Receive(pin,"白名单",excluded),"白名单客户发言跳过");
        Check(!Receive(pin,"未建档","+12025550999"),"未建档号码跳过");
        Check(!store.ReceiveGroupSpeech(pin,"未解析",new("321@lid",""),body,now),"未解析身份跳过");
        Check(!Receive(pin with {Group=other},"其他群",phone) && !Receive(pin with {Account="普通 A"},"其他账号",phone),"其他群及普通账号均不可使用该监控授权");
        NavigateModule("群组监控");
        await GroupDesk.OpenGroup(account,group,3);
        await GroupDesk.ContentReady;
        var list=(ListView)GroupDesk.FindName("Rows");
        Check(Receive(pin,"唯一事件",phone) && !Receive(pin,"唯一事件",phone),"同一发言只入库一次");
        await AwaitCenterState(()=>list.Items.OfType<GroupDetail>().Any(r=>r.Detail==body),"实时刷新正文");
        var only=list.Items.OfType<GroupDetail>().Single();
        Check(only.Title.Contains("合成发言人") && only.CustomerId>0,"页签显示发言人、正文及关联客户");
        AppNotification? notice=null;
        try{
            var deadline=DateTime.UtcNow.AddSeconds(8);
            do{
                notice=(await AppNotificationManager.Default.GetAllAsync()).SingleOrDefault(n=>
                    n.Group==store.WorkspaceId && n.Payload.Contains("kind=speech",StringComparison.Ordinal));
                if(notice==null)await Task.Delay(100);
            }while(notice==null && DateTime.UtcNow<deadline);
            Check(notice!=null,"Windows 通知中心收到群发言");
            var xml=XDocument.Parse(notice!.Payload);
            Check(xml.Descendants("text").Select(e=>e.Value).SequenceEqual(new[]{"群发言提醒","合成发言人 · 合成监控群"}) &&
                !notice.Payload.Contains(body),"系统通知仅显示人和群，载荷不含正文");
            var args=xml.Root!.Attribute("launch")!.Value.Split(';',StringSplitOptions.RemoveEmptyEntries)
                .Select(p=>p.Split('=',2)).ToDictionary(p=>Uri.UnescapeDataString(p[0]),p=>Uri.UnescapeDataString(p[1]));
            await GroupDesk.OpenGroup(account,other,0);
            Check(OpenWindowsNotice(args),"激活 Windows 通知路由");
            await AwaitCenterState(()=>list.SelectedItem is GroupDetail r && r.Key==only.Key && GroupDesk.Group==group && GroupDesk.Tab==3,"通知定位到指定发言");
        }finally{if(notice!=null)await AppNotificationManager.Default.RemoveByIdAsync(notice.Id);}
        store.SetGroupWatch(account,group,false);store.SetGroupWatch(account,group,true);
        Check(!Receive(pin,"过期授权",phone),"停用再启用后拒绝旧监听事件");
        store.ChangeGroupExclusions(account,[phone],true);
        Check(store.SpeechAlert(account,group,long.Parse(only.Key))==null &&
            store.ReadGroupSpeech(account,group,"",0,20,default).Length==0,"加入白名单后列表隐藏，旧通知不能定位");
        Check(store.Query("SELECT COUNT(*) FROM group_speech")[0][0]=="1","排除项和重放均未保存正文");
        File.WriteAllText(Path.Combine(docs,"group-speech.json"),JsonSerializer.Serialize(checks));
    }
}
