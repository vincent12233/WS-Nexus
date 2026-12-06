using System;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace WSNexus;

public sealed partial class LocalWorkspaceEntry : UserControl
{
    private readonly Func<ThemeId?, Task> open;
    private ThemeId theme;
    private bool selectedByUser;
    private bool opening;

    internal LocalWorkspaceEntry(Func<ThemeId?, Task> open)
    {
        this.open = open;
        InitializeComponent();
        var initial = WorkspaceAppearance.Read();
        foreach (RadioButton option in Appearance.Children)
            if (Equals(option.Tag, initial.ToString())) option.IsChecked = true;
        selectedByUser = false;
    }

    private async void CheckDesktopUpdate(object sender,RoutedEventArgs args)=>await DesktopUpdateDialog.Show(XamlRoot);
    private void PickTheme(object sender, RoutedEventArgs args)
    {
        selectedByUser = true;
        theme = Enum.Parse<ThemeId>((string)((RadioButton)sender).Tag);
        WorkspaceAppearance.Apply(this, theme);
    }

    private async void ResetClicked(object sender,RoutedEventArgs args)=>await ConfirmWorkspaceReset();

    internal async Task ConfirmWorkspaceReset(){
        if(opening || !IsLoaded)return;
        opening=true;OpenWorkspace.IsEnabled=ResetData.IsEnabled=false;
        ResetStatus.Visibility=Visibility.Collapsed;
        try{
            var database=System.IO.Path.Combine(CrmStore.PreviewDataFolder??CrmStore.LocalFolder,"workspace.db");
            if(!System.IO.File.Exists(database)){
                ResetStatus.Text="当前工作区还没有资料库。";ResetStatus.Visibility=Visibility.Visible;return;
            }
            var store=await Task.Run(()=>CrmStore.Current);
            string identity=store.RuntimeIdentity;
            var field=new TextBox{Header="请输入「"+CrmStore.ResetPhrase+"」",MaxLength=40};
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetAutomationId(field,"ResetConfirmation");
            var body=new StackPanel{Spacing=12};
            body.Children.Add(new TextBlock{Text="目标 · "+store.DatabasePath,TextWrapping=TextWrapping.Wrap,IsTextSelectionEnabled=true});
            body.Children.Add(new TextBlock{Text="将清空所有账号的客户档案、业务台账、聊天与附件、群记录、跟进、规则、设置和日志。已有备份及导出文件保留。清空后需要重新关联 WhatsApp。",TextWrapping=TextWrapping.Wrap});
            var backup=new CheckBox{Content="清空前创建一份本机加密备份",IsChecked=false};
            body.Children.Add(backup);body.Children.Add(field);
            var dialog=new ContentDialog{XamlRoot=XamlRoot,Title="清空当前工作区的全库数据？",Content=body,
                PrimaryButtonText="确认清空",CloseButtonText="取消",IsPrimaryButtonEnabled=false,DefaultButton=ContentDialogButton.Close};
            field.TextChanged+=(_,_)=>dialog.IsPrimaryButtonEnabled=field.Text==CrmStore.ResetPhrase;
            if(await dialog.ShowAsync()!=ContentDialogResult.Primary)return;
            string confirmation=field.Text;bool backupFirst=backup.IsChecked==true;
            ResetStatus.Text="正在清空资料库…";ResetStatus.Visibility=Visibility.Visible;
            await Task.Run(()=>store.ResetWorkspace(identity,confirmation,backupFirst));
            ResetStatus.Text="资料库已清空，可以打开工作区。";
        }catch(Exception ex){
            ResetStatus.Text="清空未完成 · "+ex.GetBaseException().Message;ResetStatus.Visibility=Visibility.Visible;
        }finally{
            opening=false;OpenWorkspace.IsEnabled=ResetData.IsEnabled=true;
        }
    }

    private async void OpenClicked(object sender, RoutedEventArgs args)
    {
        if (opening) return;
        opening = true;
        Problem.IsOpen = false;
        OpenWorkspace.IsEnabled = false;
        foreach (RadioButton option in Appearance.Children) option.IsEnabled = false;
        Opening.Visibility = Visibility.Visible;
        Progress.IsActive = true;
        try
        {
            await open(selectedByUser ? theme : null);
        }
        catch (Exception ex)
        {
            Problem.Message = ex.GetBaseException().Message;
            Problem.IsOpen = true;
        }
        finally
        {
            Progress.IsActive = false;
            Opening.Visibility = Visibility.Collapsed;
            OpenWorkspace.IsEnabled = true;
            foreach (RadioButton option in Appearance.Children) option.IsEnabled = true;
            opening = false;
        }
    }
}
