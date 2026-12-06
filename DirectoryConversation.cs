using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace WSNexus;

public sealed partial class CustomerCenter
{
    internal string? CurrentEntryReference=>selectedEntry?.Reference;

    internal Func<Task> ResumeAfterChat()
    {
        var owner=editing;
        var reference=CurrentEntryReference;
        bool listed=currentPage?.Rows.Any(r=>r.Customer.Id==owner)==true;
        var left=HorizontalTable.HorizontalOffset;
        var top=rowScroller?.VerticalOffset??0;
        return async ()=>{
            RefreshDirectory();
            var read=DirectoryReady;
            await read;
            if(read!=DirectoryReady || !IsLoaded || Visibility!=Visibility.Visible)return;
            if(currentPage!=null && owner is int id)
            {
                var row=currentPage.Rows.FirstOrDefault(r=>r.Customer.Id==id && (reference==null || r.Entry?.Reference==reference));
                if(row!=null)OpenCustomer(row.Customer,row.Entry);
                else if(!listed && reference==null && CrmStore.Current.FindCustomer(id) is {} customer)OpenCustomer(customer);
                else {
                    editing=null;original=null;selectedEntry=null;SetDetailsOpen(false);
                    foreach(var item in RowList.Items.OfType<Grid>())PaintActiveRow(item);
                }
            }
            UpdateLayout();
            rowScroller?.ChangeView(null,top,null,true);
            HorizontalTable.ChangeView(left,null,null,true);
        };
    }
}

public sealed partial class OperationsPage
{
    internal (ChatVisitSource Source,string? Entry)? DirectoryOrigin { get;set; }

    private async void RecordChatVisit(object sender,RoutedEventArgs e)
    {
        if(CurrentChat() is not {} chat || chatCustomer is not int owner)return;
        var source=new ChatVisitSource(chat.Account,chat.Phone);
        var reference=DirectoryOrigin is {} origin && origin.Source==source ? origin.Entry:null;
        try{
            if(!Store.CanOpenChat(source.Account,source.Phone) || CustomerFor(chat)!=owner)
                throw new InvalidOperationException("会话或关联客户已变化，请重新选择。");
            if(await WorkspaceForms.FollowUp(this,owner,reference:reference,conversation:source) && CurrentChat()==chat){
                ShowContact(chat.Phone);Notify("回访已保存到客户档案。");
            }
        }catch(Exception error){Notify(error.GetBaseException().Message,true);}
    }
}

public sealed partial class AppShell
{
    // Retain the originating native controls, including their checked rows, draft and parent return path.
    private sealed record ChatExcursion(CustomerCenter Customers, OperationsPage Operations, Action RestoreShell, Func<Task> RestoreDirectory);
    private ChatExcursion? chatExcursion;
    private bool restoringDirectory;
    internal Task DirectoryResumeReady {get;private set;}=Task.CompletedTask;
    private CustomerCenter Customers=>chatExcursion?.Customers??MainCustomers;
    private OperationsPage Operations=>chatExcursion?.Operations??MainOperations;

    private void OpenDirectoryConversation(CustomerCenter source,string account,string phone)
    {
        if(!CrmStore.Current.CanOpenChat(account,phone))return;
        if(chatExcursion==null)
        {
            var nav=PrimaryNav.SelectedItem;
            var location=LocationText.Text;
            var drilled=pageDrilled;
            var profileReturn=returnFromProfile;
            var hasList=profileOverList;
            var back=ReturnToGroup.Visibility;
            var label=ReturnToGroup.Content;
            var hint=ToolTipService.GetToolTip(ReturnToGroup);
            var overview=ReturnOverview.Visibility;
            var slot=AccountB.IsChecked==true?"B":"A";
            var resume=source.ResumeAfterChat();
            var sourceTheme=theme;
            void RestoreShell(){
                restoringDirectory=true;
                try{PrimaryNav.SelectedItem=nav;}
                finally{restoringDirectory=false;}
                if(nav is NavigationViewItem item)UpdateLinks(item.Tag.ToString()!);
                if(theme!=sourceTheme){MainCustomers.ApplyStyle(theme);MainOperations.ApplyStyle(theme);}
                LocationText.Text=location;pageDrilled=drilled;
                returnFromProfile=profileReturn;profileOverList=hasList;
                ReturnToGroup.Content=label;ToolTipService.SetToolTip(ReturnToGroup,hint);ReturnToGroup.Visibility=back;
                ReturnOverview.Visibility=overview;ShowAccount("普通 "+slot);
            }
            var customer=new CustomerCenter{Visibility=Visibility.Collapsed};
            var operations=new OperationsPage();
            chatExcursion=new(customer,operations,RestoreShell,resume);
            ConnectWorkspaces(customer,operations);
            operations.ApplyStyle(theme);customer.ApplyStyle(theme);
            ChatLayer.Children.Add(customer);ChatLayer.Children.Add(operations);
            MainOperations.SuspendWorkspace();MainCustomers.LeaveDirectory();
            returnFromProfile=null;profileOverList=false;
            ReturnToGroup.Visibility=ReturnOverview.Visibility=Visibility.Collapsed;
            DirectoryLayer.Visibility=Visibility.Collapsed;
            ChatLayer.Visibility=BackToDirectory.Visibility=Visibility.Visible;
            ToolTipService.SetToolTip(BackToDirectory,location);
        }
        Operations.DirectoryOrigin=(new(account,phone),source.CurrentEntryReference);
        Operations.SelectConversationOnOpen(account,phone);
        OpenCenterPage(CenterPage.Find("普通 WS","私聊记录"));
    }

    private void EndDirectoryChat()
    {
        if(chatExcursion is not {} trip)return;
        Operations.LeaveWorkspace();Customers.LeaveDirectory();Customers.CloseAvatarViewer();
        GroupDesk.Leave();GroupDesk.Visibility=Visibility.Collapsed;
        chatExcursion=null;
        ChatLayer.Children.Clear();ChatLayer.Visibility=BackToDirectory.Visibility=Visibility.Collapsed;
        DirectoryLayer.Visibility=Visibility.Visible;
        trip.RestoreShell();
        DirectoryLayer.UpdateLayout();
    }

    private async void BackToDirectoryClick(object sender,RoutedEventArgs e)
    {
        if(chatExcursion is not {} trip)return;
        EndDirectoryChat();
        try{DirectoryResumeReady=trip.RestoreDirectory();await DirectoryResumeReady;}
        catch(Exception error){await WorkspaceForms.Notice(this,error.GetBaseException().Message);}
    }
}
