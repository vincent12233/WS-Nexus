using System.Linq;
using Microsoft.UI.Xaml;
using System;

namespace WSNexus;

public partial class App : Application
{
    private Window? mainWindow;
    private WorkspaceTray? workspaceTray;
    private Microsoft.Windows.AppLifecycle.AppInstance? workspaceInstance;

    private void AttachWorkspace(Window window)
    {
        workspaceTray=new WorkspaceTray(window);
        WsDeviceSession.ResumeWorkspaceConnections();
    }
    internal bool CanEnterMaintenance=>mainWindow?.Content is AppShell && workspaceInstance?.IsCurrent==true && CrmQaWorkspace.Root==null && !CrmStore.DemoMode;
    internal async System.Threading.Tasks.Task EnterDataMaintenance(FrameworkElement host){
        if(!CanEnterMaintenance)return;
        var prompt=new Microsoft.UI.Xaml.Controls.ContentDialog{
            XamlRoot=host.XamlRoot,Title="进入资料库维护",
            Content="将保存草稿、关闭当前工作区并暂停本机同步。在工作区入口核对资料库后，可确认清空。",
            PrimaryButtonText="进入维护",CloseButtonText="取消",DefaultButton=Microsoft.UI.Xaml.Controls.ContentDialogButton.Close
        };
        if(await prompt.ShowAsync()!=Microsoft.UI.Xaml.Controls.ContentDialogResult.Primary || !CanEnterMaintenance)return;
        ((AppShell)mainWindow!.Content).SaveInboxBeforeExit();
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath!,"--data-maintenance "+Environment.ProcessId){UseShellExecute=false});
        workspaceTray?.AllowExit();mainWindow.Close();Exit();
    }
    internal void RestartUpdated(Version version)
    {
        if(mainWindow==null || version<=DesktopReleaseFeed.Current)return;
        var exe=System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Programs","WSNexus",version.ToString(),"WSNexus.exe");
        if(mainWindow.Content is AppShell shell)shell.SaveInboxBeforeExit();
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe,"--after-update "+Environment.ProcessId){UseShellExecute=false});
        workspaceTray?.AllowExit();
        mainWindow.Close();
        Exit();
    }
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr handle);
    internal static IntPtr WindowHandle { get; private set; }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();
    internal static bool RoutingChatNotice {get;set;}
    internal static bool ChatWindowActive=>!RoutingChatNotice && WindowHandle!=IntPtr.Zero && GetForegroundWindow()==WindowHandle;

    public App()
    {
        InitializeComponent();
    }

    private static void ConfigureWindowBounds(Window window)
    {
        if(window.AppWindow.Presenter is not Microsoft.UI.Windowing.OverlappedPresenter presenter)return;
        var area=Microsoft.UI.Windowing.DisplayArea.GetFromWindowId(window.AppWindow.Id,Microsoft.UI.Windowing.DisplayAreaFallback.Primary).WorkArea;
        double scale=GetDpiForWindow(WindowHandle)/96d;
        // Preferred tracking limits are physical window pixels; retain the usable work area on small displays.
        presenter.PreferredMinimumWidth=Math.Min(area.Width,(int)Math.Ceiling(612*scale));
        presenter.PreferredMinimumHeight=Math.Min(area.Height,(int)Math.Ceiling(556*scale));
    }

    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        var inputs=Environment.GetCommandLineArgs()[1..];
        bool maintenance=inputs.Length==2 && inputs[0]=="--data-maintenance";
        if(inputs.Length==2 && (maintenance || inputs[0]=="--after-update") && int.TryParse(inputs[1],out int old) && old>0 && old!=Environment.ProcessId){
            try{
                using var prior=System.Diagnostics.Process.GetProcessById(old);
                if(prior.ProcessName=="WSNexus")await prior.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(30));
            }catch(ArgumentException){}catch(TimeoutException){if(maintenance){Exit();return;}}
            inputs=[];
        }
        WindowsNotices? notifications=null;
        System.Collections.Generic.IDictionary<string,string>? cold=null;
        bool coldDemo=false;
        if(inputs.Contains("----AppNotificationActivated:",StringComparer.OrdinalIgnoreCase) &&
            inputs.All(arg=>arg.Equals("----AppNotificationActivated:",StringComparison.OrdinalIgnoreCase) ||
                arg.Equals("-Embedding",StringComparison.OrdinalIgnoreCase) || arg.Equals("/Embedding",StringComparison.OrdinalIgnoreCase))){
            try{
                notifications=new WindowsNotices();
                var first=new System.Threading.Tasks.TaskCompletionSource<System.Collections.Generic.IDictionary<string,string>>(
                    System.Threading.Tasks.TaskCreationOptions.RunContinuationsAsynchronously);
                void Invoked(System.Collections.Generic.IDictionary<string,string> route)=>first.TrySetResult(route);
                notifications.Opened+=Invoked;
                try{
                    notifications.Register();
                    var activation=Microsoft.Windows.AppLifecycle.AppInstance.GetCurrent().GetActivatedEventArgs();
                    cold=activation.Data is Microsoft.Windows.AppNotifications.AppNotificationActivatedEventArgs notice && notice.Arguments.ContainsKey("workspace")
                        ?new System.Collections.Generic.Dictionary<string,string>(notice.Arguments)
                        :await first.Task.WaitAsync(TimeSpan.FromSeconds(30));
                }finally{notifications.Opened-=Invoked;}
                if(cold==null || !cold.TryGetValue("qa",out var identity))throw new InvalidOperationException();
                bool deviceNotice=identity!="local" && cold.TryGetValue("scope",out var scope) && scope=="device";
                coldDemo=identity!="local" && !deviceNotice;
                inputs=coldDemo?["--system-flow-demo"]:[];
                if(identity!="local"){
                    if(!Guid.TryParseExact(identity,"N",out _))throw new InvalidOperationException();
                    var root=System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Temp","WSNexusQA-"+identity);
                    if(deviceNotice)inputs=[cold.TryGetValue("deviceMode",out var dm) && dm=="private"?"--ws-private":"--ws-login","--qa-workspace",root,"--qa-id",identity];
                    else CrmQaWorkspace.Bind(["--qa-workspace",root,"--qa-id",identity]);
                }
            }catch(Exception error){
                System.Diagnostics.Trace.TraceError("Notification activation failed: {0}",error.GetType().Name);
                var log=System.IO.Path.Combine(System.IO.Path.GetTempPath(),"WSNexus-notification-startup.log");
                try{System.IO.File.AppendAllText(log,$"{DateTimeOffset.UtcNow:O} {error.GetType().Name} {error.HResult:X8}\n");}catch(System.IO.IOException){}
                Environment.Exit(64);return;
            }
        }
        bool qa=Array.IndexOf(inputs,"--ui-check")>=0;
        try
        {
            if(inputs.Length>0 && inputs[0] is ("--web-group-session" or "--ws-login" or "--ws-private"))
            {
                inputs=CrmQaWorkspace.Bind(inputs);
                if(inputs.Length!=1)throw new System.IO.InvalidDataException();
                CrmQaWorkspace.VerifyPrimary(CrmQaWorkspace.Data,"普通",false);
            }
            else if(qa || CrmQaWorkspace.Required)
            {
                inputs=CrmQaWorkspace.Bind(inputs);
                if(inputs.Length is <1 or >2 || inputs[0]!="--ui-check" ||
                    (inputs.Length==2 && inputs[1] is not ("--monitor-login-check" or "--third-media-check" or "--inbox-isolation-check" or "--workbench-check" or "--group-workbench-check" or "--private-roles-check" or "--group-speech-check" or "--group-deposit-check" or "--private-category-check" or "--chat-notice-check" or "--private-media-ui" or "--private-desk-ui" or "--catalog-dialog-ui" or "--directory-chat-check" or "--list-links-check" or "--task-desk-check" or "--due-visit-check" or "--first-customer-check" or "--local-entry-check" or "--ux-paths" or "--visual-check" or "--sidebar-check" or "--desktop-check" or "--check-centers" or "--check-center-actions" or "--system-flow-check" or "--ai-review-check" or "--overview-check" or "--automation-links-check" or "--chat-live-check" or "--chat-actions-check" or "--bridge-contract-check" or "--waha-check" or "--analysis-links-check" or "--business-flow-check" or "--customer-records-check" or "--customer-operations-check" or "--ledger-check" or "--workspace-actions-check" or "--chat-workbench-check" or "--inbox-flow-check" or "--group-handling-check" or "--reading-links-check" or "--group-links-check" or "--reader-layout-check" or "--table-actions-check" or "--directory-benchmark" or "--native-soak" or "--verify-restored-fixture" or "--verify-ordinary-restore" or "--group-check")))
                    throw new System.IO.InvalidDataException("未知验收模式。");
                bool normal=Array.IndexOf(inputs,"--verify-ordinary-restore")>=0;
                string target=normal?System.IO.Path.Combine(CrmQaWorkspace.Data,"restart-ordinary"):CrmQaWorkspace.Data;
                CrmQaWorkspace.ValidateFolder(target);
                CrmQaWorkspace.VerifyPrimary(target,normal || Array.Exists(inputs,arg=>arg is "--monitor-login-check" or "--third-media-check" or "--inbox-isolation-check" or "--workbench-check" or "--group-workbench-check" or "--private-roles-check" or "--group-speech-check" or "--group-deposit-check" or "--private-category-check" or "--chat-notice-check" or "--local-entry-check" or "--first-customer-check" or "--due-visit-check" or "--task-desk-check" or "--list-links-check" or "--directory-chat-check" or "--catalog-dialog-ui") ? "普通" : "演示",false);
            }
            else if(inputs.Length>1 || !Array.TrueForAll(inputs,arg=>arg is "--icon-demo" or "--demo" or "--module-demo" or "--sidebar-demo" or "--design-preview" or "--design-review" or "--reading-demo" or "--banner-demo" or "--system-flow-demo" or "--ai-review-demo" or "--overview-demo" or "--automation-demo" or "--analysis-demo" or "--distribution-demo" or "--maintenance-demo" or "--business-demo" or "--ledger-demo" or "--inbox-demo" or "--workbench-demo" or "--bridge-demo"))
                throw new System.IO.InvalidDataException("未知启动模式。");
        }
        catch(Exception){Environment.Exit(64);return;}
        bool interactive=inputs.Length==0 || inputs[0] is "--ws-login" or "--ws-private";
        if(interactive){
            workspaceInstance=Microsoft.Windows.AppLifecycle.AppInstance.FindOrRegisterForKey("workspace-"+(CrmQaWorkspace.Identity??"local"));
            if(!workspaceInstance.IsCurrent){
                await workspaceInstance.RedirectActivationToAsync(Microsoft.Windows.AppLifecycle.AppInstance.GetCurrent().GetActivatedEventArgs());
                Exit();return;
            }
            var queue=Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
            workspaceInstance.Activated+=(_,activation)=>{
                var notice=activation.Data as Microsoft.Windows.AppNotifications.AppNotificationActivatedEventArgs;
                var route=notice==null?null:new System.Collections.Generic.Dictionary<string,string>(notice.Arguments);
                queue.TryEnqueue(()=>{
                    if(mainWindow is not {} window)return;
                    if(route!=null && window.Content is AppShell shell)shell.ActivateWindowsNotice(window,route);
                    else WorkspaceTray.Show(window);
                });
            };
        }
        mainWindow = new Window { Title = "WS Nexus · 本地运营工作台" };
        WindowHandle = WinRT.Interop.WindowNative.GetWindowHandle(mainWindow);
        mainWindow.AppWindow.SetIcon(System.IO.Path.Combine(AppContext.BaseDirectory,"Assets","WSNexus.ico"));
        mainWindow.Closed+=(_,_)=>WsDeviceSession.StopAll();
        if(interactive && !CrmQaWorkspace.Required)DesktopUpdateDialog.Watch(mainWindow);
        ConfigureWindowBounds(mainWindow);
        mainWindow.AppWindow.Changed+=(_,change)=>{if(change.DidPositionChange && mainWindow!=null)ConfigureWindowBounds(mainWindow);};
        string mode=inputs.Length==0?"":inputs[0];
        bool uiCheck=mode=="--ui-check";
        bool entryCheck=uiCheck && Array.IndexOf(inputs,"--local-entry-check")>=0;
        bool preview=(uiCheck && !entryCheck) || mode=="--design-preview";
        bool review=mode is "--reading-demo" or "--design-review";
        bool sidebarDemo=mode=="--sidebar-demo",moduleDemo=mode=="--module-demo";
        CrmStore.DemoMode=mode.Length>0 && !entryCheck && !Array.Exists(inputs,arg=>arg is "--monitor-login-check" or "--third-media-check" or "--inbox-isolation-check" or "--workbench-check" or "--group-workbench-check" or "--private-roles-check" or "--group-speech-check" or "--group-deposit-check" or "--private-category-check" or "--chat-notice-check" or "--first-customer-check" or "--due-visit-check" or "--task-desk-check" or "--list-links-check" or "--directory-chat-check" or "--catalog-dialog-ui");
        mainWindow.Title = CrmStore.DemoMode ? "WS Nexus · 合成数据演示" : "WS Nexus · 本地工作区";
        bool restartCheck=uiCheck && Array.Exists(Environment.GetCommandLineArgs(),arg=>arg=="--verify-restored-fixture");
        bool ordinaryCheck=uiCheck && Array.Exists(Environment.GetCommandLineArgs(),arg=>arg=="--verify-ordinary-restore");
        if(mode is "--web-group-session" or "--ws-login" or "--ws-private")
        {
            CrmStore.DemoMode=false;
            CrmStore.PreviewDataFolder=CrmQaWorkspace.Data;
            mainWindow.Title="WS Nexus · 测试群隔离工作区";
        }
        if(ordinaryCheck)CrmStore.DemoMode=false;
        if(uiCheck){
            string target=ordinaryCheck?System.IO.Path.Combine(CrmQaWorkspace.Data,"restart-ordinary"):CrmQaWorkspace.Data;
            CrmQaWorkspace.ValidateFolder(target);
            if((restartCheck || ordinaryCheck) && !System.IO.File.Exists(System.IO.Path.Combine(target,"restart-proof.txt")))
                Environment.Exit(64);
            CrmStore.PreviewDataFolder=target;
            CrmStore.TestReceiptDirectory=System.IO.Path.Combine(target,"trusted-exports");
            CrmQaWorkspace.Evidence(System.IO.Path.Combine(Environment.CurrentDirectory,"docs"));
        }else if(mode is "--ledger-demo" or "--business-demo" or "--analysis-demo" or "--distribution-demo" or "--maintenance-demo" or "--inbox-demo" or "--workbench-demo" or "--bridge-demo"){
            CrmStore.PreviewDataFolder=System.IO.Directory.CreateTempSubdirectory(mode is "--inbox-demo" or "--workbench-demo"?"WSNexus-InboxDemo-":"WSNexus-LedgerDemo-").FullName;
        }else if(review || mode is "--icon-demo" or "--automation-demo" or "--banner-demo" or "--system-flow-demo" or "--ai-review-demo" or "--overview-demo"){
            if(!coldDemo)CrmQaWorkspace.NewInteractiveDemo();
            CrmStore.PreviewDataFolder=CrmQaWorkspace.Data;
            CrmStore.TestReceiptDirectory=System.IO.Path.Combine(CrmQaWorkspace.Data,"trusted-exports");
        }else if(preview){
            CrmStore.PreviewDataFolder=System.IO.Directory.CreateTempSubdirectory("WSNexusPreview-").FullName;
            CrmStore.TestReceiptDirectory=System.IO.Path.Combine(CrmStore.PreviewDataFolder,"trusted-exports");
        }
        else if(moduleDemo || sidebarDemo)
        {
            CrmStore.PreviewDataFolder=System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"WSNexus-V5",sidebarDemo?"SidebarDemo":"ModuleDemo");
            mainWindow.Title=sidebarDemo?"WS Nexus V5 · 侧栏功能演示":"WS Nexus V5 · 模块演示";
        }
        bool openChatNotice=cold?.TryGetValue("kind",out var noticeKind)==true && noticeKind=="chat";
        if ((mode.Length==0 && !openChatNotice) || entryCheck)
        {
            var window=mainWindow;
            var entry = new LocalWorkspaceEntry(async selection =>
            {
                await System.Threading.Tasks.Task.Run(() =>
                {
                    var store=CrmStore.Current;
                    if (selection.HasValue) store.SavePreference("shell.theme",selection.Value.ToString());
                });
                var shell=new AppShell();
                if(interactive)AttachWorkspace(window);
                shell.BindWindowTitle(window);
                if (!entryCheck)
                {
                    notifications??=new WindowsNotices();
                    shell.ConnectWindowsNotices(notifications,window,cold==null);
                    window.Closed+=(_,_)=>notifications.Dispose();
                    if (cold!=null) shell.OpenWindowsNotice(cold);
                }
                window.Content=shell;
            });
            if(maintenance)entry.Loaded+=async (_,_)=>await entry.ConfirmWorkspaceReset();
            window.Content=entry;window.Activate();
            return;
        }
        try
        {
            var shell=new AppShell();
            if(interactive)AttachWorkspace(mainWindow);
            shell.BindWindowTitle(mainWindow);
            if(mode=="--web-group-session")
            {
                var session=WebGroupSession.Start();
                mainWindow.Closed+=(_,_)=>session.Stop();
                shell.OpenWebGroup();
            }
            else if(mode=="--ws-private"){
                shell.OpenPrivateInbox();
            }
            else if(mode=="--ws-login"){
                shell.OpenWebGroup();
                shell.Loaded+=(_,_)=>shell.DispatcherQueue.TryEnqueue(async ()=>{
                    await shell.ShowDeviceLogin();
                });
            }
            if(mode!="--web-group-session" && (!preview || inputs.Contains("--group-speech-check") || inputs.Contains("--chat-notice-check") || Array.IndexOf(inputs,"--system-flow-check")>=0)){
                notifications??=new WindowsNotices();
                shell.ConnectWindowsNotices(notifications,mainWindow,cold==null);
                mainWindow.Closed+=(_,_)=>notifications.Dispose();
            }
            if(cold!=null){
                var route=new System.Collections.Generic.Dictionary<string,string>(cold);
                RoutingChatNotice=openChatNotice;
                void OnReady(object sender,RoutedEventArgs e){
                    shell.Loaded-=OnReady;
                    shell.DispatcherQueue.TryEnqueue(()=>{
                        try{shell.ActivateWindowsNotice(mainWindow,route,false);}
                        finally{RoutingChatNotice=false;}
                    });
                }
                shell.Loaded+=OnReady;
            }
            else if(mode=="--banner-demo")shell.OpenBannerDemo();
            else if(mode=="--system-flow-demo")shell.OpenSystemFlowDemo();
            else if(mode=="--inbox-demo")shell.OpenInboxDemo();
            else if(mode=="--workbench-demo")shell.OpenWorkbenchDemo();
            else if(mode=="--ai-review-demo")shell.OpenAiReviewDemo();
            else if(mode=="--overview-demo")shell.OpenOverviewDemo();
            else if(mode=="--automation-demo")shell.OpenAutomationDemo();
            else if(mode=="--distribution-demo")shell.OpenDistributionDemo();
            else if(mode=="--maintenance-demo")shell.OpenMaintenanceDemo();
            else if(mode=="--bridge-demo")shell.OpenBridgeDemo();
            else if(mode is "--ledger-demo" or "--business-demo" or "--analysis-demo")shell.OpenLedgerDemo(mode=="--business-demo",mode=="--analysis-demo");
            else if(mode=="--reading-demo")shell.OpenReadingDemo();
            else if(review)shell.OpenGroupReview();
            else if(sidebarDemo && !preview)shell.OpenSidebarDemo();
            else if(moduleDemo && !preview)shell.OpenWorkboard();
            if(preview)
            {
                double scale=GetDpiForWindow(WindowHandle)/96d;
                mainWindow.AppWindow.Resize(new Windows.Graphics.SizeInt32((int)Math.Round(1360*scale),(int)Math.Round(900*scale)));
                shell.Loaded+=async (_,_)=>{
                    var folder=System.IO.Directory.CreateDirectory(System.IO.Path.Combine(Environment.CurrentDirectory,"docs","design")).FullName;
                    try {if(ordinaryCheck)await shell.CheckOrdinaryRestore(CrmStore.PreviewDataFolder!);
                        else if(restartCheck){
                            var proof=System.IO.File.ReadAllText(System.IO.Path.Combine(CrmStore.PreviewDataFolder!,"restart-proof.txt"));
                            if(AppShell.RestoreProof(CrmStore.Current)!=proof)throw new InvalidOperationException("重启后资料与确认还原的快照不同。");
                        }else if(uiCheck)await shell.CheckWorkflows(System.IO.Path.GetDirectoryName(folder)!);else await shell.ExportDesign(folder);}
                    catch(Exception ex){
                        System.IO.File.WriteAllText(System.IO.Path.Combine(folder,"preview-error.txt"),ex.ToString());
                        if(uiCheck)Environment.Exit(1);
                    }
                    finally {mainWindow.Close();}
                };
            }
            mainWindow.Content = shell;
        }
        catch(Exception error)
        {
            if(preview){
                var directory=System.IO.Directory.CreateDirectory(System.IO.Path.Combine(Environment.CurrentDirectory,"docs","design"));
                System.IO.File.WriteAllText(System.IO.Path.Combine(directory.FullName,"preview-error.txt"),error.ToString());
                if(uiCheck)Environment.Exit(1);
            }
            mainWindow.Content = new Microsoft.UI.Xaml.Controls.TextBlock { Margin = new Thickness(32),
                TextWrapping = TextWrapping.Wrap, Text = "工作区打开失败，请保留现有资料库。\n" + error.GetBaseException().Message };
        }
        mainWindow.Activate();
    }
}
