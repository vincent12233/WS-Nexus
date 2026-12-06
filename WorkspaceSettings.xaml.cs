using System;
using System.Linq;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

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
        new("账号管理","普通 专用 账号","账号管理","账号管理"),
        new("来源管理","渠道 首次来源","来源管理","首次来源"),
        new("本地数据与备份","本地存储 数据备份 SQLCipher 数据目录 恢复 校验 加密","数据中心","加密备份"),
        new("隐私与安全","排除号码 授权","系统管理","排除号码"),
        new("操作记录","审计 历史","系统管理","操作记录"),
        new("关于软件","版本 平台 软件更新 检查更新") ];
    private bool synchronizing, initialized;
    internal string SessionApiKey {get;private set;}="";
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
            CloudModel.Text=store.Preference("assistant.openai.model","");
            AssistantProvider.SelectedIndex=store.Preference("assistant.provider","local")=="openai"?1:0;
            Target.Text=store.Preference("language","简体中文");
            Assistant.Text=store.Preference("model","");
            Translate.Text=store.Preference("translator",Assistant.Text);
        };
    }
    internal void SelectSettings(string name)
    {
        Filter.Text="";
        Groups.SelectedItem=Catalog.Single(g=>g.Name==name || g.Keywords.Split(' ').Contains(name));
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
        StartupOptions.Visibility=name=="启动与自动化"?Visibility.Visible:Visibility.Collapsed;
        if(name=="启动与自动化")
        {
            StartupPage.SelectedItem=CrmStore.Current.Preference("shell.start",CrmStore.DemoMode?"今日工作台":"客户运营中心");
            BackgroundRules.IsOn=CrmStore.Current.Preference("automation.background","on")=="on";
        }
        CloudProviderOptions.Visibility=name=="AI 模型"?Visibility.Visible:Visibility.Collapsed;
        ActionGroup.Visibility=StartupOptions.Visibility==Visibility.Collapsed && group!=null && Appearance.Visibility!=Visibility.Visible && Providers.Visibility!=Visibility.Visible?Visibility.Visible:Visibility.Collapsed;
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
    private void CloudChoiceChanged(object sender,SelectionChangedEventArgs e)
    {
        if(CloudFields!=null)CloudFields.Visibility=AssistantProvider.SelectedIndex==1?Visibility.Visible:Visibility.Collapsed;
    }
    private void SaveModels(object sender,RoutedEventArgs e)
    {
        if(string.IsNullOrWhiteSpace(Target.Text)){Feedback.Text="请填写翻译目标语言。";Target.Focus(FocusState.Programmatic);return;}
        try
        {
            if(CloudProviderOptions.Visibility==Visibility.Visible)
            {
                bool cloud=AssistantProvider.SelectedIndex==1;
                if(cloud && (CloudModel.Text.Trim().Length==0 || CloudKey.Password.Trim().Length==0))
                    throw new ArgumentException("请填写模型 ID 和本次会话的 API 密钥。");
                CrmStore.Current.SaveAssistantProvider(cloud,CloudModel.Text.Trim());
                SessionApiKey=cloud?CloudKey.Password.Trim():"";
                if(!cloud)CloudKey.Password="";
            }
            CrmStore.Current.SetModel(Assistant.Text.Trim(),Target.Text.Trim(),Translate.Text.Trim());Feedback.Text="模型配置已保存。";
        }
        catch(Exception ex){Feedback.Text=ex.GetBaseException().Message;}
    }
    private void Resize(object sender,SizeChangedEventArgs e)
    {
        if(Sidebar==null)return;
        Sidebar.Width=new GridLength(e.NewSize.Width<650?135:216);
        Panel.Padding=new Thickness(e.NewSize.Width<650?10:20);
    }
}
