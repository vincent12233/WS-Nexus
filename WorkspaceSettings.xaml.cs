using System;
using System.Linq;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System.Threading.Tasks;

namespace WSNexus;

public sealed partial class WorkspaceSettings : UserControl
{
    private sealed record Group(string Name, string Keywords, string Module="", string Tab="")
    {
        public override string ToString()=>Name;
    }
    private static readonly Group[] Catalog = [
        new("启动与自动化","启动页面 后台执行 运行规则"), new("外观与导航","外观与主题 导航布局 颜色 明暗 横向 顶部 纵向 左侧 紧凑 图标"),
        new("翻译引擎","翻译 目标语言 模型"), new("AI 模型","助手 Ollama 模型"),
        new("接入方式","接入 桥接 WAHA WhatsApp HTTP API 设备登录 扫码"),
        new("账号管理","普通 专用 账号","账号管理","账号管理"),
        new("来源管理","渠道 首次来源","来源管理","首次来源"),
        new("本地数据与备份","本地存储 数据备份 SQLCipher 数据目录 恢复 校验 加密","数据中心","加密备份"),
        new("隐私与安全","排除号码 授权","系统管理","排除号码"),
        new("操作记录","审计 历史","系统管理","操作记录"),
        new("关于软件","版本 平台 软件更新 检查更新") ];
    private bool synchronizing, initialized, bridgeLoading;
    private string modelPurpose="assistant";
    internal event Action<int?,int?>? AppearanceRequested;
    internal event Action<string,string>? NavigateRequested;

