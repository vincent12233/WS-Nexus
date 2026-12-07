using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel.DataTransfer;

namespace WSNexus;

public sealed partial class OperationsPage
{
    private DirectoryScope? selectedSegment;
    private CancellationTokenSource? assistantRequest;

    private void SegmentRows(List<ActivityItem> rows)
    {
        var input=new DirectoryScope(tab,null).Input;
        foreach(var row in Store.Query($"SELECT bucket,COUNT(*) FROM ({input}) GROUP BY bucket ORDER BY COUNT(*) DESC,bucket"))
            rows.Add(new(row[0],row[0],row[1]+" 位客户"));
        if(rows.Count>0)ActionButton("查看名单",Symbol.People,()=>Done(()=>selectedSegment=new(tab,Selected().Key)));
        Summary.Text=tab=="身份标签"?"同一客户可同时进入 VIP 和热聊分组":"按"+tab+"汇总客户";
    }

    private sealed record RecentAnswer(string Question,string Answer);
    private readonly System.Collections.ObjectModel.ObservableCollection<RecentAnswer> recentAnswers=new();
    private void ShowAnswer(string text)
    {
        AssistantAnswer.Text=text;
        AnswerCard.Visibility=string.IsNullOrWhiteSpace(text)?Visibility.Collapsed:Visibility.Visible;
    }
    private void RecallAnswer(object sender,SelectionChangedEventArgs args){
        if(AssistantRecent.SelectedItem is not RecentAnswer r)return;
        assistantRequest?.Cancel();AssistantQuestion.Text=r.Question;ShowAnswer(r.Answer);CopyAnswer.IsEnabled=true;
    }
    private void PresetQuestion(object sender,RoutedEventArgs e)
    {
        AssistantQuestion.Text=((Button)sender).Content.ToString();
        AnswerQuestion(sender,e);
    }

    private async void AnswerQuestion(object sender,RoutedEventArgs e)
    {
        string question=AssistantQuestion.Text.Trim();
        if(question.Length==0){AssistantQuestion.Focus(FocusState.Programmatic);return;}
        assistantRequest?.Cancel();
        using var request=new CancellationTokenSource();
        assistantRequest=request;AskAssistant.IsEnabled=CopyAnswer.IsEnabled=false;ShowAnswer("正在读取工作区数据…");
        try
        {
            string day=TodayKey;
            var counts=Store.Query("""
                SELECT (SELECT COUNT(*) FROM reporting_customer),
                    (SELECT COUNT(*) FROM task t JOIN reporting_customer c ON c.id=t.customer_id WHERE t.done=0 AND t.due<$p0),
                    (SELECT COUNT(*) FROM task t JOIN reporting_customer c ON c.id=t.customer_id WHERE t.done=0 AND t.due=$p0),
                    (SELECT COUNT(*) FROM entry e JOIN reporting_customer c ON c.id=e.customer_id WHERE e.day=$p0)
                """,day)[0];
            var types=Store.Query("SELECT kind,COUNT(*) FROM entry e JOIN reporting_customer c ON c.id=e.customer_id WHERE day=$p0 GROUP BY kind ORDER BY kind",day);
            string ledger=types.Length==0?"当天暂无业务登记。":string.Join("、",types.Select(r=>LedgerCatalog.Name((Section)int.Parse(r[0]))+" "+r[1]+" 笔"))+"。";
            string tasks=$"逾期 {counts[1]} 项，今天到期 {counts[2]} 项。";
            string brief=$"{day}　工作区简报\n可见客户 {counts[0]} 位，今日登记 {counts[3]} 笔。\n跟进：{tasks}\n业务：{ledger}";
            string model=Store.Preference("model","");
            string answer;
            if(CloudModel.Configured(Store,"assistant") is {} cloud)
            {
                string payload=brief+"\n\n用户问题："+question;
                if(!await WorkspaceForms.Form(this,"发送到 "+cloud.Caption,"确认发送",()=>{},
                    new TextBlock{Text=$"下列问题和汇总将发送至 {cloud.Provider.Name}，可能产生 API 费用。",TextWrapping=TextWrapping.Wrap},
                    new TextBlock{Text=payload,TextWrapping=TextWrapping.Wrap,IsTextSelectionEnabled=true}))
                {ShowAnswer("已取消发送。");return;}
                request.Token.ThrowIfCancellationRequested();
                answer=await cloud.Complete(CloudModel.OperationsPrompt,payload,request.Token);
            }
            else if(model.Length>0)
                answer=await LocalModel.Run(model,"运营问答","工作区汇总：\n"+brief+"\n用户问题：\n"+question,"",request.Token);
            else if(question.Contains("跟进")||question.Contains("优先"))
                answer=tasks+(counts[1]!="0"?" 优先处理逾期任务。":"")+" 可在跟进任务的已到期列表查看事项。";
            else if(question.Contains("业务")||question.Contains("登记"))
                answer=day+"　业务分布\n"+ledger;
            else if(question.Contains("简报")||question.Contains("今天")||question.Contains("客户"))answer=brief;
            else answer="内置查询支持今日简报、跟进优先级和业务分布。自由问答可在系统设置的 AI 模型中配置已安装的本机模型。";
            if(!request.IsCancellationRequested && module=="GPT 助手"){ShowAnswer(answer);CopyAnswer.IsEnabled=answer.Length>0;
                AssistantRecent.ItemsSource=recentAnswers;AssistantRecent.SelectedIndex=-1;
                recentAnswers.Insert(0,new(question,answer));if(recentAnswers.Count>20)recentAnswers.RemoveAt(recentAnswers.Count-1);
                AssistantRecent.Visibility=Visibility.Visible;}
        }
        catch(OperationCanceledException){if(ReferenceEquals(assistantRequest,request))ShowAnswer("请求已取消。");}
        catch(Exception ex){if(!request.IsCancellationRequested)ShowAnswer(ex.GetBaseException().Message);}
        finally{if(ReferenceEquals(assistantRequest,request)){assistantRequest=null;AskAssistant.IsEnabled=true;}}
    }
    private async void SelectOperationsModel(object sender,RoutedEventArgs e){
        if(await ModelProviderDialog.Show(this,Store,"assistant"))AssistantEngine.Text=AssistantCaption();
    }
    private string AssistantCaption()=>CloudModel.Configured(Store,"assistant")?.Caption??
        (Store.Preference("model","") is {Length:>0} model?"本机模型 · "+model:"工作区数据查询");
    private void CopyAssistantAnswer(object sender,RoutedEventArgs e)
    {
        var data=new DataPackage();data.SetText(AssistantAnswer.Text);Clipboard.SetContent(data);Notify("答复已复制。");
    }
}
