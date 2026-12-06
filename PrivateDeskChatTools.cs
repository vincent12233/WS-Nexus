using System;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace WSNexus;

public sealed partial class PrivateDesk
{
    private string? toolsAccount;
    private bool draftBlocked,loadingTools;
    private CancellationTokenSource? translationRequest;

    private void UpdateChatTools()
    {
        if(toolsAccount!=Account){
            toolsAccount=Account;
            loadingTools=true;
            try{BlockChinese.IsOn=Account.Length>0 && CrmStore.Current.BlocksChinese(Account);}
            finally{loadingTools=false;}
        }
        BlockChinese.IsEnabled=Account.Length>0;
        draftBlocked=BlockChinese.IsOn && CrmStore.ContainsHan(Draft.Text);
        TranslateDraft.Content=translationRequest!=null?"翻译中…":"翻译草稿";
        TranslateDraft.IsEnabled=current!=null && translationRequest==null && !string.IsNullOrWhiteSpace(Draft.Text);
        bool restorable=draftTranslation is {} t && current?.Account==t.Account && current.Phone==t.Phone && Draft.Text==t.Translated;
        DraftTranslated.Visibility=restorable?Visibility.Visible:Visibility.Collapsed;
        if(restorable)DraftTranslatedLabel.Text="草稿已译为"+draftTranslation!.Value.Language+"，翻译前的原文已保留";
    }

    // The original wording is kept until the translated draft is edited or sent.
    private (string Account,string Phone,string Original,string Translated,string Language)? draftTranslation;
    private void RestoreDraftClick(object sender,RoutedEventArgs args)
    {
        if(draftTranslation is not {} t || current?.Account!=t.Account || current.Phone!=t.Phone || Draft.Text!=t.Translated)return;
        draftTranslation=null;
        Draft.Text=t.Original;Draft.SelectionStart=t.Original.Length;
        Draft.Focus(FocusState.Programmatic);
    }

    private void BlockChineseChanged(object sender,RoutedEventArgs args)
    {
        if(!active || loadingTools || Account.Length==0)return;
        try{CrmStore.Current.SavePreference("chat.blockHan/"+Account,BlockChinese.IsOn?"1":"0");}
        catch(Exception){toolsAccount=null;Error("中文发送设置未能保存。");}
        RenderControls();
    }

    private void PinThread(object sender,RoutedEventArgs args)
    {
        if(!active || sender is not Button {DataContext:CrmStore.DeskThread row})return;
        try{
            CrmStore.Current.SetChatPin(row.Account,row.Phone,null,!row.Pinned);
            RefreshThreads(current==null?null:(current.Account,current.Phone),false);
        }catch(Exception ex){Error(ex.Message);}
    }

    private void PinBubble(object sender,RoutedEventArgs args)
    {
        if(!active || sender is not Button {DataContext:Bubble b} || current?.Account!=b.Account || current.Phone!=b.Phone)return;
        try{CrmStore.Current.SetChatPin(b.Account,b.Phone,b.Key,!b.Pinned);RenderTimeline();}
        catch(Exception ex){Error(ex.Message);}
    }
    private void ChangePinsView(object sender,RoutedEventArgs args){limit=80;RenderTimeline();}

    private void StopChatTranslation()
    {
        translationRequest?.Cancel();
        translationRequest=null;
    }

    private async void ChooseTranslationProvider(object sender,RoutedEventArgs args)=>await ModelProviderDialog.Show(this,CrmStore.Current,"translation");

    private async void TranslationSettings(object sender,RoutedEventArgs args)
    {
        if(!active || Account.Length==0)return;
        var owner=Account;
        var store=CrmStore.Current;
        var incoming=new TextBox{Header="查看消息时译为",Text=store.Preference("chat.translate.in/"+owner,"简体中文"),MaxLength=48};
        var outgoing=new TextBox{Header="发送草稿译为",Text=store.Preference("chat.translate.out/"+owner,"英语"),MaxLength=48};
        var model=new TextBox{Header="本机 Ollama 翻译模型（工作区共用）",Text=store.Preference("translator",store.Preference("model","")),MaxLength=128};
        var status=new TextBlock{Text="正在读取本机模型…",TextWrapping=TextWrapping.Wrap};
        using var lifetime=new CancellationTokenSource();
        async Task Discover(){
            try{
                var models=await LocalModel.InstalledTranslationModels(lifetime.Token);
                if(lifetime.IsCancellationRequested)return;
                status.Text=models.Length==0?"本机尚未安装翻译模型。":"已安装："+string.Join("、",models);
                if(model.Text.Length==0 && models.Length==1)model.Text=models[0];
            }catch(Exception){if(!lifetime.IsCancellationRequested)status.Text="未连接到本机 Ollama（127.0.0.1:11434）。启动服务并安装模型后可使用翻译。";}
        }
        var cloud=CloudModel.Configured(store,"translation");
        if(cloud!=null){model.Visibility=Visibility.Collapsed;status.Text="翻译服务 · "+cloud.Caption;}
        var discovery=cloud==null?Discover():Task.CompletedTask;
        try{
            await WorkspaceForms.Form(this,"聊天翻译 · "+Assistant(owner),"保存",()=>{
                if(!active || Account!=owner)throw new InvalidOperationException("当前助理已改变。");
                store.SaveChatLanguages(owner,incoming.Text,outgoing.Text,model.Text);
            },incoming,outgoing,model,status);
        }finally{lifetime.Cancel();await discovery;}
    }

    private async void TranslateComposer(object sender,RoutedEventArgs args)
    {
        if(!active || current is not {} thread || translationRequest!=null)return;
        var source=Draft.Text;
        if(string.IsNullOrWhiteSpace(source))return;
        var store=CrmStore.Current;
        string language=store.Preference("chat.translate.out/"+thread.Account,"英语");
        using var request=new CancellationTokenSource();
        translationRequest=request;Feedback.IsOpen=false;RenderControls();
        try{
            store.CheckPrivatePeer(thread.Account,thread.Phone);
            var (_,answer)=await WorkspaceLanguageService.TranslateChatText(store,source,language,request.Token);
            if(request.IsCancellationRequested || !Showing(thread))return;
            if(Draft.Text!=source){Error("草稿已更改，已保留你的输入。");return;}
            if(answer.Length>Draft.MaxLength){Error("译文超出单条消息长度，请分段翻译。");return;}
            draftTranslation=(thread.Account,thread.Phone,source,answer,language);
            Draft.Text=answer;Draft.SelectionStart=answer.Length;
            Draft.Focus(FocusState.Programmatic);
        }catch(OperationCanceledException) when(request.IsCancellationRequested){}
        catch(HttpRequestException){if(Showing(thread))Error("当前翻译服务不可用，请打开「聊天翻译设置」检查模型和连接。");}
        catch(OperationCanceledException){if(Showing(thread))Error("本机翻译服务响应超时。");}
        catch(Exception ex){if(Showing(thread))Error(ex.Message);}
        finally{if(ReferenceEquals(translationRequest,request)){translationRequest=null;RenderControls();}}
    }
}
