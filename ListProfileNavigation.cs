using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace WSNexus;

public sealed partial class AppShell
{
    private bool profileOverList;

    private void OpenListProfile(int customer,string returnLabel)
    {
        if(Operations.Visibility!=Visibility.Visible)return;
        if(CrmStore.Current.FindCustomer(customer)==null)throw new InvalidOperationException("此客户档案已不可用，请刷新名单。");
        string location=LocationText.Text;
        bool drilled=pageDrilled;
        var overview=ReturnOverview.Visibility;
        var restore=Operations.ResumeListAfterProfile(customer);
        ClearProfileOrigin();
        profileOverList=true;
        Operations.SuspendWorkspace();
        Operations.Visibility=Visibility.Collapsed;
        Customers.Visibility=Visibility.Visible;
        Customers.OpenMaster(customer);
        pageDrilled=true;
        LocationText.Text=location+"  /  客户档案";
        ReturnOverview.Visibility=Visibility.Collapsed;
        ReturnToGroup.Content=returnLabel;
        ToolTipService.SetToolTip(ReturnToGroup,location);
        ReturnToGroup.Visibility=Visibility.Visible;
        returnFromProfile=async ()=>{
            profileOverList=false;
            ClearProfileOrigin();
            Customers.LeaveDirectory();Customers.CloseAvatarViewer();Customers.Visibility=Visibility.Collapsed;
            Operations.Visibility=Visibility.Visible;
            pageDrilled=drilled;LocationText.Text=location;ReturnOverview.Visibility=overview;
            await restore();
        };
    }
}

public sealed partial class OperationsPage
{
    internal Func<Task> ResumeListAfterProfile(int customerId)
    {
        if(LiveChats.Visibility==Visibility.Visible)return LiveChats.PauseForProfile();
        var directory=ReportDirectory;
        var source=(module,tab);
        string? key=(Items.SelectedItem as ActivityItem)?.Key;
        return async ()=>{
            if(directory!=null)
            {
                directory.RefreshDirectory();
                await directory.DirectoryReady;
                if(ReferenceEquals(directory,ReportDirectory) && directory.DetailCustomerId!=customerId)
                {
                    directory.ClearReportSelection();
                    Notify("原客户已不在当前名单页。");
                }
                return;
            }
            if(source==("数据中心","业务流水"))journalReturn=key;
            try{Render(false);}
            finally{journalReturn=null;}
            if(module=="跟进任务")await TaskListReady;
            if(source==(module,tab) && Visibility==Visibility.Visible)SelectSourceRow(key);
        };
    }
    private void SelectSourceRow(string? key)
    {
        if(key==null)return;
        var record=Items.Items.OfType<ActivityItem>().FirstOrDefault(r=>r.Key==key);
        Items.SelectedItem=record;
        if(record==null){Notify("原记录已不在当前名单页。");return;}
        Items.ScrollIntoView(record);
        Items.Focus(FocusState.Programmatic);
    }

}
