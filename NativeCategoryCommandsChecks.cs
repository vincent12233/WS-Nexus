using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace WSNexus;

public sealed partial class AppShell
{
    private async Task CheckCategoryCommands(int owner,string signup,List<string> checks)
    {
        var store=CrmStore.Current;
        NavigateModule("客户运营中心");
        Customers.OpenMaster(owner);await Customers.DirectoryReady;
        var button=(Button)Customers.FindName("CategoryActions");
        var menu=(MenuFlyout)button.Flyout;
        async Task<ContentDialog> OpenAction(string label){
            await Customers.DirectoryReady;
            await AwaitCenterState(()=>!menu.IsOpen && !VisualTreeHelper.GetOpenPopupsForXamlRoot(XamlRoot).Any(p=>Under<ContentDialog>(p.Child).Any()),"前一操作关闭");
            Invoke(button);
            try{await AwaitCenterState(()=>menu.IsOpen && menu.Items.OfType<MenuFlyoutItem>().Any(i=>i.Text==label),"名单操作 "+label);}
            catch(Exception ex){throw new InvalidOperationException(label+" / "+Customers.CurrentCategory+" / "+menu.IsOpen+" / "+string.Join("、",menu.Items.OfType<MenuFlyoutItem>().Select(i=>i.Text)),ex);}
            var item=menu.Items.OfType<MenuFlyoutItem>().Single(i=>i.Text==label);
            ((IInvokeProvider)FrameworkElementAutomationPeer.CreatePeerForElement(item).GetPattern(PatternInterface.Invoke)).Invoke();
            ContentDialog? Find()=>VisualTreeHelper.GetOpenPopupsForXamlRoot(XamlRoot).SelectMany(p=>Under<ContentDialog>(p.Child)).FirstOrDefault(d=>Under<Button>(d).Any(b=>b.IsLoaded && Equals(b.Content,d.PrimaryButtonText)));
            await AwaitCenterState(()=>Find()!=null,"打开 "+label);return Find()!;
        }
        void Submit(ContentDialog d)=>Invoke(Under<Button>(d).Single(b=>Equals(b.Content,d.PrimaryButtonText)));
        void Check(bool ok,string message){if(!ok)throw new InvalidOperationException(message);checks.Add(message);}
        var add=await OpenAction("新增分类页签");Under<TextBox>(add).Single().Text="本周回访";Submit(add);
        await AwaitCenterState(()=>Customers.CurrentCategory=="本周回访","新增直达自定义页签");
        var list=store.CustomerLists().Single(x=>x.Name=="本周回访");
        var join=await OpenAction("添加客户到本周回访");
        var picker=Under<ComboBox>(join).Single();
        picker.SelectedItem=picker.Items.OfType<ComboBoxItem>().Single(i=>Equals(i.Tag,owner));Submit(join);
        await AwaitCenterState(()=>store.CustomerLists().Single(x=>x.Id==list.Id).Count==1,"加入自定义分类");
        var rename=await OpenAction("重命名分类");Under<TextBox>(rename).Single().Text="回访名单";Submit(rename);
        await AwaitCenterState(()=>Customers.CurrentCategory=="回访名单","重命名时保留当前分类");
        Check(store.ReadDirectory(Section.Master,"",0,0,0,50,scope:new("自定义分类",list.Id)).Rows.Single().Customer.Id==owner,"自定义名单按成员筛选，更名保留成员");
        var remove=await OpenAction("删除这个分类页签");Submit(remove);
        await AwaitCenterState(()=>Customers.CurrentCategory=="主档案","删除后回到主档案");
        Check(store.CustomerLists().All(x=>x.Id!=list.Id) && store.FindCustomer(owner)!=null && store.FindEntry(signup)!=null,"删除分类保留主档与原单");

        Customers.Navigate(Section.Registration);await Customers.DirectoryReady;
        var nativeRows=(ListView)Customers.FindName("RowList");
        var target=nativeRows.Items.OfType<Grid>().Single(i=>((DirectoryRow)i.Tag).Entry?.Reference==signup);
        await ClickDirectoryRow(nativeRows,nativeRows.Items.IndexOf(target));
        var confirm=await OpenAction("确认回表");Submit(confirm);
        await AwaitCenterState(()=>store.FindEntry(signup)?.Status=="已确认","报名名单直接确认回表");
        Check(store.GroupReportRows(new(),new("220011001@g.us",2),default).Length==1,"报名名单确认后同步统计");
        await Customers.DirectoryReady;
        var cancel=await OpenAction("取消报名");Under<TextBox>(cancel).Single(b=>Equals(b.Header,"取消原因")).Text="合成取消";Submit(cancel);
        try{await AwaitCenterState(()=>store.FindEntry(signup)?.Status=="已取消","取消报名");}
        catch(Exception ex){throw new InvalidOperationException("报名状态 "+store.FindEntry(signup)?.Status+" / "+string.Join(" | ",Under<TextBlock>(cancel).Select(t=>t.Text).Where(s=>!string.IsNullOrEmpty(s))),ex);}
        Check(store.GroupReportRows(new(),new("220011001@g.us",2),default).Length==0,"取消报名后回表明细和人数同步移除");
        await Customers.DirectoryReady;
        await AwaitCenterState(()=>nativeRows.Items.OfType<Grid>().Any(i=>i.Tag is DirectoryRow r && r.Entry?.Reference==signup && r.Entry.Status=="已取消"),"名单刷新到已取消的原单");
        var hide=await OpenAction("从台账名单移除");Submit(hide);
        await AwaitCenterState(()=>store.ReadDirectory(Section.Registration,"活动",0,0,0,50).Total==0,"移除已取消登记");
        var filter=(ComboBox)Customers.FindName("LedgerFilter");filter.SelectedItem=CrmStore.RemovedLedgerFilter;
        await Customers.DirectoryReady;
        await ClickDirectoryRow(nativeRows,0);
        var restore=await OpenAction("恢复到台账");Submit(restore);
        await AwaitCenterState(()=>store.ReadDirectory(Section.Registration,"活动",0,0,0,50).Total==1,"恢复已移出记录");
        Check(store.FindEntry(signup)?.Status=="已取消","恢复名单展示保留取消状态");
        int sample=store.AddCustomer("+12025550181","分类专项客户");
        foreach(var flag in new[]{Section.Active,Section.Vip}){
            store.SetCustomerFlag(sample,flag,true);
            Check(store.ReadDirectory(flag,"分类专项客户",0,0,0,10).Total==1,"人工加入"+flag);
            store.SetCustomerFlag(sample,flag,false);
            Check(store.ReadDirectory(flag,"分类专项客户",0,0,0,10).Total==0,"取消手动标记"+flag);
        }
        foreach(var kind in new[]{Section.Stock,Section.Account,Section.Deposit}){
            string terminal=LedgerCatalog.Statuses(kind)[^1];
            var fields=new Dictionary<string,string>();
            if(kind==Section.Account)fields["取消原因"]="合成取消";
            if(kind==Section.Deposit)fields["撤销原因"]="合成撤销";
            var reference=store.Register(sample,kind,"名单专项",terminal,DateTime.Today,kind==Section.Deposit?10m:null,"USD",fields:fields);
            var order=store.FindEntry(reference)!;
            store.MoveLedgerRow(order,false);
            Check(store.ReadDirectory(kind,"名单专项",0,0,0,10).Total==0 &&
                store.ReadDirectory(kind,"名单专项",0,0,0,10,ledgerState:CrmStore.RemovedLedgerFilter).Total==1,"终止原单可移出"+kind);
            store.MoveLedgerRow(order,true);
            Check(store.ReadDirectory(kind,"名单专项",0,0,0,10).Total==1,"恢复原单"+kind);
        }
        store.ArchiveCustomer(sample,"名单专项",false);
        Check(store.FindCustomer(sample)==null,"封存主档从名单移除");
        store.ArchiveCustomer(sample,"名单专项",true);
        Check(store.FindCustomer(sample)!=null,"恢复封存主档");
    }
}
