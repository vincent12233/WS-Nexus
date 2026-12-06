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
