using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace WSNexus;

public sealed partial class PrivateDesk
{
    private sealed record ProfileSuggestion(long Id,string Field,string Value,string Question,string Answer)
    {
        public string Label=>Field+" · "+Value;
    }
    private async void ReviewProfileSuggestions(object sender,RoutedEventArgs args){
        if(current is not {} thread || !Reviewing(thread))return;
        try{await ShowProfileSuggestions(thread);}
        catch(Exception ex){if(Reviewing(thread))Error(ex.GetBaseException().Message);}
    }
    private bool Reviewing(CrmStore.DeskThread thread)=>active && !IsGroupLane && Account==thread.Account &&
        current?.Account==thread.Account && current.Phone==thread.Phone && assistantNames.ContainsKey(thread.Account);

    private System.Threading.CancellationTokenSource? dialogueCancel;
    private string dialogueKey="";

    // Opening a conversation or receiving a new reply schedules one analysis of the new tail; no click required.
    private void QueueDialogueAnalysis(CrmStore.DeskThread thread)
    {
        if(!active || IsGroupLane || !Showing(thread))return;
        var store=CrmStore.Current;
        if(store.Preference("model","").Length==0){DialogueState.Text="在系统管理配置本机模型后，会自动分析此会话。";return;}
        long through=store.DialoguePendingThrough(thread.Account,thread.Phone);
        if(through<=store.DialogueAnalyzedThrough(thread.Account,thread.Phone))return;
        string key=thread.Account+"|"+thread.Phone+"|"+through;
        if(key==dialogueKey)return;
        dialogueKey=key;
        dialogueCancel?.Cancel();
        var cancel=new System.Threading.CancellationTokenSource();
        dialogueCancel=cancel;
        _=AnalyzeDialogueAutomatically(thread,through,key,cancel);
    }
    private async Task AnalyzeDialogueAutomatically(CrmStore.DeskThread thread,long through,string key,System.Threading.CancellationTokenSource cancel)
    {
        try{
            await Task.Delay(1500,cancel.Token);
            var store=CrmStore.Current;
            string model=store.Preference("model","");
            if(model.Length==0 || cancel.IsCancellationRequested || !Showing(thread))return;
            DialogueState.Text="正在自动分析此会话…";
            string prompt=await Task.Run(()=>store.DialoguePrompt(thread.Account,thread.Phone),cancel.Token);
            if(cancel.IsCancellationRequested || !Showing(thread))return;
            string result=await new WorkspaceLanguageService(model).Assist("对话补档",prompt,cancel.Token);
            if(cancel.IsCancellationRequested || !Showing(thread))return;
            int n=await Task.Run(()=>store.AddDialogueSuggestions(thread.Account,thread.Phone,result),cancel.Token);
            // Only the tail that entered the prompt is marked; a reply arriving meanwhile triggers its own pass.
            await Task.Run(()=>store.MarkDialogueAnalyzed(thread.Account,thread.Phone,through),cancel.Token);
            if(!Showing(thread))return;
            DialogueState.Text=n>0?$"已自动生成 {n} 条待审核补档建议。":"";
        }
        catch(OperationCanceledException){}
        catch(Exception){
            // Release the dedupe key so reopening the conversation or the next message retries this tail.
            // Only when no newer pass has claimed the key meanwhile, so a reply arriving during the failure
            // keeps its own analysis instead of being repeated.
            if(dialogueKey==key)dialogueKey="";
            if(Showing(thread))DialogueState.Text="本次自动补档未完成，重新打开会话或收到新消息时会再试。";
        }
    }

