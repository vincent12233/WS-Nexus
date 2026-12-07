using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.UI.Xaml.Controls;

namespace WSNexus;

public sealed partial class AppShell
{
    private async Task GroupHandlingCheck(string docs)
    {
        const string a="专用 A",g="SG-01",other="SG-02",eventId="notice-same",phone="+12025550183",identity="qa-person";
        var store=CrmStore.Current;
        var now=DateTimeOffset.UtcNow;
        store.SetGroup(a,g,"周三交流小组",true);
        store.SetGroup(a,other,"新成员答疑",true);
        store.ApplySyntheticBatch([
            new(a,g,"entry-first","进群",now,phone),new(a,g,eventId,"退群",now.AddSeconds(1),phone),
            new(a,other,eventId,"进群",now,phone),new(a,g,"verify-me","进群",now,Member:identity),
            new(a,g,"await-entry","退群",now.AddMinutes(1),"+12025550185"),
            new(a,g,"broken","异常事件",now)]);
        var id=int.Parse(store.Query("SELECT id FROM customer WHERE phone=$p0",phone).Single()[0]);
        var notice=new GroupNotice(a,g,eventId,id);
        var checks=new List<string>();
        void Check(bool ok,string label){if(!ok)throw new InvalidOperationException(label);checks.Add(label);}
        OpenCenterPage(CenterPage.Find("通知","待处理"));
        var list=(ListView)Operations.FindName("Items");
        var rows=(ListView)GroupDesk.FindName("Rows");
        var filter=(ComboBox)GroupDesk.FindName("EventFilter");
        var commands=(CommandBar)Operations.FindName("Commands");
        Button Action(string name)=>(Button)GroupDesk.FindName(name);
        var current=list.Items.OfType<ActivityItem>().Single(r=>r.Key==notice.ListKey);
        list.SelectedItem=current;
        Invoke(commands.PrimaryCommands.OfType<AppBarButton>().Single(b=>b.Label=="查看群组事件"));
        await AwaitCenterState(()=>rows.SelectedItem is GroupDetail {EventId:eventId,Queue:"待确认提醒"} &&
            GroupDesk.Group==g && GroupDesk.Account==a,"通知定位本群原事件");
        Check(rows.SelectedItem is GroupDetail {Status:"退群"} selected && selected.CustomerId==id,"同号事件按账号、群和成员准确定位");
        var profile=Under<Button>(rows).First(b=>Equals(b.Content,"查看主档") && b.DataContext is GroupDetail {EventId:eventId});
        Invoke(profile);await AwaitCenterState(()=>Customers.DetailCustomerId==id,"从提醒核对成员主档");
        Invoke(ReturnToGroup);await AwaitCenterState(()=>rows.SelectedItem is GroupDetail {EventId:eventId} && GroupDesk.Visibility==Microsoft.UI.Xaml.Visibility.Visible,"从主档返回原事件");
        Check(Action("BackToNotices").Visibility==Microsoft.UI.Xaml.Visibility.Visible,"往返档案保留提醒来源");
        Invoke(Action("ConfirmNotice"));
        await AwaitCenterState(()=>rows.SelectedItem is GroupDetail {EventId:eventId,Queue:"已确认提醒"},"确认后刷新对应提醒");
        Check(store.Query("SELECT handled FROM member_notice WHERE account=$p0 AND group_id=$p1 AND event_id=$p2",a,other,eventId).Single()[0]=="0","确认不影响其他群同号提醒");
        await CaptureCenter(Path.Combine(docs,"群内提醒处理.png"));
        Invoke(Action("BackToNotices"));
        await AwaitCenterState(()=>Operations.ActiveTab=="已处理" && list.SelectedItem is ActivityItem item && item.Key==notice.ListKey,"返回已处理列表并定位已确认提醒");
        Check(list.SelectedItem is ActivityItem {Key:var key} && key==notice.ListKey,"返回列表保留正确提醒");
        NavigateModule("群组监控");await GroupDesk.OpenGroup(a,g,1);
        var pulseRow=store.Query("""
            SELECT
              (SELECT COUNT(*) FROM member_event WHERE kind='进群' AND date(at,'localtime')=$p0 AND account=$p1),
              (SELECT COUNT(*) FROM member_event WHERE kind='退群' AND date(at,'localtime')=$p0 AND account=$p1),
              (SELECT COUNT(*) FROM member_notice WHERE handled=0 AND account=$p1),
              (SELECT COUNT(*) FROM member WHERE present=1 AND account=$p1)
            """,DateTime.Today.ToString("yyyy-MM-dd"),a)[0];
        TextBlock Pulse(string name)=>(TextBlock)GroupDesk.FindName(name);
        Check(Pulse("PulseJoins").Text==pulseRow[0]&&Pulse("PulseLeaves").Text==pulseRow[1]
            &&Pulse("PulseNotices").Text==pulseRow[2]&&Pulse("PulseLive").Text==pulseRow[3],
            "群组画像与当日事件、提醒、在群事实一致");
        Check(int.Parse(pulseRow[0])>0&&int.Parse(pulseRow[1])>0,"当日进群与退群事件已计入画像");
        filter.SelectedItem="待核对身份";await GroupDesk.ContentReady;
        rows.SelectedItem=rows.Items.Cast<GroupDetail>().Single(r=>r.Identity==identity);
        Check(((GroupDetail)rows.SelectedItem).CustomerId==0 && Action("VerifyIdentity").Visibility==Microsoft.UI.Xaml.Visibility.Visible,"待核对身份没有可误开的客户档案");
        ContentDialog? Dialog()=>Microsoft.UI.Xaml.Media.VisualTreeHelper.GetOpenPopupsForXamlRoot(XamlRoot)
            .SelectMany(p=>Under<ContentDialog>(p.Child)).FirstOrDefault(d=>Under<Button>(d).Any(b=>b.IsLoaded && Equals(b.Content,d.PrimaryButtonText)));
        async Task<ContentDialog> StartVerify(){
            Invoke(Action("VerifyIdentity"));await AwaitCenterState(()=>Dialog()!=null,"核对来源号码对话框");return Dialog()!;
        }
        var dialog=await StartVerify();
        Invoke(Under<Button>(dialog).Single(b=>Equals(b.Content,dialog.CloseButtonText)));
        await AwaitCenterState(()=>Dialog()==null,"取消核对");await GroupDesk.HandlingReady;
        Check(store.Query("SELECT phone FROM identity_map WHERE account=$p0 AND identity=$p1",a,identity).Length==0,"取消不会绑定号码");
        dialog=await StartVerify();
        Under<TextBox>(dialog).Single(x=>Equals(x.Header,"已核实的国际格式号码")).Text="+12025550184";
        Invoke(Under<Button>(dialog).Single(b=>Equals(b.Content,dialog.PrimaryButtonText)));
        await AwaitCenterState(()=>Dialog()==null && rows.Items.Count==0,"核对后清除已解决项");
        await GroupDesk.HandlingReady;
        filter.SelectedIndex=0;await GroupDesk.ContentReady;
        Check(rows.Items.Cast<GroupDetail>().Single(r=>r.EventId=="verify-me").CustomerId>0,"核实后事件关联至真实本地主档");
        filter.SelectedItem="待匹配退群";await GroupDesk.ContentReady;
        Check(rows.Items.Cast<GroupDetail>().Single(r=>r.EventId=="await-entry").CustomerId==0,"单独列出缺少匹配进群记录的退群事件");
        store.ReceiveMember(new(a,g,"later-entry","+12025550185","进群",now));
        GroupDesk.Refresh();await GroupDesk.ContentReady;
        Check(rows.Items.Count==0 && store.Query("SELECT present FROM member JOIN customer c ON c.id=customer_id WHERE account=$p0 AND group_id=$p1 AND phone=$p2",a,g,"+12025550185").Single()[0]=="0","迟到进群完成匹配，最终关系为已退群");
        store.ApplySyntheticBatch([
            new(a,g,"pause-source","群组状态",now,Value:"停用"),
            new(a,g,"paused-member","进群",now,"+12025550189"),
            new(a,g,"enable-source","群组状态",now.AddMinutes(1),Value:"启用")]);
        filter.SelectedItem="处理异常";await GroupDesk.ContentReady;
        rows.SelectedItem=rows.Items.Cast<GroupDetail>().Single(r=>r.EventId=="paused-member");
        Invoke(Action("RetryEvent"));
        await AwaitCenterState(()=>rows.Items.Cast<GroupDetail>().All(r=>r.EventId!="paused-member"),"恢复群组后重试队列");
        await GroupDesk.HandlingReady;
        Check(store.Query("SELECT count(*) FROM member_event WHERE account=$p0 AND group_id=$p1 AND event_id='paused-member'",a,g).Single()[0]=="1",
            "恢复群组后重试，成员事件仅入账一次");
        var failed=rows.Items.Cast<GroupDetail>().Single(r=>r.EventId=="broken");
        rows.SelectedItem=failed;
        Check(failed.Detail.Contains("1/3"),"显示异常原因及当次尝试数");
        Invoke(Action("RetryEvent"));
        await AwaitCenterState(()=>rows.SelectedItem is GroupDetail r && r.Detail.Contains("2/3"),"第一次手动重试");
        await GroupDesk.HandlingReady;
        Invoke(Action("RetryEvent"));
        await AwaitCenterState(()=>rows.Items.Cast<GroupDetail>().Any(r=>r.Detail.Contains("已达重试上限")),"达到原有三次限制");
        Check(Action("RetryEvent").Visibility==Microsoft.UI.Xaml.Visibility.Collapsed &&
            store.Query("SELECT attempts FROM group_inbox WHERE account=$p0 AND group_id=$p1 AND source_id='broken'",a,g).Single()[0]=="3","达到上限后关闭重试入口");
        await CaptureCenter(Path.Combine(docs,"群事件异常处理.png"));
        GroupDesk.SelectAccount("专用 B");await GroupDesk.ContentReady;
        Check(rows.Items.Count==0 && Action("BackToNotices").Visibility==Microsoft.UI.Xaml.Visibility.Collapsed,"切换无群账号清空旧操作");
        File.WriteAllText(Path.Combine(docs,"group-handling.json"),JsonSerializer.Serialize(checks));
    }
    private async Task ReadingLinksCheck(string docs)
    {
        const string account="专用 A",group="SG-01",message="read-links-qa",phone="+12025550186";
        const string delivered="+12025550187",noReceipt="+12025550188";
        var store=CrmStore.Current;
        var now=DateTimeOffset.UtcNow;
        store.ApplySyntheticBatch([
            new(account,group,"member-unread","进群",now,phone),
            new(account,group,"member-delivered","进群",now,delivered),
            new(account,group,"member-unknown","进群",now,noReceipt)]);
        store.Track(account,group,message,"等待回执",null,"定向通知");
        store.Track(account,group,"总数来源","仅总数",7);
        store.Track(account,"SG-02",message,"等待回执",null,"其他群的同号消息");
        int Customer(string number)=>int.Parse(store.Query("SELECT id FROM customer WHERE phone=$p0",number).Single()[0]);
        int id=Customer(phone);
        store.RecordReceipt(account,group,message,Customer("+14155550101"),"已读");
        store.RecordReceipt(account,group,message,id,"明确未读");
        store.RecordReceipt(account,group,message,Customer(delivered),"已送达");
        NavigateModule("群组监控");await GroupDesk.OpenGroup(account,group,2);
        var rows=(ListView)GroupDesk.FindName("Rows");
        var search=(TextBox)GroupDesk.FindName("Search");
        var filter=(ComboBox)GroupDesk.FindName("ReadFilter");
        var back=(Button)GroupDesk.FindName("ReadBack");
        var counts=(TextBlock)GroupDesk.FindName("ReceiptCounts");
        var heading=(TextBlock)GroupDesk.FindName("ReceiptHeading");
        var results=new List<string>();
        void Check(bool pass,string label)
        {
            if(!pass)throw new InvalidOperationException(label);
            results.Add(label);
        }
        GroupDetail[] Shown()=>rows.Items.Cast<GroupDetail>().ToArray();
        async Task Press(Button button){Invoke(button);await NextPaint();await GroupDesk.ContentReady;}
        async Task RowAction(string label,Func<GroupDetail,bool> match)
        {
            Button? Find()=>Under<Button>(rows).FirstOrDefault(b=>b.IsLoaded && Equals(b.Content,label) &&
                b.Visibility==Microsoft.UI.Xaml.Visibility.Visible && b.DataContext is GroupDetail row && match(row));
            await AwaitCenterState(()=>Find()!=null,label);await Press(Find()!);
        }
        Check(Shown().Single(x=>x.Key=="总数来源").RelatedVisibility==Microsoft.UI.Xaml.Visibility.Collapsed,
            "仅总数消息没有逐人成员入口");
        search.Text="定向通知";
        await RowAction("成员回执",row=>row.Key==message);
        Check(heading.Text.Contains(message) && heading.Text.Contains("定向通知") && counts.Text.Contains("已读 1") &&
            counts.Text.Contains("确认未读 1") && counts.Text.Contains("未知 2") && counts.Text.Contains("有效目标 4"),"指定消息按原口径显示全量统计");
        Check(Shown().Where(r=>r.SectionTitle!="").Select(r=>r.SectionTitle).SequenceEqual(new[]{"已读","确认未读","状态未知"}),
            "全部名单分开显示已读、确认未读、未知");
        await CaptureCenter(Path.Combine(docs,"指定阅读成员回执.png"));
        filter.SelectedIndex=3;await GroupDesk.ContentReady;
        Check(Shown().Length==2 && Shown().All(r=>r.Status=="状态未知") && Shown().Any(r=>r.Detail.Contains("仅已送达")) &&
            Shown().Any(r=>r.Detail.Contains("无逐人回执")),"仅送达与无回执均保留未知，行内说明来源");
        filter.SelectedIndex=1;await GroupDesk.ContentReady;
        Check(Shown().Length==1 && Shown()[0].Status=="已读","已读筛选独立");
        filter.SelectedIndex=2;search.Text=phone;await GroupDesk.ContentReady;
        Check(Shown().Length==1 && Shown()[0].CustomerId==id && counts.Text.Contains("有效目标 4"),"确认未读和号码组合筛选不改变消息分母");
        async Task ProfileAndBack()
        {
            await RowAction("查看主档",row=>row.CustomerId==id);
            Check(Customers.DetailCustomerId==id,"打开当前成员的客户档案");
            await Press(ReturnToGroup);
        }
        bool OriginalReceipt()=>GroupDesk.Tab==2 && GroupDesk.Account==account && GroupDesk.Group==group &&
            heading.Text.Contains(message) && filter.SelectedIndex==2 && search.Text==phone &&
            rows.SelectedItem is GroupDetail {Status:"确认未读"} selected && selected.CustomerId==id;
        await ProfileAndBack();
        Check(OriginalReceipt(),"直接从档案返回原消息、复合筛选和成员");
        await RowAction("定位成员",row=>row.CustomerId==id);
        Check(GroupDesk.Tab==0 && rows.SelectedItem is GroupDetail member && member.CustomerId==id && member.Status=="在群",
            "从回执定位当前群名册的成员关系");
        await ProfileAndBack();
        Check(GroupDesk.Tab==0 && Equals(back.Content,"返回成员回执"),"从名册查看档案后保留回执返回入口");
        await Press(back);
        Check(OriginalReceipt(),"从名册返回原消息、复合筛选和成员");
        await Press(back);
        Check(search.Text=="定向通知" && rows.SelectedItem is GroupDetail tracking && tracking.Key==message,"返回追踪列表恢复搜索和选中的消息");
        await GroupDesk.OpenGroup(account,"SG-02",2);
        await RowAction("成员回执",row=>row.Key==message);
        Check(heading.Text.Contains("其他群") && Shown().All(r=>r.CustomerId!=id) && filter.SelectedIndex==0,"同号消息按群隔离");
        GroupDesk.SelectAccount("专用 B");await GroupDesk.ContentReady;
        Check(rows.Items.Count==0 && back.Visibility==Microsoft.UI.Xaml.Visibility.Collapsed &&
            counts.Visibility==Microsoft.UI.Xaml.Visibility.Collapsed,"无群账号清空追踪、统计及返回入口");
        File.WriteAllText(Path.Combine(docs,"reading-links.json"),JsonSerializer.Serialize(results));
    }

