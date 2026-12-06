using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Media.Capture;
using Windows.Media.MediaProperties;
using Windows.Storage.Streams;

namespace WSNexus;

public sealed partial class PrivateDesk
{
    private bool Showing(CrmStore.DeskThread thread)=>active && current?.Account==thread.Account && current.Phone==thread.Phone;
    private async void ReceiveMediaClick(object sender,RoutedEventArgs args)
    {
        var owner=Account;var enabled=ReceiveAttachments.IsChecked==true;
        if(enabled){
            var dialog=new ContentDialog{XamlRoot=XamlRoot,Title=Assistant(owner)+" · 接收私聊附件",Content="接收此账号已启用会话的新图片、贴图、语音、视频和文件。已归档聊天会跳过。启用自动收录时包含新联系人。每个附件最多 8 MiB，保存在本机加密库。",PrimaryButtonText="启用接收",CloseButtonText="取消"};
            if(await dialog.ShowAsync()!=ContentDialogResult.Primary || owner!=Account){RenderControls();return;}
        }
        try{await WsDeviceSession.ForPrivate(owner).SetMediaEnabled(enabled);}catch{Error("附件接收设置未生效，请检查连接。");}
        RenderControls();
    }
    private static string MimeFor(string extension)=>extension.ToLowerInvariant() switch{
        ".png"=>"image/png",".jpg" or ".jpeg"=>"image/jpeg",".webp"=>"image/webp",
        ".ogg" or ".opus"=>"audio/ogg; codecs=opus",".m4a"=>"audio/mp4",".mp3"=>"audio/mpeg",".wav"=>"audio/wav",
        ".pdf"=>"application/pdf",".txt"=>"text/plain",_=>"application/octet-stream"
    };
    private async void PickMediaClick(object sender,RoutedEventArgs args)
    {
        if(current is {} thread && sender is MenuFlyoutItem {Tag:string kind})await PickAttachment(thread,kind);
    }

    private async void StartDocument(object sender,RoutedEventArgs args)
    {
        var owner=Account;
        if(WsDeviceSession.ForPrivate(owner).State!="online"){Error("请先连接发送文档的助理账号。");return;}
        var recipients=new ComboBox{Header="收件人",HorizontalAlignment=HorizontalAlignment.Stretch};
        foreach(var row in Threads.Items.OfType<CrmStore.DeskThread>().Where(x=>x.Account==owner))
            recipients.Items.Add(new ComboBoxItem{Content=row.Title==row.Phone?row.Phone:row.Title+" · "+row.Phone,Tag=row.Phone});
        if(recipients.Items.Count==0){Error("当前名单没有此助理的会话，可添加联系人或调整筛选。");return;}
        var dialog=new ContentDialog{XamlRoot=XamlRoot,Title=Assistant(owner)+" · 发送文档",Content=recipients,
            PrimaryButtonText="选择文件",CloseButtonText="取消",IsPrimaryButtonEnabled=false};
        recipients.SelectionChanged+=(_,_)=>dialog.IsPrimaryButtonEnabled=recipients.SelectedIndex>=0;
        if(await dialog.ShowAsync()!=ContentDialogResult.Primary || !active || owner!=Account ||
            recipients.SelectedItem is not ComboBoxItem {Tag:string phone})return;
        var recipient=Threads.Items.OfType<CrmStore.DeskThread>().FirstOrDefault(x=>x.Account==owner && x.Phone==phone);
        if(recipient==null){Error("所选会话已离开当前名单。");return;}
        Threads.SelectedItem=recipient;
        if(Showing(recipient))await PickAttachment(recipient,"document");
    }

