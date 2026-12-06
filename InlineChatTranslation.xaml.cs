using System;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace WSNexus;

public sealed partial class InlineChatTranslation : UserControl
{
    private sealed record Message(string Account,string Peer,string Author,string Id,bool Group,string Translation);
    private Message? message;
    private CancellationTokenSource? pending;

    // Raised with the account, peer and message id once a translation is stored, so lists re-read it and a
    // recycled bubble keeps showing the saved text. Group translations have no numeric message id.
    internal static event Action<string,string,long>? Saved;
    internal static event Action<string,string>? GroupSaved;

    public static readonly DependencyProperty ShowActionProperty=DependencyProperty.Register(nameof(ShowAction),typeof(bool),
        typeof(InlineChatTranslation),new PropertyMetadata(true,(d,_)=>((InlineChatTranslation)d).BindMessage()));
    // Conversation rows hide the inline button and trigger Translate() from their own compact command.
    public bool ShowAction {get=>(bool)GetValue(ShowActionProperty);set=>SetValue(ShowActionProperty,value);}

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
            PrivateDesk.Bubble {Kind:"",Body.Length:>0} b=>(new Message(b.Account,b.Phone,"",b.MessageId.ToString(),false,b.Translation),b.Translation),
            CrmStore.DeskThread {HasDraft:false,PreviewMessageId:>0} t=>(new Message(t.Account,t.Phone,"",t.PreviewMessageId.ToString(),false,t.Translation),t.Translation),
            GroupInboxDesk.Line {Text.Length:>0} l=>(new Message(l.Account,l.GroupId,l.Author,l.Id,true,l.Translation),l.Translation),
            _=>((Message?)null,"")
        };
        if(key!=message){Reset();message=key;}
        // Keep a freshly translated result visible until the list re-reads the stored value.
        if(translation.Length>0 || Result.Tag is not Message shown || shown!=key)ShowResult(translation,key);
        Visibility=key==null || (!ShowAction && Result.Visibility==Visibility.Collapsed && Status.Visibility==Visibility.Collapsed)
            ?Visibility.Collapsed:Visibility.Visible;
        Action.Visibility=ShowAction?Visibility.Visible:Visibility.Collapsed;
        Action.IsEnabled=pending==null;
    }

    internal bool CanTranslate=>message!=null && pending==null;

    private void ShowResult(string text,Message? owner)
    {
        Result.Text=text;Result.Tag=text.Length==0?null:owner;
        Result.Visibility=text.Length==0?Visibility.Collapsed:Visibility.Visible;
        Action.Content=text.Length==0?"翻译":"重新翻译";
    }

    private void ShowStatus(string text)
    {
        Status.Text=text;
        Status.Visibility=text.Length==0?Visibility.Collapsed:Visibility.Visible;
        if(text.Length>0)Visibility=Visibility.Visible;
    }

    private async void TranslateClick(object sender,RoutedEventArgs args)=>await Translate();

    internal async Task Translate()
    {
        if(message is not {} key || pending!=null)return;
        using var request=new CancellationTokenSource();
        pending=request;
        Action.IsEnabled=false;
        ShowStatus("正在翻译…");
        try{
            var store=CrmStore.Current;
            var (source,language)=await Task.Run(()=>(
                key.Group?store.GroupTranslationSource(key.Account,key.Peer,key.Id,key.Author):store.PrivateTranslationSource(key.Account,key.Peer,long.Parse(key.Id)),
                store.Preference("chat.translate.in/"+key.Account,"简体中文")),request.Token);
            request.Token.ThrowIfCancellationRequested();
            var (model,answer)=await WorkspaceLanguageService.TranslateChatText(store,source,language,request.Token);
            request.Token.ThrowIfCancellationRequested();
            if(key.Group)await Task.Run(()=>store.SaveGroupTranslation(key.Account,key.Peer,key.Id,key.Author,language,model,answer,source),CancellationToken.None);
            else await Task.Run(()=>store.SaveOutput(long.Parse(key.Id),"翻译",language,model,answer,source),CancellationToken.None);
            if(message!=key)return;
            ShowResult(language+" · "+answer,key);
            ShowStatus("");
            if(key.Group)GroupSaved?.Invoke(key.Account,key.Peer);
            else Saved?.Invoke(key.Account,key.Peer,long.Parse(key.Id));
        }catch(OperationCanceledException) when(request.IsCancellationRequested){}
        catch(Exception ex){
            if(!request.IsCancellationRequested)ShowStatus(ex switch{
                HttpRequestException=>"当前翻译服务未连接，可在「聊天翻译设置」中查看连接状态。",
                OperationCanceledException=>"翻译请求超时，请重试。",
                InvalidOperationException=>ex.Message,
                _=>"暂时无法翻译这条消息，请重试。"
            });
        }finally{
            if(ReferenceEquals(pending,request)){pending=null;Action.IsEnabled=true;}
        }
    }
}
