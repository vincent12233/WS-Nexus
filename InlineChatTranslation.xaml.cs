using System;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace WSNexus;

public sealed partial class InlineChatTranslation : UserControl
{
    private sealed record Message(string Account,string Phone,long Id);
    private Message? message;
    private CancellationTokenSource? pending;

    public InlineChatTranslation()
    {
        InitializeComponent();
        DataContextChanged+=(_,_)=>BindMessage();
        Loaded+=(_,_)=>BindMessage();
        Unloaded+=(_,_)=>Reset();
    }

    private void Reset()
    {
        pending?.Cancel();
        pending=null;
        message=null;
        ShowStatus("");
    }

    private void BindMessage()
    {
        (Message? key,string translation)=DataContext switch{
            PrivateDesk.Bubble {Kind:"",Body.Length:>0} b=>(new Message(b.Account,b.Phone,b.MessageId),b.Translation),
            CrmStore.DeskThread {HasDraft:false,PreviewMessageId:>0} t=>(new Message(t.Account,t.Phone,t.PreviewMessageId),t.Translation),
            _=>((Message?)null,"")
        };
        if(key!=message){Reset();message=key;}
        Visibility=key==null?Visibility.Collapsed:Visibility.Visible;
        ShowResult(translation);
        Action.IsEnabled=pending==null;
    }

    private void ShowResult(string text)
    {
        Result.Text=text;
        Result.Visibility=text.Length==0?Visibility.Collapsed:Visibility.Visible;
        Action.Content=text.Length==0?"翻译":"重新翻译";
    }

    private void ShowStatus(string text)
    {
        Status.Text=text;
        Status.Visibility=text.Length==0?Visibility.Collapsed:Visibility.Visible;
    }

    private async void TranslateClick(object sender,RoutedEventArgs args)
    {
        if(message is not {} key || pending!=null)return;
        using var request=new CancellationTokenSource();
        pending=request;
        Action.IsEnabled=false;
        ShowStatus("正在翻译…");
        try{
            var store=CrmStore.Current;
            var (source,language)=await Task.Run(()=>(store.PrivateTranslationSource(key.Account,key.Phone,key.Id),
                store.Preference("chat.translate.in/"+key.Account,"简体中文")),request.Token);
            request.Token.ThrowIfCancellationRequested();
            var (model,answer)=await WorkspaceLanguageService.TranslateChatText(store,source,language,request.Token);
            request.Token.ThrowIfCancellationRequested();
            store.SaveOutput(key.Id,"翻译",language,model,answer,source);
            ShowResult(language+" · "+answer);
            ShowStatus("");
        }catch(OperationCanceledException) when(request.IsCancellationRequested){}
        catch(Exception ex){
            if(!request.IsCancellationRequested)ShowStatus(ex switch{
                HttpRequestException=>"本机翻译服务未连接，可在「聊天翻译设置」中查看连接状态。",
                OperationCanceledException=>"本机翻译超时，请重试。",
                InvalidOperationException=>ex.Message,
                _=>"暂时无法翻译这条消息，请重试。"
            });
        }finally{
            if(ReferenceEquals(pending,request)){pending=null;Action.IsEnabled=true;}
        }
    }
}