    private async Task PickAttachment(CrmStore.DeskThread thread,string kind)
    {
        try{
            string[] formats=kind switch{"image"=>[".jpg",".jpeg",".png",".webp"],"audio"=>[".ogg",".opus",".m4a",".mp3",".wav"],_=>["*"]};
            var path=await WorkspaceFiles.Pick(formats);
            if(path==null || !Showing(thread))return;
            using var input=File.OpenRead(path);
            if(input.Length is 0 or >CrmStore.MediaLimit)throw new InvalidDataException("请选择 1 字节至 8 MiB 的附件。");
            var bytes=new byte[(int)input.Length];await input.ReadExactlyAsync(bytes);
            await ConfirmAttachment(thread,kind,CrmStore.MediaName(Path.GetFileName(path),kind),MimeFor(Path.GetExtension(path)),bytes);
        }catch(Exception ex){if(Showing(thread))Error(ex is InvalidDataException?ex.Message:"附件读取或发送失败，请检查会话后再操作。");}
    }
    private async Task ConfirmAttachment(CrmStore.DeskThread thread,string kind,string name,string mime,byte[] bytes){
        if(!Showing(thread))return;
        var summary=new StackPanel{Spacing=8};
        summary.Children.Add(new TextBlock{Text=thread.Assistant+" → "+thread.Title,FontWeight=Microsoft.UI.Text.FontWeights.SemiBold});
        summary.Children.Add(new TextBlock{Text=name+" · "+Math.Max(1,(bytes.Length+1023)/1024)+" KiB",TextWrapping=TextWrapping.Wrap});
        if(kind=="image")summary.Children.Add(new Image{Source=await ChatAttachmentView.Picture(bytes,360),MaxHeight=200});
        if(!Showing(thread))return;
        var confirm=new ContentDialog{XamlRoot=XamlRoot,Title=kind switch{"audio"=>"发送语音","image"=>"发送图片",_=>"发送文件"},Content=summary,PrimaryButtonText="发送",CloseButtonText="取消",DefaultButton=ContentDialogButton.Close};
        if(await confirm.ShowAsync()!=ContentDialogResult.Primary || !Showing(thread))return;
        var key=(thread.Account,thread.Phone);if(!sending.Add(key))return;
        RenderControls();
        try{await WsDeviceSession.ForPrivate(thread.Account).SendMedia(thread.Phone,kind,name,mime,bytes);}
        catch(ArgumentException ex){if(Showing(thread))Error(ex.Message);}
        catch{if(Showing(thread))Error("附件发送未获确认，请核对会话后再操作。");}
        finally{sending.Remove(key);RenderControls();}
    }
    private async void RecordVoiceClick(object sender,RoutedEventArgs args){
        if(current is not {} thread)return;
        try{
            using var capture=new MediaCapture();
            await capture.InitializeAsync(new MediaCaptureInitializationSettings{StreamingCaptureMode=StreamingCaptureMode.Audio,MediaCategory=MediaCategory.Speech});
            if(!Showing(thread))return;
            using var stream=new InMemoryRandomAccessStream();
            await capture.StartRecordToStreamAsync(MediaEncodingProfile.CreateM4a(AudioEncodingQuality.Medium),stream);
            var dlg=new ContentDialog{XamlRoot=XamlRoot,Title="正在录制语音",Content=thread.Assistant+" → "+thread.Title,PrimaryButtonText="结束录音",CloseButtonText="取消"};
            var started=DateTime.UtcNow;bool expired=false;
            var tick=new DispatcherTimer{Interval=TimeSpan.FromSeconds(1)};
            tick.Tick+=(_,_)=>{
                var seconds=(int)(DateTime.UtcNow-started).TotalSeconds;
                dlg.Content=thread.Assistant+" → "+thread.Title+"   ·   "+TimeSpan.FromSeconds(seconds).ToString(@"m\:ss");
                if(seconds>=120){expired=true;dlg.Hide();}
            };
            ContentDialogResult result;
            try{tick.Start();result=await dlg.ShowAsync();}
            finally{tick.Stop();await capture.StopRecordAsync();}
            if(!Showing(thread) || (!expired && result!=ContentDialogResult.Primary))return;
            if(stream.Size is 0 or >CrmStore.MediaLimit)throw new InvalidDataException();
            stream.Seek(0);using var audio=stream.AsStreamForRead();
            var bytes=new byte[(int)stream.Size];await audio.ReadExactlyAsync(bytes);
            await ConfirmAttachment(thread,"audio","语音 "+DateTime.Now.ToString("HH-mm-ss")+".m4a","audio/mp4",bytes);
        }catch(UnauthorizedAccessException){Error("无法使用麦克风，请检查 Windows 麦克风权限。");}
        catch{Error("录音未完成，请检查输入设备，或选择已有语音文件。");}
    }
}
