using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Storage.Pickers;

namespace WSNexus;

public sealed partial class OperationsPage
{
    private async Task ExportPortable()
    {
        var secret=new PasswordBox{Header="换机口令（至少 12 个字符）"};
        var repeat=new PasswordBox{Header="再次输入口令"};
        if(!await WorkspaceForms.Form(this,"创建换机资料包","选择保存位置",()=>{
            if(secret.Password.Length<12||secret.Password!=repeat.Password)throw new ArgumentException("请填写一致的口令，至少 12 个字符。");
        },secret,repeat))return;
        var picker=new FileSavePicker{SuggestedFileName="WS-Nexus-"+DateTime.Now.ToString("yyyyMMdd")};
        picker.FileTypeChoices.Add("加密资料包",new List<string>{".wsbackup"});
        WinRT.Interop.InitializeWithWindow.Initialize(picker,App.WindowHandle);
        var file=await picker.PickSaveFileAsync();if(file==null)return;
        string password=secret.Password;
        await Task.Run(()=>Store.ExportPortable(file.Path,password));
        Notify("加密资料包已校验，接收目录绑定已从副本移除。");
    }
    internal Func<Task<string?>> PickRestoreFile {get;set;}=()=>WorkspaceFiles.Pick(".wsbackup");
    private async Task ImportPortable()
    {
        var file=await PickRestoreFile();if(file==null)return;
        var secret=new PasswordBox{Header="资料包口令"};
        var fingerprint=WorkspaceForms.Text("异机资料包：输入从来源设备独立核对的 SHA-256");
        if(!await WorkspaceForms.Form(this,"查看备份信息","校验来源",()=>{},secret,fingerprint))return;
        string key=secret.Password, digest=fingerprint.Text;
        var info=await Task.Run(()=>Store.InspectBackup(file,key,digest));
        if(await WorkspaceForms.Form(this,"恢复换机资料包","确认恢复",()=>Store.ImportPortable(file,key,digest,info),
            new TextBlock{Text=info.Summary+"\n目标："+Store.WorkspaceKind+"工作区 "+Store.WorkspaceId+"\n恢复前保存安全副本。",TextWrapping=TextWrapping.Wrap}))
            Notify("本地资料已恢复。");
    }
    private void Retention(List<ActivityItem> rows)
    {
        Summary.Text="默认持续保留私聊原文。仅在确认预览后清理。";
        foreach(var r in Store.Query("""
            SELECT a.name,COUNT(m.id),COUNT(t.message_id) FROM account a LEFT JOIN message m ON m.account=a.name
            LEFT JOIN cleared_message t ON t.message_id=m.id WHERE a.kind='普通 WS' GROUP BY a.name ORDER BY a.name
            """))rows.Add(new(r[0],r[0],$"保留正文 {int.Parse(r[1])-int.Parse(r[2])} 条，已清理 {r[2]} 条"));
        ActionButton("预览到期范围",Symbol.Find,PreviewRetention);
    }
    private async Task PreviewRetention()
    {
        string account=Selected().Key;
        var day=new CalendarDatePicker{Header="清理早于此日的普通私聊（UTC 零点）",Date=DateTimeOffset.Now.AddDays(-90)};
        CrmStore.RetentionPlan? plan=null;
        if(!await WorkspaceForms.Form(this,"选择保留范围 · "+account,"预览",()=>{
            if(day.Date is not {} date||date.Date>DateTime.UtcNow.Date)throw new ArgumentException("请选择今天或更早的日期。");
            plan=Store.PreviewRetention(account,new DateTimeOffset(date.Date,TimeSpan.Zero));
        },day)||plan==null)return;
        string info=$"{account} · {plan.Before[..10]} 之前\n可清理正文 {plan.Eligible} 条，待审核保护 {plan.Protected} 条。\n清理这些消息的译文、回复建议及相关会话摘要。手工草稿、业务记录和已有备份保留。";
        if(plan.Eligible==0){await WorkspaceForms.Notice(this,info);return;}
        if(await WorkspaceForms.Form(this,"确认清理私聊正文","清理以上范围",()=>Store.ClearExpired(plan),new TextBlock{Text=info,TextWrapping=TextWrapping.Wrap}))
            Notify($"已清理 {plan.Eligible} 条私聊正文。");
    }
}
