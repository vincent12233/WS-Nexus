using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Text.Json;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace WSNexus;

public sealed partial class AppShell
{
    private async Task CheckPrivateRoles(string docs){
        if(CrmQaWorkspace.Root==null)throw new InvalidOperationException("需要隔离工作区");
        var checks=new List<string>();
        void Check(bool ok,string label){if(!ok)throw new InvalidOperationException(label);checks.Add(label);}
        var db=CrmStore.Current;
        const string phone="+12025550121",helper="普通 A";
        var third=db.SaveAssistantName(null,"验收协作人员",true);
        var owner=db.AddCustomer(phone,"合成客户");
        long now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        foreach(var account in new[]{helper,third}){
            db.AllowPrivatePeer(account,phone);db.AcceptPrivateText(account,phone,"same","合成消息 "+account,false,now,true);
        }
        Check(db.PrivateThreads(true).Single().Account==third && db.PrivateThreads(false).Single().Account==helper,"相同联系人和消息号按账号分区");
        NavigateModule("消息工作台");
        var desk=Operations.MessageInbox;var lanes=(ListBox)desk.FindName("InboxMode");var threads=(ListView)desk.FindName("Threads");
        lanes.SelectedIndex=3;
        Check(threads.Items.OfType<CrmStore.DeskThread>().Single().Account==third,"三方收件箱只显示三方会话");
        var accountPicker=(ComboBox)desk.FindName("Accounts");
        Check(accountPicker.Items.OfType<CrmStore.AssistantAccount>().All(a=>a.ThirdParty),"三方账号选择器隔离");
        desk.OpenPeer(helper,phone);
        Check(lanes.SelectedIndex==0 && (threads.SelectedItem as CrmStore.DeskThread)?.Account==helper,"打开助理通知目标切换至助理会话");
        desk.OpenPeer(third,phone);
        Check(lanes.SelectedIndex==3 && (threads.SelectedItem as CrmStore.DeskThread)?.Account==third,"打开三方通知目标切换至对应账号");
        db.AddThirdFollowUp(owner,third,"协作回访已完成");
        bool rejected=false;try{db.AddThirdFollowUp(owner,helper,"错账号");}catch(ArgumentException){rejected=true;}
        Check(rejected,"普通助理不能作为三方跟进记录人");
        NavigateModule("客户运营中心");Customers.OpenMaster(owner);
        ((ComboBox)Customers.FindName("RecordArea")).SelectedIndex=6;await Customers.RecordsReady;
        var body=(StackPanel)Customers.FindName("RecordItems");
        var texts=Under<TextBlock>(body).Select(t=>t.Text).ToArray();
        Check(texts.Any(t=>t.Contains("协作回访已完成")) && texts.Any(t=>t.Contains("合成消息 "+third)) && !texts.Any(t=>t.Contains("合成消息 "+helper)),"客户档案只汇集该客户的三方消息和人工跟进");
        Invoke(Under<Button>(body).First(b=>Equals(b.Content,"打开三方私聊")));
        await AwaitCenterState(()=>desk.IsLoaded && lanes.SelectedIndex==3 && (threads.SelectedItem as CrmStore.DeskThread)?.Account==third,"从档案打开原会话");
        var list=db.SaveCustomerList(null,"合成分类");db.SetListMember(list,owner,true);
        OpenCenterPage(CenterPage.Find("分类视图","自定义名单"));
        Check(((ListView)Operations.FindName("Items")).Items.OfType<ActivityItem>().Any(i=>i.Key=="合成分类"),"分类视图显示已维护的自定义名单");
        NavigateModule("GPT 运营助手");
        await AwaitCenterState(()=>Under<Button>(Operations).Any(b=>Equals(b.Content,"今日简报")),"显示运营助手原生问答面板");
        Invoke(Under<Button>(Operations).First(b=>Equals(b.Content,"今日简报")));
        var recent=(ComboBox)Operations.FindName("AssistantRecent");
        await AwaitCenterState(()=>recent.Items.Count==1,"生成工作区简报");
        recent.SelectedIndex=0;
        Check(((TextBlock)Operations.FindName("AssistantAnswer")).Text.Contains("可见客户 1 位"),"运营助手可回看基于实际汇总的本次问答");
        var row=new CrmStore.RegistryNumber("+12025550122","合成设备","D-1","协作","本机");
        db.SaveRegistry([row]);
        bool duplicate=false;try{db.SaveRegistry([row with {Phone="+12025550123"},row]);}catch(ArgumentException){duplicate=true;}
        Check(duplicate && db.RegistryRows("",0,50).Length==1,"批量登记遇重复时整体回滚");
        NavigateModule("手机号登记");
        var panel=(PhoneRegistry)Operations.FindName("RegistryPanel");
        var numbers=(ListView)panel.FindName("Numbers");
        await AwaitCenterState(()=>panel.Visibility==Visibility.Visible && numbers.Items.Count==1,"原生手机号码台账");
        var updated=row with {Role="新角色"};db.SaveRegistry([updated],row);
        Check(db.RegistryRows("新角色",0,50).Single()==updated,"编辑和筛选号码登记");
        var imported=updated with {Device="新设备"};db.SaveRegistry([imported],expected:[updated]);
        bool stale=false;try{db.SaveRegistry([row],expected:[updated]);}catch(InvalidOperationException){stale=true;}
        Check(stale && db.RegistryRows("",0,50).Single()==imported,"导入更新校验预览原值，过期确认保留最新号码资料");
        db.DeleteRegistry(imported);
        Check(db.RegistryRows("",0,50).Length==0 && db.Query("SELECT count(*) FROM customer")[0][0]=="1","删除号码登记独立于客户档案");
        File.WriteAllText(Path.Combine(docs,"private-roles.json"),JsonSerializer.Serialize(checks));
    }
}
