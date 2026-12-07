using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;

namespace WSNexus;

public sealed partial class AppShell
{
    private async Task CheckWorkspaceActions(string docs)
    {
        var cases=new List<string>();
        void Check(bool ok,string name)
        {
            if(!ok)throw new InvalidOperationException(name);
            cases.Add(name);
            File.WriteAllText(Path.Combine(docs,"workspace-actions.json"),JsonSerializer.Serialize(cases));
        }
        static async Task Wait(Func<bool> ready,string description)
        {
            var watch=System.Diagnostics.Stopwatch.StartNew();
            while(!ready()){if(watch.Elapsed.TotalSeconds>6)throw new TimeoutException(description);await Task.Delay(20);}
        }
        bool Hit(FrameworkElement e)=>e.IsLoaded && VisualTreeHelper.FindElementsInHostCoordinates(ControlCenter(e),this).Contains(e);

        NavigateModule("客户运营中心");
        Customers.Navigate(Section.Master);
        await Customers.DirectoryReady;
        Customers.OpenMaster(1);
        await Customers.DirectoryReady;
        var toggle=(ToggleButton)Customers.FindName("ExtendedColumns");
        ((IToggleProvider)new ToggleButtonAutomationPeer(toggle).GetPattern(PatternInterface.Toggle)).Toggle();
        var slider=(ScrollBar)Customers.FindName("DataScrollBar");
        var scroll=(ScrollViewer)Customers.FindName("HorizontalTable");
        var header=(ScrollViewer)Customers.FindName("HeadScroll");
        var list=(ListView)Customers.FindName("RowList");
        await Wait(()=>toggle.IsChecked==true && slider.Maximum>0 && Hit(slider),"打开详情后扩展列滚动条可命中");
        var row=list.Items.Cast<Grid>().Single(r=>((DirectoryRow)r.Tag).Customer.Id==1);
        list.ScrollIntoView(row);
        await Wait(()=>row.Children.Count>0,"首行绘制");
        var hot=ControlCenter(VisibleFlag(1,Section.Active));
        var vip=ControlCenter(VisibleFlag(1,Section.Vip));
        var range=(IRangeValueProvider)new ScrollBarAutomationPeer(slider).GetPattern(PatternInterface.RangeValue);
        range.SetValue(range.Maximum);
        await Wait(()=>scroll.HorizontalOffset>0 && Math.Abs(scroll.HorizontalOffset-scroll.ScrollableWidth)<1 &&
            Math.Abs(header.HorizontalOffset-scroll.HorizontalOffset)<1,"水平滚动并同步表头");
        var groupNumbers=((DirectoryRow)row.Tag).Customer.GroupNumbers;
        var cell=row.Children.OfType<TextBlock>().Single(t=>t.Text==groupNumbers);
        Check(groupNumbers.Length>0 && Hit(cell) && ((Border)Customers.FindName("DetailPane")).Visibility==Visibility.Visible,"打开详情可滚到群编号");
        Check(ControlCenter(VisibleFlag(1,Section.Active))==hot && ControlCenter(VisibleFlag(1,Section.Vip))==vip,"横滚前后热聊和 VIP 位置固定且可点");
        var menu=(MenuFlyout)cell.ContextFlyout;
        menu.ShowAt(cell);
        await Wait(()=>menu.IsOpen,"群编号右键菜单");
        var copy=menu.Items.OfType<MenuFlyoutItem>().Single(i=>i.Text=="复制单元格");
        Check(ReferenceEquals(menu.Target,cell) && copy.IsEnabled,"群编号右键复制准确定位到当前单元格");
        menu.Hide();
        await CaptureCenter(Path.Combine(docs,"主档扩展列.png"));

        NavigateModule("群组监控");
        await GroupDesk.OpenGroup("专用 A","SG-01",1);
        Button Action(string id)=>(Button)GroupDesk.FindName(id);
        var rows=(ListView)GroupDesk.FindName("Rows");
        ContentDialog? Dialog()=>VisualTreeHelper.GetOpenPopupsForXamlRoot(XamlRoot)
            .SelectMany(p=>Under<ContentDialog>(p.Child)).FirstOrDefault(d=>Under<Button>(d).Any(b=>b.IsLoaded && Equals(b.Content,d.PrimaryButtonText)));
        async Task<ContentDialog> Start(string id)
        {
            Invoke(Action(id));await Wait(()=>Dialog()!=null,id+" 对话框");return Dialog()!;
        }
        async Task Finish(ContentDialog d,bool save=true)
        {
            Invoke(Under<Button>(d).First(b=>Equals(b.Content,save?d.PrimaryButtonText:d.CloseButtonText)));
            await Wait(()=>Dialog()==null,"关闭登记对话框");await GroupDesk.RegistrationReady.WaitAsync(TimeSpan.FromSeconds(6));await GroupDesk.ContentReady;
        }
        TextBox Field(ContentDialog d,string key)=>Under<TextBox>(d).Single(t=>Equals(t.Header,key));
        var dialog=await Start("MemberAction");
        Check(Field(dialog,"群组标识").IsReadOnly && Field(dialog,"群组标识").Text=="SG-01" && dialog.Title.ToString()!.Contains("专用 A"),"进退群登记锁定当前群和账号");
        Field(dialog,"可靠原始号码（国际格式）").Text="+12025550142";
        Field(dialog,"来源事件编号").Text="workspace-test";
        await Finish(dialog);
        Check(GroupDesk.Tab==1 && GroupDesk.Group=="SG-01" && rows.Items.Cast<GroupDetail>().Any(x=>x.Detail.Contains("workspace-test")),"登记后留在进退群页并显示新事件");
        GroupDesk.SelectTab(2);await GroupDesk.ContentReady;
        dialog=await Start("TrackAction");
        Field(dialog,"消息编号").Text="workspace-read";await Finish(dialog);
        var track=rows.Items.Cast<GroupDetail>().Single(x=>x.Key=="workspace-read");
        rows.SelectedItem=track;Invoke(Action("ReceiptAction"));
        await Wait(()=>rows.Items.Cast<GroupDetail>().Any(x=>x.Detail.Contains("+12025550142")),"冻结目标名单");
        rows.SelectedItem=rows.Items.Cast<GroupDetail>().Single(x=>x.Detail.Contains("+12025550142"));
        dialog=await Start("ReceiptAction");
        Check(Field(dialog,"指定消息标识").IsReadOnly && Field(dialog,"指定消息标识").Text=="workspace-read","回执绑定所选消息和目标成员");
        await Finish(dialog);
        Check(GroupDesk.Tab==2 && GroupDesk.Group=="SG-01" && rows.Items.Cast<GroupDetail>().Any(x=>x.Detail.Contains("+12025550142") && x.Status=="已读"),"保存回执后当前目标状态更新");
        Invoke(Action("ReadBack"));await Wait(()=>rows.Items.Cast<GroupDetail>().Any(r=>r.Key=="workspace-read"),"返回追踪列表");
        dialog=await Start("TrackAction");Field(dialog,"消息编号").Text="cancelled-input";await Finish(dialog,false);
        Check(rows.Items.Cast<GroupDetail>().All(x=>x.Key!="cancelled-input") && GroupDesk.Tab==2,"取消登记不写入且保留页签");
        GroupDesk.SelectAccount("专用 B");await GroupDesk.ContentReady;
        Check(GroupDesk.Group=="" && !Action("TrackAction").IsEnabled && !Action("ReceiptAction").IsEnabled,"无群账号无法沿用旧群登记");
        NavigateModule("系统设置");
        var settings=Operations.SettingsCenter;
        var filter=(TextBox)settings.FindName("Filter");
        var groups=(ListView)settings.FindName("Groups");
        var title=(TextBlock)settings.FindName("Title");
        foreach(var (term,expected) in new[]{("外观与主题","外观与导航"),("导航布局","外观与导航"),("本地存储","本地数据与备份"),("数据备份","本地数据与备份")})
        {
            filter.Text=term;
            await Wait(()=>groups.Items.Count==1 && title.Text==expected,term);
            Check(true,term+"唯一定位到"+expected);
        }
        Check(((TextBlock)settings.FindName("Description")).Text.Contains(CrmStore.Current.DatabasePath),"合并设置显示当前数据库路径");
        Invoke((Button)settings.FindName("OpenAction"));
        await Wait(()=>Operations.ActiveTab=="加密备份","设置打开原生备份页");
        Check(true,"合并设置可进入备份恢复");
        // 接入设置：账号选择设备登录或 WAHA，地址先校验再保存，保存后网关按新方式重建。
        NavigateModule("系统设置");
        await Wait(()=>Operations.ActiveTab=="工作区设置","返回工作区设置");
        settings=Operations.SettingsCenter;
        title=(TextBlock)settings.FindName("Title");
        filter=(TextBox)settings.FindName("Filter");
        groups=(ListView)settings.FindName("Groups");
        settings.SelectSettings("接入方式");
        var openWatch=System.Diagnostics.Stopwatch.StartNew();
        while(title.Text!="接入方式" && openWatch.Elapsed.TotalSeconds<6)await Task.Delay(50);
        if(title.Text!="接入方式")
            throw new InvalidOperationException("打开接入设置：title="+title.Text+" filter="+filter.Text+
                " items="+groups.Items.Count+" sel="+groups.SelectedItem+" source="+groups.ItemsSource);
        var bridgeAccount=(ComboBox)settings.FindName("BridgeAccount");
        var choice=(ComboBox)settings.FindName("BridgeChoice");
        var url=(TextBox)settings.FindName("WahaUrl");
        var bridgeState=(TextBlock)settings.FindName("BridgeState");
        var saveBridge=(Button)settings.FindName("SaveBridge");
        bridgeAccount.SelectedIndex=0;
        await Wait(()=>bridgeAccount.SelectedItem is string && choice.SelectedIndex>=0,"接入设置加载账号与当前方式");
        string owner=(string)bridgeAccount.SelectedItem;
        choice.SelectedIndex=1;
        url.Text="ftp://bad";
        Invoke(saveBridge);
        Check(BridgeGateway.KindFor(owner)!=BridgeKind.Waha && bridgeState.Text.Contains("http"),"接入设置拒绝无效地址");
        url.Text="http://127.0.0.1:9";
        Invoke(saveBridge);
        Check(BridgeGateway.KindFor(owner)==BridgeKind.Waha && WahaSettings.Read(owner)?.Url=="http://127.0.0.1:9","接入设置保存 WAHA 地址");
        await SaveWindowImage(Path.Combine(docs,"bridge-settings.png"));
        choice.SelectedIndex=0;
        Invoke(saveBridge);
        Check(BridgeGateway.KindFor(owner)==BridgeKind.Device && BridgeGateway.Private(owner).Kind==BridgeKind.Device,"接入设置可切回设备登录并立即生效");
        BridgeGateway.Forget(owner);
    }
}