    public WorkspaceSettings()
    {
        InitializeComponent();
        foreach(var page in new[]{"客户运营中心","今日工作台","分类视图","GPT 助手","本地自动化","系统设置"})StartupPage.Items.Add(page);
        Search(null!,null!);
        Loaded += (_,_) => {
            if(initialized)return;
            initialized=true;
            var store=CrmStore.Current;
            Target.Text=store.Preference("language","简体中文");
            Assistant.Text=store.Preference("model","");
            Translate.Text=store.Preference("translator",Assistant.Text);
        };
    }
    internal void SelectSettings(string name)
    {
        Filter.Text="";
        var target=Catalog.Single(g=>g.Name==name || g.Keywords.Split(' ').Contains(name));
        if(Groups.ItemsSource is not Group[] source || !source.Contains(target))Groups.ItemsSource=Catalog;
        Groups.SelectedItem=target;
        // Replacing the item source restores the previous selection after the change lands, which would
        // override the requested group. Re-apply once the list has settled.
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low,()=>{
            if(!ReferenceEquals(Groups.SelectedItem,target))Groups.SelectedItem=target;
        });
    }
    internal void ReflectAppearance(int theme,int layout)
    {
        synchronizing=true;
        try { Themes.SelectedIndex=theme; Modes.SelectedIndex=layout; }
        finally { synchronizing=false; }
        var palette=CustomerCenter.Palettes[theme];
        SampleBar.Background=CustomerCenter.Brush(palette.Strong);
        SampleBrand.Foreground=CustomerCenter.Brush(0xFFFFFF);
        SampleNav.Background=CustomerCenter.Brush(palette.Band);
        SampleSurface.Background=CustomerCenter.Brush(palette.Canvas);
        bool top=layout==(int)NavigationLayout.Top;
        SampleNav.Orientation=top?Orientation.Horizontal:Orientation.Vertical;
        Grid.SetColumnSpan(SampleNav,top?2:1);
        Grid.SetRowSpan(SampleNav,top?1:2);
        SampleNav.Width=top?double.NaN:layout==(int)NavigationLayout.Compact?40:74;
        Grid.SetRow(SampleList,top?1:0);
        Grid.SetColumn(SampleList,top?0:1);
        Grid.SetColumnSpan(SampleList,top?2:1);
    }
    private void SetAppearance(object sender,SelectionChangedEventArgs e)
    {
        if(synchronizing || Themes.SelectedIndex<0 || Modes.SelectedIndex<0)return;
        if (ReferenceEquals(sender,Themes)) AppearanceRequested?.Invoke(Themes.SelectedIndex,null);
        else AppearanceRequested?.Invoke(null,Modes.SelectedIndex);
    }
    private void ResetAppearance(object sender,RoutedEventArgs e)
    {
        AppearanceRequested?.Invoke((int)ThemeId.ChromaticPro,(int)NavigationLayout.Top);
        Feedback.Text="已恢复默认外观和顶部导航。";
    }
    private void Search(object sender,TextChangedEventArgs e)
    {
        if(Groups==null)return;
        var query=Filter.Text.Trim();
        var previous=Groups.SelectedItem as Group;
        var list=Catalog.Where(g=>(g.Name+" "+g.Keywords).Contains(query,StringComparison.OrdinalIgnoreCase)).ToArray();
        Groups.ItemsSource=list;
        Groups.SelectedItem=list.FirstOrDefault(g=>g==previous)??list.FirstOrDefault();
        ShowGroup();
    }
    private void SelectGroup(object sender,SelectionChangedEventArgs e)=>ShowGroup();
    private void ShowGroup()
    {
        if(Title==null)return;
        var group=Groups.SelectedItem as Group;
        var name=group?.Name;
        CheckUpdateButton.Visibility=name=="关于软件"?Visibility.Visible:Visibility.Collapsed;
        Title.Text=name??"未找到匹配的设置";
        Feedback.Text="";
        Appearance.Visibility=name=="外观与导航" ? Visibility.Visible:Visibility.Collapsed;
        Providers.Visibility=name is "翻译引擎" or "AI 模型" ? Visibility.Visible:Visibility.Collapsed;
        Bridges.Visibility=name=="接入方式"?Visibility.Visible:Visibility.Collapsed;
        if(name=="接入方式")LoadBridge();
        StartupOptions.Visibility=name=="启动与自动化"?Visibility.Visible:Visibility.Collapsed;
        if(name=="启动与自动化")
        {
            StartupPage.SelectedItem=CrmStore.Current.Preference("shell.start",CrmStore.DemoMode?"今日工作台":"客户运营中心");
            BackgroundRules.IsOn=CrmStore.Current.Preference("automation.background","on")=="on";
        }
        if(name is "AI 模型" or "翻译引擎"){modelPurpose=name=="AI 模型"?"assistant":"translation";RefreshProviderCaption();}
        ActionGroup.Visibility=StartupOptions.Visibility==Visibility.Collapsed && Bridges.Visibility!=Visibility.Visible && group!=null && Appearance.Visibility!=Visibility.Visible && Providers.Visibility!=Visibility.Visible?Visibility.Visible:Visibility.Collapsed;
        Description.Text=name switch {
            "本地数据与备份"=>(CrmStore.DemoMode?"演示工作区":"本地工作区")+Environment.NewLine+CrmStore.Current.DatabasePath,
            "账号管理"=>"维护普通与专用账号及各自的数据来源。",
            "来源管理"=>"查看客户首次建档的来源记录。","隐私与安全"=>"维护排除号码，限制后续成员与私聊处理。",
            "操作记录"=>"按时间查看本地资料变更与业务操作。","关于软件"=>"WS Nexus "+DesktopReleaseFeed.Current+"\nWinUI 3 / .NET 10 · Windows x64",_=>""};
        OpenAction.Visibility=group?.Module.Length>0?Visibility.Visible:Visibility.Collapsed;
        OpenAction.Content=name=="本地数据与备份"?"管理加密备份":"打开"+group?.Name;
    }
    private void Visit(object sender,RoutedEventArgs e)
    {
        if(Groups.SelectedItem is Group g && g.Module.Length>0)NavigateRequested?.Invoke(g.Module,g.Tab);
    }
    private async void CheckDesktopUpdate(object sender,RoutedEventArgs args)=>await DesktopUpdateDialog.Show(XamlRoot);
    private void SaveStartup(object sender,RoutedEventArgs e)
    {
        if(StartupPage.SelectedItem is not string page)return;
        CrmStore.Current.SaveStartupSettings(page,BackgroundRules.IsOn);
        Feedback.Text="已保存启动页面和后台规则设置。";
    }
    private void RefreshProviderCaption()=>ProviderSetup.Content="模型服务 · "+(CloudModel.Configured(CrmStore.Current,modelPurpose)?.Caption??"本机");
    private async void ConfigureProvider(object sender,RoutedEventArgs e){
        if(await ModelProviderDialog.Show(this,CrmStore.Current,modelPurpose))RefreshProviderCaption();
    }
    private void SaveModels(object sender,RoutedEventArgs e)
    {
        if(string.IsNullOrWhiteSpace(Target.Text)){Feedback.Text="请填写翻译目标语言。";Target.Focus(FocusState.Programmatic);return;}
        try
        {
            CrmStore.Current.SetModel(Assistant.Text.Trim(),Target.Text.Trim(),Translate.Text.Trim());Feedback.Text="模型配置已保存。";
        }
        catch(Exception ex){Feedback.Text=ex.GetBaseException().Message;}
    }
    // 接入方式：每个账号选择设备登录桥或自建的 WAHA 服务。密钥只写入加密工作区，重新打开时留空即可保留。
    private void LoadBridge()
    {
        bridgeLoading=true;
        try
        {
            var store=CrmStore.Current;
            var accounts=store.PrivateAccounts();
            string keep=BridgeAccount.SelectedItem as string??store.Preference("bridge.settings.account",accounts.FirstOrDefault()??"");
            BridgeAccount.ItemsSource=accounts;
            BridgeAccount.SelectedItem=accounts.FirstOrDefault(a=>a==keep)??accounts.FirstOrDefault();
            LoadBridgeAccount();
        }
        finally{bridgeLoading=false;}
    }
    private void BridgeAccountChanged(object sender,SelectionChangedEventArgs e)
    {
        if(bridgeLoading)return;
        if(BridgeAccount.SelectedItem is string account)CrmStore.Current.SavePreference("bridge.settings.account",account);
        LoadBridgeAccount();
    }
    private void LoadBridgeAccount()
    {
        if(BridgeAccount.SelectedItem is not string account)
        {
            BridgeChoice.SelectedIndex=-1;WahaFields.Visibility=Visibility.Collapsed;
            BridgeState.Text="先添加普通 WS 账号，再选择接入方式。";
            return;
        }
        var kind=BridgeGateway.KindFor(account);
        bool waha=kind==BridgeKind.Waha;
        BridgeChoice.SelectedIndex=waha?1:kind==BridgeKind.Device?0:-1;
        var settings=WahaSettings.Read(account);
        WahaUrl.Text=settings?.Url??"";
        WahaSession.Text=settings?.Session??"wsnexus";
        WahaKey.Password="";
        WahaFields.Visibility=waha?Visibility.Visible:Visibility.Collapsed;
        BridgeState.Text=kind switch
        {
            BridgeKind.Device=>"当前使用设备登录桥；在私聊页扫码后开始收发。",
            BridgeKind.Waha=>settings==null?"WAHA 已选择，但还没有可用的地址。":"WAHA 已配置 · "+settings.Url,
            _=>"已保存的接入方式 "+BridgeGateway.KindKey(kind)+" 暂未提供设置界面。"
        };
    }
    private void BridgeChoiceChanged(object sender,SelectionChangedEventArgs e)
    {
        if(bridgeLoading)return;
        bool waha=(BridgeChoice.SelectedItem as ComboBoxItem)?.Tag as string=="waha";
        WahaFields.Visibility=waha?Visibility.Visible:Visibility.Collapsed;
    }
    private void SaveBridgeClick(object sender,RoutedEventArgs e)
    {
        if(BridgeAccount.SelectedItem is not string account){BridgeState.Text="先添加普通 WS 账号，再选择接入方式。";return;}
        string kind=(BridgeChoice.SelectedItem as ComboBoxItem)?.Tag as string??"";
        if(kind is not ("device" or "waha")){BridgeState.Text="请选择接入方式。";return;}
        try
        {
            if(kind=="waha")
            {
                string keep=WahaSettings.Read(account)?.Key??"";
                string key=WahaKey.Password.Length>0?WahaKey.Password:keep;
                if(!WahaSettings.TryCreate(WahaUrl.Text,key,WahaSession.Text.Trim(),out var settings))
                {
                    BridgeState.Text="请填写不带账号口令与查询参数的 http/https 地址，并使用 1 至 64 位的会话名称。";
                    WahaUrl.Focus(FocusState.Programmatic);
                    return;
                }
                settings.Save(account);
            }
            CrmStore.Current.SavePreference("bridge.kind/"+account,kind);
            // The gateway caches one transport per account; rebuild it so the new choice takes effect now.
            BridgeGateway.Forget(account);
            LoadBridgeAccount();
            Feedback.Text=kind=="waha"?"WAHA 接入已保存，打开私聊页会自动连接此账号。":"已改为设备登录，私聊页可扫码登录。";
        }
        catch(Exception ex){BridgeState.Text=ex.GetBaseException().Message;}
    }
    private async void CheckBridgeState(object sender,RoutedEventArgs e)
    {
        if(BridgeAccount.SelectedItem is not string account){BridgeState.Text="先选择账号。";return;}
        var settings=WahaSettings.Read(account);
        if(settings==null){BridgeState.Text="先保存 WAHA 地址，再读取会话状态。";return;}
        CheckBridge.IsEnabled=false;
        BridgeState.Text="正在读取 WAHA 会话状态…";
        try
        {
            using var client=new WahaClient(settings);
            var (state,me)=await client.Session(System.Threading.CancellationToken.None);
            BridgeState.Text=state switch
            {
                "WORKING"=>"WAHA 已登录"+(me.Length>0?" · "+me:""),
                "SCAN_QR_CODE"=>"WAHA 等待扫码：在私聊页登录此账号即可。",
                "STARTING"=>"WAHA 正在启动。",
                "STOPPED"=>"WAHA 会话未启动，打开私聊页会启动它。",
                "FAILED"=>"WAHA 会话失败，请检查服务日志。",
                _=>"WAHA 状态："+state
            };
        }
        catch(WahaRefusedException ex){BridgeState.Text=ex.Message;}
        catch(Exception ex) when(ex is WahaHttpException or System.Net.Http.HttpRequestException or TaskCanceledException)
        {
            BridgeState.Text="无法连接此地址，请确认 WAHA 正在运行且地址正确。";
        }
        catch(Exception ex){BridgeState.Text=ex.GetBaseException().Message;}
        finally{CheckBridge.IsEnabled=true;}
    }
    private void Resize(object sender,SizeChangedEventArgs e)
    {
        if(Sidebar==null)return;
        Sidebar.Width=new GridLength(e.NewSize.Width<650?135:216);
        Panel.Padding=new Thickness(e.NewSize.Width<650?10:20);
    }
}