    // The whole conversation goes to the configured model; only the customer's own answers become suggestions.
    private async void AnalyzeChatDialogue(object sender,RoutedEventArgs args)
    {
        if(current is not {} thread || !Reviewing(thread))return;
        var store=CrmStore.Current;
        string model=store.Preference("model","");
        if(model.Length==0){Error("请先在系统管理配置本机模型，再分析此会话的对话。");return;}
        var button=(Button)sender;
        if(!button.IsEnabled)return;
        button.IsEnabled=false;
        try{
            dialogueCancel?.Cancel();
            long through=store.DialoguePendingThrough(thread.Account,thread.Phone);
            string prompt=await Task.Run(()=>store.DialoguePrompt(thread.Account,thread.Phone));
            if(!Reviewing(thread))return;
            if(prompt.Length==0)throw new InvalidOperationException("此会话还没有可分析的本地文字。");
            Feedback.Severity=InfoBarSeverity.Informational;Feedback.Message="正在分析此会话的对话…";Feedback.ShowBriefly();
            using var cancel=new System.Threading.CancellationTokenSource(TimeSpan.FromMinutes(2));
            string result=await ((IAssistantService)new WorkspaceLanguageService(model)).Assist("对话补档",prompt,cancel.Token);
            if(!Reviewing(thread))return;
            int n=await Task.Run(()=>store.AddDialogueSuggestions(thread.Account,thread.Phone,result));
            await Task.Run(()=>store.MarkDialogueAnalyzed(thread.Account,thread.Phone,through));
            if(n>0){
                Feedback.Severity=InfoBarSeverity.Success;Feedback.Message=$"已生成 {n} 条待审核补档建议。";Feedback.ShowBriefly();
                await ShowProfileSuggestions(thread);
            }else{
                Feedback.Severity=InfoBarSeverity.Informational;Feedback.Message="此会话没有识别到客户明确回答的资料。";Feedback.ShowBriefly();
            }
        }
        catch(Exception ex){if(Reviewing(thread))Error(ex.GetBaseException().Message);}
        finally{button.IsEnabled=true;}
    }

    private async Task ShowProfileSuggestions(CrmStore.DeskThread thread){
        var store=CrmStore.Current;
        var rows=await Task.Run(()=>store.ReviewEvidence(true,thread.Account,thread.Phone)
            .Where(r=>r[8].Length>0).Select(r=>new ProfileSuggestion(long.Parse(r[0]),r[1],r[2],r[9],r[6])).ToArray());
        if(!Reviewing(thread))return;
        if(rows.Length==0){await WorkspaceForms.Notice(this,"当前账号与这位客户的私聊暂无待审核建议。");return;}
        string number=thread.Phone,owner=thread.Account;
        var picker=new ComboBox{Header="待审核字段",ItemsSource=rows,DisplayMemberPath="Label",HorizontalAlignment=HorizontalAlignment.Stretch};
        var context=new TextBlock{Text=PrivateRole+" · "+Assistant(owner)+"   /   "+number,IsTextSelectionEnabled=true};
        var evidence=new TextBlock{IsTextSelectionEnabled=true,TextWrapping=TextWrapping.Wrap};
        var value=new TextBox{Header="采纳值",MaxLength=60};
        var feedback=new TextBlock{TextWrapping=TextWrapping.Wrap};
        var panel=new StackPanel{Spacing=8};panel.Children.Add(context);panel.Children.Add(picker);
        panel.Children.Add(new ScrollViewer{MaxHeight=200,Content=evidence});panel.Children.Add(value);panel.Children.Add(feedback);
        picker.SelectionChanged+=(_,_)=>{
            if(picker.SelectedItem is not ProfileSuggestion row)return;
            evidence.Text=(row.Question.Length>0?"本账号提问："+row.Question+"\n":"")+"客户原文："+row.Answer;
            value.Text=row.Value;feedback.Text="";
        };
        picker.SelectedIndex=0;
        var exists=store.ConversationProfile(owner,number)!=null;
        var dialog=new ContentDialog{Title="审核此会话的补档建议",XamlRoot=XamlRoot,RequestedTheme=ActualTheme,Content=panel,
            PrimaryButtonText=exists?"采纳并补档":"先建立客户档案",SecondaryButtonText="拒绝建议",CloseButtonText="关闭",
            DefaultButton=ContentDialogButton.Close};
        bool create=false,saved=false;
        void Apply(bool accept,ContentDialogButtonClickEventArgs e){
            try{
                if(!Reviewing(thread) || picker.SelectedItem is not ProfileSuggestion row)throw new InvalidOperationException("会话已变更，请重新打开。");
                if(accept && !exists){create=true;return;}
                store.Review(row.Id,accept,accept?value.Text:null,owner,number);saved=true;
            }catch(Exception ex){e.Cancel=true;feedback.Text=ex.GetBaseException().Message;}
        }
        dialog.PrimaryButtonClick+=(_,e)=>Apply(true,e);
        dialog.SecondaryButtonClick+=(_,e)=>Apply(false,e);
        await dialog.ShowAsync();
        if(!Reviewing(thread))return;
        if(create){
            if(await WorkspaceForms.NewCustomer(this,number,()=>{
                if(!Reviewing(thread))throw new InvalidOperationException("当前会话已改变。");
            })!=null && Reviewing(thread)){RefreshProfile();await ShowProfileSuggestions(thread);}
        }else if(saved){
            RefreshProfile();Feedback.Severity=InfoBarSeverity.Success;Feedback.Message="已处理此会话的补档建议。";Feedback.ShowBriefly();
        }
    }
}
