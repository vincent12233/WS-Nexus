using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.UI.Xaml.Controls;

namespace WSNexus;

public sealed partial class AppShell
{
    private async Task CheckCatalogDialogue(string docs)
    {
        var store=CrmStore.Current;
        if(CrmQaWorkspace.Root==null || store.WorkspaceKind!="普通" || store.DirectoryCounts()[0]!=0)
            throw new InvalidOperationException("需要独立的普通空测试库。");
        var results=new List<string>();
        var now=DateTimeOffset.UtcNow;
        void Check(bool value,string label){if(!value)throw new InvalidOperationException(label);results.Add(label);}
        NavigateModule("群组监控");await GroupDesk.ContentReady;
        var groups=(ListView)GroupDesk.FindName("Groups");
        await Task.Run(()=>store.ReceiveGroupDirectory("专用 A",now,[new("S-1","合成小组"),new("S-2","合成小组")]));
        await AwaitCenterState(()=>groups.Items.Count==2,"新群自动出现在当前目录");
        await GroupDesk.OpenGroup("专用 A","S-2",1);
        await Task.Run(()=>store.ReceiveGroupDirectory("专用 A",now.AddMinutes(1),[new("S-2","合成更名群")]));
        await AwaitCenterState(()=>groups.SelectedItem is GroupChoice {Id:"S-2",Title:"合成更名群"} && GroupDesk.Tab==1,"改名后保留当前群及页签");
        Check(groups.Items.Count==2,"后台接收目录自动显示、同名群独立、改名保留页签");
        await CaptureCenter(Path.Combine(docs,"自动发现群目录.png"));
        GroupDesk.SelectAccount("专用 B");await GroupDesk.ContentReady;
        Check(groups.Items.Count==0,"无群账号清空上一个账号的群目录");
        const string phone="+12025550171";var customer=store.AddCustomer(phone,"合成问答客户");
        store.ReceiveMessages([new("普通 A","q",phone,"你投资多久了？","发件",now),new("普通 A","a",phone,"3年","收件",now.AddMinutes(1))]);
        OpenCenterPage(CenterPage.Find("AI 智能中心","待审核"));
        var items=(ListView)Operations.FindName("Items");
        var row=items.Items.Cast<ActivityItem>().Single();
        Check(row.Title.Contains("投资年限") && row.Detail.Contains("本账号：你投资多久了？") && row.Detail.Contains("客户：3年"),
            "补档审核显示提问与回答："+row.Title+" / "+row.Detail.ReplaceLineEndings(" "));
        await CaptureCenter(Path.Combine(docs,"对话补档审核.png"));
        Check(store.FindCustomer(customer)!.Years==null,"查看建议保留主档原值");
        items.SelectedItem=row;
        var commands=(CommandBar)Operations.FindName("Commands");
        Invoke(commands.PrimaryCommands.OfType<AppBarButton>().Single(b=>b.Label=="采纳并补档"));
        await AwaitCenterState(()=>!Operations.IsWorking && store.FindCustomer(customer)!.Years==3,"原生界面采纳三年建议");
        Check(store.FindCustomer(customer)!.Investor==null,"采纳投资年限不会推断股民身份");
        File.WriteAllText(Path.Combine(docs,"catalog-ui.json"),JsonSerializer.Serialize(new{passed=results}));
    }
}
