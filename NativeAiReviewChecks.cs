using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace WSNexus;

public sealed partial class AppShell
{
    private async Task CheckAiReview(string docs)
    {
        const string a="普通 A",b="普通 B",phone="+12025550168",aText="城市：旧金山；职业：摄影师",bText="城市：苏州";
        var store=CrmStore.Current;
        store.AddCustomer(phone,"专项合成客户");
        var now=DateTimeOffset.UtcNow;
        store.ReceiveMessages([new(a,"shared",phone,aText,"收件",now),new(a,"reply",phone,"已收到","发件",now.AddSeconds(1)),
            new(b,"shared",phone,bText,"收件",now)]);
        string Message(string account)=>store.Query("SELECT id FROM message WHERE account=$p0 AND phone=$p1 AND source_id='shared'",account,phone).Single()[0];
        string messageA=Message(a),messageB=Message(b);
        int owner=int.Parse(store.Query("SELECT id FROM customer WHERE phone=$p0",phone).Single()[0]);
        store.SaveOutput(long.Parse(messageB),"翻译","简体中文","","B 账号合成译文");
        T UI<T>(string name) where T:FrameworkElement=>(T)Operations.FindName(name);
        var rows=UI<ListView>("Items");
        var commands=UI<CommandBar>("Commands");
        var checks=new List<string>();
        void Check(bool pass,string label){if(!pass)throw new InvalidOperationException(label);checks.Add(label);}
        AppBarButton Command(string label)=>commands.PrimaryCommands.OfType<AppBarButton>().Single(x=>x.Label==label);
        async Task Press(string label){Invoke(Command(label));await NextPaint();await AwaitCenterState(()=>!Operations.IsWorking,label);await Operations.InsightsReady;}
        string Text(string name)=>UI<TextBlock>(name).Text;
        string key()=>((ActivityItem)rows.SelectedItem).Key;
        async Task Filter(string account,string field,bool cancel=false){
            Invoke(Command("筛选建议"));
            ContentDialog? Dialog()=>VisualTreeHelper.GetOpenPopupsForXamlRoot(XamlRoot).SelectMany(p=>Under<ContentDialog>(p.Child))
                .FirstOrDefault(d=>Equals(d.Title,"筛选补档建议") && Under<Button>(d).Any(btn=>btn.IsLoaded && Equals(btn.Content,d.PrimaryButtonText)));
            await AwaitCenterState(()=>Dialog()!=null,"筛选面板");
            var d=Dialog()!;
            foreach(var box in Under<ComboBox>(d)){
                var value=Equals(box.Header,"来源账号")?account:field;
                box.SelectedIndex=Enumerable.Range(0,box.Items.Count).Single(i=>Equals(box.Items[i],value));
            }
            Invoke(Under<Button>(d).Single(btn=>Equals(btn.Content,cancel?d.CloseButtonText:d.PrimaryButtonText)));
            await NextPaint();await AwaitCenterState(()=>!Operations.IsWorking,"筛选生效");await Operations.InsightsReady;
        }
        ActivityItem Row(string id)=>rows.Items.OfType<ActivityItem>().Single(r=>r.ReviewSource?.MessageId==id);
        NavigateModule("AI 与翻译");
        Invoke(Under<Button>(UI<StackPanel>("ContextActions")).Single(x=>Equals(x.Content,"建议审核")));
        await AwaitCenterState(()=>Operations.ActiveTab=="待审核","从 AI 中心打开审核");
        await Filter(a,"城市");rows.SelectedItem=Row(messageA);await Operations.InsightsReady;
        string selected=key();
        Check(rows.Items.OfType<ActivityItem>().All(r=>r.Title.StartsWith("城市") && r.Detail.StartsWith(a)) && Text("SourceText")==aText,"按来源账号与补档字段筛选，选中建议显示准确原文");
        Check(Text("ChatMetrics").Contains("收件 1 · 发件 1") && Text("ResultText").Contains("待翻译"),"同号码和来源编号在两个账号下的分析与译文互不串用");
        await Press("翻译");
        Check(Text("ResultText").Contains("演示译文") && Equals(UI<Button>("CopyTranslation").Tag,aText) && store.Query("SELECT answer FROM model_output WHERE message_id=$p0 AND action='翻译'",messageB).Single()[0]=="B 账号合成译文","在审核页通过工作台翻译服务生成译文，复制内容与来源相符");
        await CaptureCenter(Path.Combine(docs,"AI与翻译.png"));
        await Press("查看来源私聊");
        Check(Operations.ActiveTab=="私聊记录" && key()==messageA && Text("SourceText")==aText && Equals(UI<ComboBox>("AccountPicker").SelectedItem,a),"从建议精确打开原账号、号码及原消息");
        await Press("返回补档审核");
        Check(Operations.ActiveTab=="待审核" && key()==selected && Text("Summary").Contains(a) && Text("Summary").Contains("城市"),"从私聊返回保留两个筛选和原建议");
        await Filter(b,"职业",true);
        Check(key()==selected && Text("SourceText")==aText,"取消筛选保留原选择");
        await Press("采纳并补档");
        Check(store.FindCustomer(owner)!.City=="旧金山" && store.ReviewEvidence(true,b,phone).Single()[2]=="苏州" && rows.Items.OfType<ActivityItem>().All(r=>r.Key!=selected),"采纳仅更新选中建议与对应主档，另一账号保持待审");
        await Press("查看刚补档的主档");
        Check(Customers.DetailCustomerId==owner && ReturnToGroup.Visibility==Visibility.Visible,"采纳后直接定位刚写入的客户主档");
        Invoke(ReturnToGroup);await NextPaint();await Operations.InsightsReady;
        Check(Operations.ActiveTab=="待审核" && Text("Summary").Contains(a) && Text("Summary").Contains("城市") && rows.Items.OfType<ActivityItem>().All(r=>r.Key!=selected),"档案返回恢复原筛选并刷新待审核队列");
        OpenCenterPage(CenterPage.Find("AI 智能中心","审核历史"));
        rows.SelectedItem=Row(messageA);await Operations.InsightsReady;
        await Press("打开客户主档");Invoke(ReturnToGroup);await NextPaint();await Operations.InsightsReady;
        Check(Operations.ActiveTab=="审核历史" && key()==selected && Text("ResultText").Contains(aText),"历史记录可往返主档并恢复同一条建议和译文");
        OpenCenterPage(CenterPage.Find("AI 智能中心","待审核"));await Filter(b,"城市");rows.SelectedItem=Row(messageB);await Operations.InsightsReady;
        Check(Text("SourceText")==bText && Text("ChatMetrics").Contains("收件 1 · 发件 0") && Equals(UI<Button>("CopyTranslation").Tag,"B 账号合成译文"),"切换账号后原文、译文与聊天统计都切换到 B");
        await Press("查看来源私聊");Operations.SelectDemoSlot("A");await Operations.InsightsReady;
        Check(!commands.PrimaryCommands.OfType<AppBarButton>().Any(x=>x.Label=="返回补档审核"),"主动切换账号后移除旧账号的返回入口");
        store.SetAccountEnabled(a,false);
        OpenCenterPage(CenterPage.Find("AI 智能中心","审核历史"));await Press("清除筛选");
        rows.SelectedItem=rows.Items.OfType<ActivityItem>().Single(r=>r.Key==selected);
        Check(Text("SourceText")=="来源消息当前不可用" && Text("ResultText")=="" && UI<StackPanel>("ChatInsights").Visibility==Visibility.Collapsed && UI<Button>("CopyTranslation").Tag==null,"停用来源账号后历史条目不展示正文、译文或旧分析");
        File.WriteAllText(Path.Combine(docs,"ai-review.json"),JsonSerializer.Serialize(checks));
    }
}
