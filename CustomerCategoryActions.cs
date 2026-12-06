using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace WSNexus;

public sealed partial class CustomerCenter
{
    private string? customList;
    private string? paintedList;
    private CrmStore.UserList[] lists=[];
    private readonly Dictionary<string,FilterState> listStates=new();
    private DirectoryScope? ListScope=>customList==null?ReportScope:new("自定义分类",customList);

    private void RefreshListTabs()
    {
        if(ReportScope!=null)return;
        var fresh=CrmStore.Current.CustomerLists();
        var unchanged=fresh.SequenceEqual(lists) && paintedList==customList && ListTabs.Children.Count==fresh.Length;
        lists=fresh;
        if(customList!=null && !lists.Any(l=>l.Id==customList)){Navigate(Section.Master);return;}
        if(unchanged && CompactCategories.SelectedIndex==(customList==null?(int)section:Categories.Length+Array.FindIndex(lists,l=>l.Id==customList)))return;
        paintedList=customList;
        ListTabs.Children.Clear();
        ListTabScroll.Visibility=lists.Length==0?Visibility.Collapsed:Visibility.Visible;
        var prior=switching;switching=true;
        try{
            while(CompactCategories.Items.Count>Categories.Length)CompactCategories.Items.RemoveAt(CompactCategories.Items.Count-1);
            foreach(var list in lists){
                CompactCategories.Items.Add(list.Name);
                var button=new Button{Content=list.Name+"  "+list.Count};
                if(list.Id==customList)button.Style=(Style)Application.Current.Resources["AccentButtonStyle"];
                button.Click+=(_,_)=>NavigateList(Section.Master,list.Id);
                ListTabs.Children.Add(button);
            }
            CompactCategories.SelectedIndex=customList==null?(int)section:Categories.Length+Array.FindIndex(lists,l=>l.Id==customList);
        }finally{switching=prior;}
    }

    private void CategoryCommand(MenuFlyout menu,string label,Func<Task> work)
    {
        var item=new MenuFlyoutItem{Text=label};
        item.Click+=async (_,_)=>{
            menu.Hide();
            try{await work();RefreshDirectory();}
            catch(Exception error){await WorkspaceForms.Notice(this,error.GetBaseException().Message);}
        };
        menu.Items.Add(item);
    }

    private void ShowCategoryActions(object sender,object e)
    {
        var store=CrmStore.Current;
        var menu=(MenuFlyout)sender;menu.Items.Clear();
        var category=section;
        var list=lists.FirstOrDefault(l=>l.Id==customList);
        string label=CurrentCategory;
        var row=currentPage?.Rows.FirstOrDefault(r=>r.Customer.Id==editing && (!Ledger || r.Entry?.Reference==selectedEntry?.Reference));
        if(list!=null || category is Section.Vip or Section.Active){
            CategoryCommand(menu,"添加客户到"+label,async ()=>{
                var who=WorkspaceForms.People();
                await WorkspaceForms.Form(this,"添加到"+label,"添加",()=>{
                    int id=WorkspaceForms.Person(who);
                    if(list!=null)store.SetListMember(list.Id,id,true);else store.SetCustomerFlag(id,category,true);
                },who);
            });
        }else if(Ledger){
            CategoryCommand(menu,"新增"+label+"登记",async ()=>{
                var who=WorkspaceForms.People(row?.Customer.Id);int owner=0;
                if(await WorkspaceForms.Form(this,"选择"+label+"客户","继续",()=>owner=WorkspaceForms.Person(who),who))
                    await WorkspaceForms.EditCustomerLedger(this,owner,category);
            });
        }else CategoryCommand(menu,"新建客户主档",async ()=>{if(await WorkspaceForms.NewCustomer(this) is int id)OpenMaster(id);});
        var marked=State.SelectedRows.Values.Distinct().ToArray();
        if(marked.Length>0 && lists.Length>0){
            CategoryCommand(menu,$"将勾选的 {marked.Length} 位客户加入分类",()=>ChooseTargetList(marked));
            if(list!=null)CategoryCommand(menu,$"从此分类移出勾选的 {marked.Length} 位客户",
                ()=>WorkspaceForms.Form(this,"从"+list.Name+"移出","确认移出",()=>store.SetListMembers(list.Id,marked,false),
                    new TextBlock{Text=$"共 {marked.Length} 位客户，保留客户主档。"}));
        }
        if(row!=null)AddRowCommands(menu,row);

        menu.Items.Add(new MenuFlyoutSeparator());
        CategoryCommand(menu,"新增分类页签",async ()=>{
            var name=WorkspaceForms.Text("分类名称");string? key=null;
            if(await WorkspaceForms.Form(this,"新增分类页签","创建",()=>key=store.SaveCustomerList(null,name.Text),name)){
                lists=store.CustomerLists();NavigateList(Section.Master,key);
            }
        });
        if(list!=null){
            CategoryCommand(menu,"重命名分类",async ()=>{
                var name=WorkspaceForms.Text("分类名称",list.Name);
                if(await WorkspaceForms.Form(this,"重命名 · "+list.Name,"保存",()=>store.SaveCustomerList(list.Id,name.Text),name)){
                    lists=store.CustomerLists();CategoryChanged?.Invoke(CurrentCategory);
                }
            });
            CategoryCommand(menu,"删除这个分类页签",async ()=>{
                if(await WorkspaceForms.Form(this,"删除分类 · "+list.Name,"删除分类",()=>store.DeleteCustomerList(list),
                    new TextBlock{Text="分类及其名单关系将被移除。客户主档和业务记录将保留。",TextWrapping=TextWrapping.Wrap})){
                    if(customList==list.Id)Navigate(Section.Master);
                    listStates.Remove(list.Id);
                }
            });
        }

    }