    private async Task GroupLinksCheck(string docs)
    {
        const string account="专用 A",group="SG-01",otherGroup="SG-other",phone="+12025550187";
        var store=CrmStore.Current;
        var at=DateTimeOffset.UtcNow;
        store.ApplySyntheticBatch(new CrmStore.GroupInput[]{
            new(account,group,"link-enter","进群",at,phone),
            new(account,otherGroup,"other-directory","群组登记",at,Value:"专项第二群"),
            new(account,otherGroup,"other-enter","进群",at,phone),
            new(account,group,"link-leave","退群",at.AddMinutes(1),phone)});
        int id=int.Parse(store.Query("SELECT id FROM customer WHERE phone=$p0",phone).Single()[0]);
        var results=new List<string>();
        void Check(bool pass,string label)
        {
            if(!pass)throw new InvalidOperationException(label);
            results.Add(label);
        }
        NavigateModule("群组监控");
        await GroupDesk.OpenGroup(account,group,0);
        var rows=(ListView)GroupDesk.FindName("Rows");
        var search=(TextBox)GroupDesk.FindName("Search");
        var status=(ComboBox)GroupDesk.FindName("StatusPicker");
        var eventFilter=(ComboBox)GroupDesk.FindName("EventFilter");
        async Task RowAction(string label)
        {
            await AwaitCenterState(()=>Under<Button>(rows).Any(b=>Equals(b.Content,label) &&
                b.IsLoaded && b.DataContext is GroupDetail r && r.CustomerId==id),label);
            var button=Under<Button>(rows).First(b=>Equals(b.Content,label) &&
                b.IsLoaded && b.DataContext is GroupDetail r && r.CustomerId==id);
            Invoke(button);await NextPaint();await GroupDesk.ContentReady;
        }
        status.SelectedIndex=2;search.Text=phone;await GroupDesk.ContentReady;
        Check(rows.Items.Count==1 && rows.Items[0] is GroupDetail {Status:"已退群"} r && r.CustomerId==id,
            "进群自动建档，退群后仍能从本群名册定位档案");
        await RowAction("查看主档");
        Check(Customers.DetailCustomerId==id && ReturnToGroup.Visibility==Microsoft.UI.Xaml.Visibility.Visible,"从成员打开对应客户档案");
        Invoke(ReturnToGroup);await NextPaint();await GroupDesk.ContentReady;
        Check(GroupDesk.Account==account && GroupDesk.Group==group && GroupDesk.Tab==0 && search.Text==phone &&
            status.SelectedIndex==2 && rows.SelectedItem is GroupDetail selected && selected.CustomerId==id,"返回保留群、名册筛选和选中成员");
        await RowAction("进退记录");
        Check(GroupDesk.Tab==1 && rows.Items.Cast<GroupDetail>().Select(x=>x.EventId).SequenceEqual(new[]{"link-leave","link-enter"}),
            "同一成员仅显示当前群两条事件");
        eventFilter.SelectedIndex=2;await GroupDesk.ContentReady;
        Check(rows.Items.Count==1 && rows.Items[0] is GroupDetail filtered && filtered.Title.Contains(phone) &&
            ((TextBlock)GroupDesk.FindName("Notice")).Text.Contains(phone),"无姓名成员以号码标识，成员与退群筛选叠加");
        await CaptureCenter(Path.Combine(docs,"成员进退记录.png"));
        await RowAction("查看主档");
        Check(Customers.DetailCustomerId==id,"从退群记录打开同一主档");
        Invoke(ReturnToGroup);await NextPaint();await GroupDesk.ContentReady;
        Check(eventFilter.SelectedIndex==2 && rows.Items.Count==1 && rows.SelectedItem is GroupDetail {EventId:"link-leave"},
            "从主档回到原退群事件");
        await RowAction("定位成员");
        Check(GroupDesk.Tab==0 && rows.Items.Count==1 && rows.SelectedItem is GroupDetail {Status:"已退群"} member &&
            member.CustomerId==id,"从事件定位名册并展示当前关系");
        var clear=(HyperlinkButton)GroupDesk.FindName("ClearMember");
        var peer=Microsoft.UI.Xaml.Automation.Peers.FrameworkElementAutomationPeer.CreatePeerForElement(clear);
        ((Microsoft.UI.Xaml.Automation.Provider.IInvokeProvider)peer.GetPattern(Microsoft.UI.Xaml.Automation.Peers.PatternInterface.Invoke)).Invoke();
        await NextPaint();await GroupDesk.ContentReady;
        Check(rows.Items.Count>1 && clear.Visibility==Microsoft.UI.Xaml.Visibility.Collapsed,"清除成员限定后恢复本群名单");
        await GroupDesk.OpenGroup(account,otherGroup,0);
        Check(rows.Items.Count==1 && rows.Items[0] is GroupDetail {Status:"在群"} other && other.CustomerId==id,
            "退出一个群不覆盖另一个群的在群状态");
        GroupDesk.SelectAccount("专用 B");await GroupDesk.ContentReady;
        Check(rows.Items.Count==0 && clear.Visibility==Microsoft.UI.Xaml.Visibility.Collapsed,"无群账号清空成员和操作");
        const string deviceGroup="123456789@g.us";
        var pin=new CrmStore.MemberScopePin(account,deviceGroup,"原生合成群");
        var skipped=new CrmStore.DeviceMember("101@lid","+12025550191");
        var fileable=new CrmStore.DeviceMember("102@lid","+12025550192");
        store.ReceiveTargetDirectory(account,pin.Title,deviceGroup,"原生专项");
        store.ChangeGroupExclusions(account,[skipped.Phone,fileable.Phone],true);
        store.ReceiveDeviceRoster(pin,deviceGroup,[skipped,fileable],at,true);
        store.ChangeGroupExclusions(account,[fileable.Phone],false);
        store.ReceiveDeviceMember(pin,deviceGroup,skipped,at.AddSeconds(1),"white","进群");
        await GroupDesk.OpenGroup(account,deviceGroup,0);
        async Task PressDevice(string label,string identity)
        {
            bool Match(Button b)=>Equals(b.Content,label) && b.IsLoaded && b.Visibility==Microsoft.UI.Xaml.Visibility.Visible &&
                b.DataContext is GroupDetail detail && detail.Identity==identity;
            await AwaitCenterState(()=>Under<Button>(rows).Any(Match),label);
            Invoke(Under<Button>(rows).First(Match));await NextPaint();await GroupDesk.ContentReady;
        }
        await PressDevice("进退记录",skipped.Identity);
        Check(GroupDesk.Tab==1 && rows.Items.Count==1 && ((GroupDetail)rows.Items[0]).Detail.Contains("跳过建档"),"白名单成员直接定位自己的进群记录");
        await PressDevice("定位成员",skipped.Identity);
        Check(GroupDesk.Tab==0 && rows.Items.Count==1 && ((GroupDetail)rows.Items[0]).Identity==skipped.Identity,"无客户档案也能从事件定位同一成员");
        await GroupDesk.OpenGroup(account,deviceGroup,0);
        await PressDevice("建立主档",fileable.Identity);
        await AwaitCenterState(()=>ReturnToGroup.Visibility==Microsoft.UI.Xaml.Visibility.Visible,"等待名册建档完成");
        int filed=int.Parse(store.Query("SELECT id FROM customer WHERE phone=$p0",fileable.Phone).Single()[0]);
        await AwaitCenterState(()=>Customers.DetailCustomerId==filed && ReturnToGroup.Visibility==Microsoft.UI.Xaml.Visibility.Visible,"名册建档后打开客户");
        Check(Customers.DetailCustomerId==filed,"从名册建档并打开对应客户");
        Invoke(ReturnToGroup);await NextPaint();await GroupDesk.ContentReady;
        Check(GroupDesk.Group==deviceGroup && rows.SelectedItem is GroupDetail filedRow && filedRow.CustomerId==filed,"新档案返回原群和成员");
        store.ReceiveDeviceMember(pin,deviceGroup,new("103@lid",phone),at.AddMinutes(2),"cross-ui","进群");
        string crossKey=store.Query("SELECT event_id FROM cross_join_notice WHERE account=$p0 AND group_id=$p1",account,deviceGroup).Single()[0];
        Check(OpenWindowsNotice(new Dictionary<string,string>{{"workspace",store.WorkspaceId},{"kind","cross-join"},{"account",account},{"group",deviceGroup},{"record",crossKey}}),"跨群提醒的通知链接被识别");
        await AwaitCenterState(()=>rows.SelectedItem is GroupDetail e && e.EventId==crossKey,"从提醒定位新群事件");
        Check(GroupDesk.Group==deviceGroup && rows.SelectedItem is GroupDetail overlap && overlap.CustomerId==id && overlap.Detail.Contains("跨群重复进群") && overlap.Detail.Contains("专项第二群"),"点击跨群提醒定位原客户、新群和已在群");
        File.WriteAllText(Path.Combine(docs,"group-links.json"),JsonSerializer.Serialize(results));
    }

