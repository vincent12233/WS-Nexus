using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml.Controls;

namespace WSNexus;

public sealed partial class OperationsPage
{
    private sealed record AccountFilter(string? Kind=null,string? State=null,string Name="");
    private AccountFilter adminFilter=new();
    private string? adminAccount,requestedAdminAccount;

    internal void OpenAccountSection(string account,string target)
    {
        requestedAdminAccount=account;
        try{
            if(target=="操作记录")CenterPageRequested?.Invoke(CenterPage.Find("系统管理",target));
            else OpenAccountFeed(account,target);
        }
        finally{requestedAdminAccount=null;}
    }

    private void ReturnToAccount(string owner)
    {
        CenterPageRequested?.Invoke(CenterPage.Find("系统管理","账号管理"));
        var row=Items.Items.OfType<ActivityItem>().FirstOrDefault(r=>r.Key==owner);
        Items.SelectedItem=row;
        if(row!=null){Items.ScrollIntoView(row);Items.Focus(Microsoft.UI.Xaml.FocusState.Programmatic);}
        else Notify("账号状态已更新，已移出当前筛选结果。");
    }

    private void AccountReturnCommands(string owner)
    {
        ActionButton("返回账号管理",Symbol.Back,()=>Done(()=>ReturnToAccount(owner)));
        if(tab!="操作记录")ActionButton("账号操作日志",Symbol.Document,()=>Done(()=>OpenAccountSection(owner,"操作记录")));
    }

    private void ManagedAccountList(List<ActivityItem> rows)
    {
        Summary.Text=string.Join(" · ",new[]{adminFilter.Kind??"全部类型",adminFilter.State??"全部状态",adminFilter.Name}.Where(s=>s.Length>0));
        foreach(var r in Store.ManagedAccounts(adminFilter.Kind,adminFilter.State,adminFilter.Name))
            rows.Add(new(r[0],r[0],r[1]+" · "+r[4]+" · "+r[3]+"\n"+(r[2]==""?"手工录入和导入":r[2])+(r[3]=="失败"?"\n"+r[5]:"")));
        ActionButton("筛选账号",Symbol.Filter,FilterManagedAccounts);
        if(adminFilter!=new AccountFilter())ActionButton("清除筛选",Symbol.Clear,()=>Done(()=>adminFilter=new()));
        if(rows.Count==0)return;
        ActionButton("管理本地接收",Symbol.Folder,()=>Done(()=>OpenAccountSection(Selected().Key,"接收范围")));
        ActionButton("失败批次与原因",Symbol.ReportHacked,()=>Done(()=>OpenAccountSection(Selected().Key,"接收失败")));
        ActionButton("账号操作日志",Symbol.Document,()=>Done(()=>OpenAccountSection(Selected().Key,"操作记录")));
    }

    private async Task FilterManagedAccounts()
    {
        var kind=WorkspaceForms.Choice("账号类型","全部类型","普通 WS","专用 WS");
        var state=WorkspaceForms.Choice("账号或接收状态","全部状态","已启用","已停用","未配置","接收中","已暂停","失败","已取消");
        var name=WorkspaceForms.Text("账号名称包含",adminFilter.Name);
        kind.SelectedItem=adminFilter.Kind??"全部类型";state.SelectedItem=adminFilter.State??"全部状态";
        await WorkspaceForms.Form(this,"筛选本地账号","应用",()=>adminFilter=new(
            kind.SelectedIndex>0?WorkspaceForms.Value(kind):null,state.SelectedIndex>0?WorkspaceForms.Value(state):null,name.Text.Trim()),kind,state,name);
    }

    private string ReceiveScope(string owner)
    {
        var row=Store.Query("SELECT kind FROM account WHERE name=$p0",owner).Single();
        return owner+" · "+row[0]+" · "+(row[0]=="专用 WS"?"群组名册、成员事件与指定消息回执":"授权本地私聊批次");
    }

    private void RetryFeed(Func<string> owner)=>ActionButton("恢复或重试",Symbol.Play,()=>Done(()=>Store.FeedState(owner(),"接收中")));

    private static string EventTime(string stamp)=>DateTimeOffset.TryParse(stamp,out var time)?time.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss"):stamp;

    private void ShowFailedBatches(List<ActivityItem> rows,string owner)
    {
        var current=Store.Query("SELECT receiving,result,enabled FROM ("+CrmStore.AccountStates+") WHERE name=$p0",owner).Single();
        var failures=Store.AccountAudit(owner,true);
        string Description(string[] item)=>(item[4].Length>0?item[4]+" · ":"")+item[5];
        Summary.Text=owner+" · 当前"+current[0]+" · 历次失败记录";
        if(current[0]=="失败" && !failures.Any(r=>Description(r)==current[1]))
            rows.Add(new("legacy","当前失败 · 旧版摘要",current[1]));
        foreach(var row in failures)
            rows.Add(new(row[0],row[4].Length>0?row[4]:"接收异常",EventTime(row[1])+" · "+row[3]+"\n"+row[5]));
        if(current[0]=="失败" && current[2]=="已启用")RetryFeed(()=>owner);
        ActionButton("管理本地接收",Symbol.Folder,()=>Done(()=>OpenAccountSection(owner,"接收范围")));
        ActionButton("查看接收批次",Symbol.List,()=>Done(()=>OpenAccountSection(owner,"处理批次")));
    }

    private void ShowAccountLog(List<ActivityItem> rows)
    {
        if(adminAccount is {} owner){
            Summary.Text=owner+" · 账号管理及本地接收日志";
            AccountReturnCommands(owner);
            ActionButton("管理本地接收",Symbol.Folder,()=>Done(()=>OpenAccountSection(owner,"接收范围")));
            ActionButton("失败批次与原因",Symbol.ReportHacked,()=>Done(()=>OpenAccountSection(owner,"接收失败")));
        }
        foreach(var r in Store.AccountAudit(adminAccount)){
            var details=string.Join(" · ",new[]{r[4],r[5],r[6]}.Where(s=>s.Length>0));
            rows.Add(new(r[0],r[2],EventTime(r[1])+"  "+(r[3].Length>0 && r[3]!=r[5]?r[3]+"  ":"")+details));
        }
    }
}