    private Task ChooseTargetList(int[] owners)
    {
        var target=new ComboBox{Header="目标分类",ItemsSource=lists,DisplayMemberPath="Name",SelectedIndex=0,HorizontalAlignment=HorizontalAlignment.Stretch};
        return WorkspaceForms.Form(this,"加入自定义分类","加入",()=>{
            if(target.SelectedItem is not CrmStore.UserList selected)throw new ArgumentException("请选择分类。");
            CrmStore.Current.SetListMembers(selected.Id,owners,true);
        },target);
    }

    private void AddRowCommands(MenuFlyout menu,DirectoryRow row)
    {
        var customer=row.Customer;
        var store=CrmStore.Current;
        var list=lists.FirstOrDefault(l=>l.Id==customList);
        string who=customer.Name.Length>0?customer.Name+" · "+customer.Number:customer.Number;
        if(lists.Length>0)CategoryCommand(menu,"将此客户加入分类…",()=>ChooseTargetList([customer.Id]));
        if(row.Entry is {} displayed){
            var entry=store.FindEntry(displayed.Reference);
            if(entry==null || entry.CustomerId!=customer.Id || entry.Section!=displayed.Section)return;
            string kind=LedgerCatalog.Name(entry.Section);
            var terminal=LedgerCatalog.Statuses(entry.Section)[^1];
            bool removed=State.LedgerState==CrmStore.RemovedLedgerFilter;
            if(!removed){
                CategoryCommand(menu,"编辑"+kind+"原单",()=>WorkspaceForms.EditEntryStatus(this,entry));
                if(entry.Section==Section.Registration){
                    if(entry.Status=="待确认")CategoryCommand(menu,"确认回表",()=>LedgerEditor.Edit(this,customer.Id,entry.Section,entry,"已确认"));
                    if(entry.Status=="已确认")CategoryCommand(menu,"撤销回表确认",()=>LedgerEditor.Edit(this,customer.Id,entry.Section,entry,"待确认"));
                }
                if(entry.Status!=terminal){
                    string action=entry.Section switch{Section.Stock=>"结束跟票",Section.Deposit=>"撤销入金",_=>"取消"+kind};
                    CategoryCommand(menu,action,()=>LedgerEditor.Edit(this,customer.Id,entry.Section,entry,terminal));
                }
            }
            if(removed || entry.Status==terminal){
                var action=removed?"恢复到台账":"从台账名单移除";
                CategoryCommand(menu,action,()=>WorkspaceForms.Form(this,action,action,()=>store.MoveLedgerRow(entry,removed),
                    new TextBlock{Text=who+"\n"+entry.Detail+" · "+entry.Reference+"\n移出的记录可在「已移出名单」中恢复。",TextWrapping=TextWrapping.Wrap}));
            }
            return;
        }
        CategoryCommand(menu,"编辑客户主档",()=>WorkspaceForms.EditProfile(this,customer));
        if(list!=null)
            CategoryCommand(menu,"从此分类移除客户",()=>WorkspaceForms.Form(this,"移出 · "+list.Name,"移出",()=>store.SetListMember(list.Id,customer.Id,false),new TextBlock{Text=who}));
        foreach(var flag in new[]{Section.Active,Section.Vip}){
            var on=flag==Section.Active?customer.Active:customer.Vip;
            var name=(on?"取消手动":"设为")+(flag==Section.Active?"热聊":"VIP");
            CategoryCommand(menu,name,async ()=>{
                if(await WorkspaceForms.Form(this,name,name,()=>store.SetCustomerFlag(customer.Id,flag,!on),new TextBlock{Text=who})
                    && flag==Section.Vip && on && store.FindCustomer(customer.Id)?.Vip==true)
                    await WorkspaceForms.Notice(this,"已取消手动标记，此客户仍有 VIP 群授予的标记。");
            });
        }
        if(list==null && section==Section.Master){
            CategoryCommand(menu,"移除主档（封存）",async ()=>{
                var reason=WorkspaceForms.Text("封存原因");
                await WorkspaceForms.Form(this,"封存主档 · "+who,"封存",()=>store.ArchiveCustomer(customer.Id,reason.Text,false),reason,
                    new TextBlock{Text="可从「封存档案」恢复此客户。"});
            });
        }
    }
}
