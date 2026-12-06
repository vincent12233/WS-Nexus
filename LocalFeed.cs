using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Storage.Pickers;

namespace WSNexus;

internal sealed class LocalFeed
{
    private readonly DispatcherTimer timer=new(){Interval=TimeSpan.FromSeconds(8)};
    private string lastError="";
    private bool working;
    internal event Action<string,bool>? Update;
    internal event Action<FeedAlert>? DesktopAlert;
    private readonly Microsoft.UI.Dispatching.DispatcherQueue dispatcher = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
    private int generation;
    private readonly ILocalIntake intake;
    private readonly IAccountDirectory accounts;
    private readonly ILocalAutomation automation;
    internal LocalFeed(ILocalIntake intake,IAccountDirectory accounts,ILocalAutomation automation)
    {
        this.intake=intake;
        this.accounts=accounts;
        this.automation=automation;
        timer.Tick+=(_,_)=>{ _ = Tick(); };
    }
    internal void Start(){ generation++; timer.Start(); }
    internal void Stop(){ generation++; timer.Stop(); }
    private async Task Tick()
    {
        if(working)return;
        working=true;
        int request=generation;
        var notices=new List<string>();
        var errors=new List<string>();
        var alerts=new List<FeedAlert>();
        try { (notices,errors)=await Task.Run(()=>Scan(alerts)).ConfigureAwait(false); }
        catch(Exception ex){errors.Add(ex.Message);}
        dispatcher.TryEnqueue(() => {
            working=false;
            if(request!=generation) return;
            if(notices.Count>0){
                string brief=string.Join("\n",notices.Take(3));
                if(notices.Count>3)brief+="\n另有 "+(notices.Count-3)+" 项更新，可在通知与来源记录中查看。";
                Update?.Invoke(brief,false);
            }
            var error=string.Join("\n",errors);
            if(error.Length>0 && lastError!=error) Update?.Invoke(error,true);
            lastError=error;
            foreach(var alert in alerts.Distinct())DesktopAlert?.Invoke(alert);
        });
    }
    private (List<string>,List<string>) Scan(List<FeedAlert> alerts)
    {
        var notices=new List<string>();var errors=new List<string>();
        intake.RecoverGroupEvents();
        if(automation.RunAutomaticRules()>0)notices.Add("本地自动化已生成跟进任务。");
        if (CrmStore.DemoMode && intake.RunDemoAvatarJobs() > 0) notices.Add("演示头像已更新。");
        foreach(var source in accounts.ReceivingAccounts())
        {
            try
            {
                CrmQaWorkspace.ValidateFolder(source.Folder);
                foreach(var path in Directory.EnumerateFiles(source.Folder,"*.json").OrderBy(p=>p,StringComparer.OrdinalIgnoreCase))
                {
                    try
                    {
                        string notice=intake.ProcessFeed(source.Name,source.Kind,source.Folder,path);
                        if(notice.Length>0)notices.Add(notice);
                    }
                    catch(Exception ex){if(intake.RecordFeedFailure(source.Name,ex.Message,Path.GetFileName(path),source.Folder) is {} alert)alerts.Add(alert);errors.Add(source.Name+" / "+Path.GetFileName(path)+" · "+ex.Message);break;}
                }
            }
            catch(Exception ex){if(intake.RecordFeedFailure(source.Name,ex.Message,null,source.Folder) is {} alert)alerts.Add(alert);errors.Add(source.Name+" · "+ex.Message);}
        }
        var members=intake.TakeMemberAlerts();
        notices.AddRange(members.Select(item=>item.Summary));
        alerts.AddRange(members.Select(item=>item.Alert));
        return (notices,errors);
    }
}

public sealed partial class OperationsPage
{
    private void AccountFeedCommands()
    {
        ActionButton("接收本地目录",Symbol.Folder,async ()=>{
            string account=Selected().Key;
            var picker=new FolderPicker();picker.FileTypeFilter.Add("*");
            WinRT.Interop.InitializeWithWindow.Initialize(picker,App.WindowHandle);
            var folder=await picker.PickSingleFolderAsync();if(folder==null)return;
            await WorkspaceForms.Form(this,"启用本地文件接收","开始接收",()=>Store.SetFeed(account,folder.Path),
                new TextBlock{Text=account+" 将在程序运行期间自动处理此目录中的 JSON 批次，包括已有文件和随后新增的文件。\n"+folder.Path,TextWrapping=TextWrapping.Wrap});
        });
        ActionButton("停止接收",Symbol.Stop,()=>Done(()=>Store.SetFeed(Selected().Key,"")));
    }
}