    private async Task GroupControls(string docs)
    {
        var checks=new List<string>();var store=CrmStore.Current;
        void Check(bool ok,string name){if(!ok)throw new InvalidOperationException(name);checks.Add(name);}
        NavigateModule("群组监控");await GroupDesk.ContentReady;
        var path=Directory.CreateDirectory(Path.Combine(docs,"group")).FullName;
        const string a="专用 A",g="SG-01";
        var start=DateTimeOffset.UtcNow;var batch=Enumerable.Range(0,61).Select(i=>new CrmStore.GroupInput(a,g,"native-"+i,"进群",start,"+1202777"+i.ToString("D4"))).ToArray();
        store.ApplySyntheticBatch(batch);GroupDesk.Refresh();await GroupDesk.ContentReady;
        var rows=(ListView)GroupDesk.FindName("Rows");
        Check(rows.Items.Count==50,"成员名册首屏 50 行");
        Invoke((Button)GroupDesk.FindName("NextPage"));await NextPaint();await GroupDesk.ContentReady;
        Check(rows.Items.Count==13,"成员名册翻页至剩余 13 行");
        await CaptureCenter(Path.Combine(path,"成员名册.png"));
        var cfg=store.QueueSynthetic(new(a,g,"track-native","登记追踪",start,Message:"合成投票",Value:"周五群通知"));store.ProcessGroupEvent(cfg);
        store.RecordReceipt(a,g,"合成投票",1,"已读");
        GroupDesk.SelectTab(2);await GroupDesk.ContentReady;
        rows.SelectedItem=rows.Items.Cast<GroupDetail>().Single(x=>x.Key=="合成投票");
        Check(((GroupDetail)rows.SelectedItem).Detail.Contains("未知 61"),"逐人状态与登记分母显示正确");
        await CaptureCenter(Path.Combine(path,"指定阅读.png"));
        Invoke((Button)GroupDesk.FindName("TargetsButton"));await NextPaint();await GroupDesk.ContentReady;
        Check(rows.Items.Count==50,"目标名单分页");
        var filter=(ComboBox)GroupDesk.FindName("ReadFilter");filter.SelectedIndex=1;await GroupDesk.ContentReady;
        Check(rows.Items.Count==1 && ((GroupDetail)rows.Items[0]).CustomerId==1,"按已读筛选并关联客户");
        await CaptureCenter(Path.Combine(path,"目标名单.png"));
        Invoke((Button)GroupDesk.FindName("ReadBack"));await NextPaint();await GroupDesk.ContentReady;
        store.ApplySyntheticBatch([new CrmStore.GroupInput(a,g,"native-old","进群",start.AddDays(-40),"+12028888888","旧成员")]);
        GroupDesk.Refresh();await GroupDesk.ContentReady;
        GroupDesk.SelectTab(1);await GroupDesk.ContentReady;
        Check(rows.Items.Count==50 && rows.Items.Cast<GroupDetail>().Any(x=>x.Detail.Contains("新建主档")),"进退群首屏 50 条并显示建档结果");
        Invoke((Button)GroupDesk.FindName("NextPage"));await NextPaint();await GroupDesk.ContentReady;
        Check(rows.Items.Cast<GroupDetail>().Any(x=>x.Detail.Contains("+12028888888")),"全部时间翻页后包含历史进群");
        var search=(TextBox)GroupDesk.FindName("Search");
        search.Text="+12028888888";await GroupDesk.ContentReady;
        Check(rows.Items.Count==1 && ((GroupDetail)rows.Items[0]).Detail.Contains("+12028888888"),"搜索跨页命中历史事件并回到第一页");
        search.Text="";await GroupDesk.ContentReady;
        var time=(ComboBox)GroupDesk.FindName("TimeFilter");
        int allEvents=store.ReadGroupEvents(a,g,"","","",from:"",to:"",offset:0,limit:201).Length;
        int recentEvents=store.ReadGroupEvents(a,g,"","","",start.AddDays(-30).ToUniversalTime().ToString("O"),"",0,201).Length;
        time.SelectedIndex=3;await GroupDesk.ContentReady;
        Check(recentEvents<allEvents && rows.Items.Count==Math.Min(recentEvents,50) &&
            rows.Items.Cast<GroupDetail>().All(x=>!x.Detail.Contains("+12028888888")),"近 30 天在库内排除历史进群并回到第一页");
        Check(GroupWorkspace.ExportScope(a,g,"",0,"",0,"",3).Length==recentEvents,"导出遵循时间筛选");
        time.SelectedIndex=0;await GroupDesk.ContentReady;
        var old=store.Query("SELECT e.event_id,e.customer_id FROM member_event e JOIN customer c ON c.id=e.customer_id WHERE c.phone=$p0 AND e.account=$p1 AND e.group_id=$p2","+12028888888",a,g).Single();
        int jumpPage=store.GroupEventPage(a,g,old[0],int.Parse(old[1]),50);
        Check(jumpPage>0,"提醒事件在后续页并算出所在页");
        await GroupDesk.OpenNotice(new GroupNotice(a,g,old[0],int.Parse(old[1])));
        Check(rows.Items.Cast<GroupDetail>().Any(x=>x.EventId==old[0]),"跳页后事件出现在当前页");
        Check(rows.SelectedItem is GroupDetail jumped && jumped.EventId==old[0] && jumped.CustomerId==int.Parse(old[1]) &&
            GroupDesk.FindName("BackToNotices") is Microsoft.UI.Xaml.FrameworkElement back && back.Visibility==Microsoft.UI.Xaml.Visibility.Visible,
            "从提醒跳到事件所在页并定位");
        Check(GroupWorkspace.ExportScope(a,g,"",0,"",0,"",0).Length==allEvents,"导出按筛选覆盖整份进退群记录，不只当前页");
        var exportRows=GroupDesk.VisibleRows;
        var csv=GroupWorkspace.Csv(exportRows);
        Check(csv.StartsWith("记录,详情,状态,事件编号,成员,身份,主档编号\r\n",StringComparison.Ordinal),"导出表头");
        Check(csv.TrimEnd('\r','\n').Split("\r\n").Length==exportRows.Length+1,"导出行数与当前筛选一致");
        var csvFile=Path.Combine(path,"进退群.csv");await GroupWorkspace.WriteCsv(csvFile,csv);
        var bytes=await File.ReadAllBytesAsync(csvFile);
        Check(bytes.Length>3 && bytes[0]==0xEF && bytes[1]==0xBB && bytes[2]==0xBF && File.ReadAllText(csvFile).Contains("+12028888888"),"导出为带 BOM 的 UTF-8 CSV");
        store.ApplySyntheticBatch([new CrmStore.GroupInput(a,g,"native-ident","进群",start,Member:"未知来源身份")]);
        long errorSeq=store.QueueSynthetic(new(a,g,"native-error","异常事件",start));
        store.ProcessGroupEvent(errorSeq);
        GroupDesk.Refresh();await GroupDesk.ContentReady;
        var groups=(ListView)GroupDesk.FindName("Groups");
        var accountLabel=(TextBlock)GroupDesk.FindName("AccountLabel");
        Check(GroupDesk.FindName("Accounts")==null && accountLabel.Text==a,"群组监控只显示当前专用登录");
        var attention=groups.Items.Cast<GroupChoice>().First(x=>x.Id==g);
        int notices=int.Parse(store.Query("SELECT COUNT(*) FROM member_notice WHERE account=$p0 AND group_id=$p1 AND handled=0",a,g).Single()[0]);
        Check(attention.PendingNotices==notices && attention.PendingIdentities==1 && attention.Failures==1,"群列表待处理计数与库一致");
        Check(attention.AttentionVisibility==Microsoft.UI.Xaml.Visibility.Visible && attention.AttentionLabel==attention.Attention+" 待处理","群行显示待处理徽标");
        var confirmAll=(Button)GroupDesk.FindName("ConfirmAllNotices");
        var retryAll=(Button)GroupDesk.FindName("RetryAllFailures");
        Check(confirmAll.Visibility==Microsoft.UI.Xaml.Visibility.Visible && retryAll.Visibility==Microsoft.UI.Xaml.Visibility.Visible,"有待处理时显示批量操作");
        GroupDesk.SetAttentionOnly(true);await NextPaint();
        Check(groups.Items.Count>0 && groups.Items.Cast<GroupChoice>().All(x=>x.Attention>0),"只看待处理筛选群列表");
        GroupDesk.SetAttentionOnly(false);await NextPaint();
        var sortBox=(ComboBox)GroupDesk.FindName("GroupSort");
        Check(groups.Items.Cast<GroupChoice>().All(x=>x.Caption.Contains("最近活动")||x.Caption.Contains("暂无同步记录")),"群行显示最近活动");
        var byActivity=groups.Items.Cast<GroupChoice>().ToArray();
        Check(byActivity.Zip(byActivity.Skip(1)).All(p=>string.CompareOrdinal(p.First.Activity,p.Second.Activity)>=0),"默认按最近活动排序群列表");
        sortBox.SelectedIndex=2;await NextPaint();
        var byMembers=groups.Items.Cast<GroupChoice>().ToArray();
        Check(byMembers.Length>0 && byMembers.Zip(byMembers.Skip(1)).All(p=>p.First.Members>=p.Second.Members),"按人数排序群列表");
        sortBox.SelectedIndex=3;await NextPaint();
        var byAttention=groups.Items.Cast<GroupChoice>().ToArray();
        Check(byAttention.Length>0 && byAttention[0].Attention==byAttention.Max(x=>x.Attention),"按待处理排序群列表");
        Check(store.Preference("ws.group.sort/"+a,"")=="3","群组排序按账号保存");
        sortBox.SelectedIndex=1;await NextPaint();
        var byName=groups.Items.Cast<GroupChoice>().ToArray();
        Check(byName.SequenceEqual(byName.OrderBy(x=>x.Title,StringComparer.CurrentCulture)),"按群名排序群列表");
        sortBox.SelectedIndex=0;await NextPaint();
        Check(groups.Items.Cast<GroupChoice>().Count()==byActivity.Length,"切换排序不改变群数量");
        int confirmed=store.ConfirmNotices(a,g);
        Check(confirmed==notices,"批量确认提醒数量");
        GroupDesk.Refresh();await GroupDesk.ContentReady;
        attention=groups.Items.Cast<GroupChoice>().First(x=>x.Id==g);
        Check(attention.PendingNotices==0 && attention.Attention==2,"确认后待确认清零");
        Check(confirmAll.Visibility==Microsoft.UI.Xaml.Visibility.Collapsed,"无待确认时隐藏批量确认");
        var retry=store.RetryGroupFailures(a,g);
        Check(retry.Recovered==0 && retry.Failed==1,"异常事件重试后仍计入异常");
        GroupDesk.SelectTab(0);await GroupDesk.ContentReady;
        int rosterAll=store.ReadRoster(a,g,"",0,0,201,false).Length;
        int vipCount=store.ReadRoster(a,g,"",0,0,201,false,default,0,"",1).Length;
        int otherCount=store.ReadRoster(a,g,"",0,0,201,false,default,0,"",2).Length;
        var vipFilter=(ComboBox)GroupDesk.FindName("VipFilter");
        Check(vipFilter.Visibility==Microsoft.UI.Xaml.Visibility.Visible && vipCount+otherCount==rosterAll,"名册显示 VIP 筛选且覆盖全部成员");
        vipFilter.SelectedIndex=1;await GroupDesk.ContentReady;
        Check(rows.Items.Count==Math.Min(vipCount,50),"仅 VIP 过滤合成名册");
        vipFilter.SelectedIndex=2;await GroupDesk.ContentReady;
        Check(rows.Items.Count==Math.Min(otherCount,50),"非 VIP 保留其余成员");
        Check(store.Preference("ws.group.vip/"+a,"")=="2","VIP 筛选按账号保存");
        vipFilter.SelectedIndex=0;await GroupDesk.ContentReady;
        GroupDesk.SelectTab(1);await GroupDesk.ContentReady;
        bool rejected=false;
        try{new WsDeviceSession.GroupScope("single"," ","bad").Validate();}catch(InvalidDataException){rejected=true;}
        Check(rejected,"单群同步拒绝空群名与无效编号");
        new WsDeviceSession.GroupScope("single","同行群","120363000000000000@g.us").Validate();
        await CaptureCenter(Path.Combine(path,"进退群.png"));
        GroupDesk.SelectAccount("专用 B");await GroupDesk.ContentReady;
        Check(rows.Items.Count==0 && GroupDesk.Group=="","无群账号清空");
        var language=Under<Button>(GroupDesk).Single(x=>Equals(x.Content,"中 / EN"));
        Invoke(language);await NextPaint();
        Check(Equals(((Microsoft.UI.Xaml.Controls.Primitives.ToggleButton)GroupDesk.FindName("Roster")).Content,"Member roster") &&
            Microsoft.UI.Xaml.Automation.AutomationProperties.GetName((TextBox)GroupDesk.FindName("Search"))=="Search name, number or record","英文群页签与 UIA 搜索语义");
        Invoke(language);await NextPaint();
        Check(Equals(((Microsoft.UI.Xaml.Controls.Primitives.ToggleButton)GroupDesk.FindName("Roster")).Content,"成员名册"),"切回中文群组资源");
        GroupDesk.SelectAccount("专用 A");await GroupDesk.ContentReady;
        await GroupDesk.OpenGroup(a,g,1);
        var memberSearch=(TextBox)GroupDesk.FindName("Search");
        memberSearch.Text="native-000";
        await GroupDesk.ContentReady;
        GroupDesk.SelectAccount("专用 B");await GroupDesk.ContentReady;
        GroupDesk.SelectAccount("专用 A");await GroupDesk.ContentReady;
        Check(GroupDesk.Group==g && GroupDesk.Tab==1,"切换账号后恢复原群与页面");
        Check(((TextBox)GroupDesk.FindName("Search")).Text=="native-000","切换账号后恢复成员筛选");
        File.WriteAllText(Path.Combine(docs,"p16-native.json"),JsonSerializer.Serialize(checks));
    }
}
