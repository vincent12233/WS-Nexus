using System;
using System.IO;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.Storage.Streams;

namespace WSNexus;

public sealed class ChatAttachmentView : StackPanel
{
    private int revision;
    private MediaPlayer? player;
    private IRandomAccessStream? audio;
    private MediaSource? source;
    private readonly TextBlock status=new(){TextWrapping=TextWrapping.Wrap};
    public ChatAttachmentView(){
        Spacing=4;Loaded+=(_,_)=>Bind();DataContextChanged+=(_,_)=>{if(IsLoaded)Bind();};
        Unloaded+=(_,_)=>Reset();
    }
    private void Reset(){
        revision++;
        foreach(var element in System.Linq.Enumerable.OfType<MediaPlayerElement>(Children))element.SetMediaPlayer(null);
        player?.Pause();
        if(player!=null)player.Source=null;
        player?.Dispose();source?.Dispose();audio?.Dispose();
        player=null;source=null;audio=null;Children.Clear();status.Text="";
    }
    internal static async Task<InMemoryRandomAccessStream> NativeStream(byte[] data){
        var stream=new InMemoryRandomAccessStream();
        try{
            using var writer=new DataWriter(stream);
            writer.WriteBytes(data);await writer.StoreAsync();writer.DetachStream();stream.Seek(0);return stream;
        }catch{stream.Dispose();throw;}
    }
    internal static async Task<BitmapImage> Picture(byte[] data,int width){
        using var stream=await NativeStream(data);
        var header=await Windows.Graphics.Imaging.BitmapDecoder.CreateAsync(stream);
        if((ulong)header.PixelWidth*header.PixelHeight>50000000)throw new InvalidDataException("图片分辨率过大。");
        stream.Seek(0);
        var image=new BitmapImage{DecodePixelWidth=width};await image.SetSourceAsync(stream);return image;
    }
    private static Task<byte[]> Read(PrivateDesk.Bubble row)=>Task.Run(()=>CrmStore.Current.MediaBytes(row.Account,row.Phone,row.Key));
    private async void Bind(){
        Reset();
        if(DataContext is not PrivateDesk.Bubble row || row.Kind.Length==0)return;
        int version=revision;
        bool video=row.Kind=="document" && row.Mime.StartsWith("video/",StringComparison.OrdinalIgnoreCase);
        var action=new Button{Content=video?"播放视频":row.Kind switch{"image"=>"查看大图","audio"=>"播放语音",_=>"打开文件"}};
        Children.Add(action);Children.Add(status);
        action.Click+=async (_,_)=>{
            action.IsEnabled=false;
            try{
                var data=await Read(row);if(version!=revision)return;
                if(row.Kind=="image"){
                    var image=new Image{Source=await Picture(data,1000),MaxHeight=540};
                    if(version==revision)await new ContentDialog{XamlRoot=XamlRoot,Title=row.Name,Content=image,CloseButtonText="关闭"}.ShowAsync();
                }else if(row.Kind=="audio" || video){
                    var outputs=await Windows.Devices.Enumeration.DeviceInformation.FindAllAsync(Windows.Devices.Enumeration.DeviceClass.AudioRender);
                    if(version!=revision)return;
                    if(!video && outputs.Count==0){status.Text="Windows 未找到音频输出设备。连接扬声器或耳机后可重试。";action.Content="重试播放";return;}
                    if(player!=null){
                        foreach(var prior in System.Linq.Enumerable.ToArray(System.Linq.Enumerable.OfType<MediaPlayerElement>(Children)))Children.Remove(prior);
                        player.Pause();player.Source=null;player.Dispose();source?.Dispose();audio?.Dispose();
                    }
                    status.Text="";
                    var element=new MediaPlayerElement{AreTransportControlsEnabled=true,Width=video?320:260,Height=video?200:84};
                    var clip=await NativeStream(data);
                    if(version!=revision){clip.Dispose();return;}
                    audio=clip;
                    source=MediaSource.CreateFromStream(audio,row.Mime);
                    player=new MediaPlayer();player.MediaFailed+=(_,failure)=>DispatcherQueue.TryEnqueue(async ()=>{
                        if(version!=revision)return;
                        string reason=$"媒体播放失败（{failure.Error}，{failure.ExtendedErrorCode?.HResult:X8}）。";
                        try{
                            var devices=await Windows.Devices.Enumeration.DeviceInformation.FindAllAsync(Windows.Devices.Enumeration.DeviceClass.AudioRender);
                            if(!video && devices.Count==0)reason="Windows 未找到音频输出设备。连接扬声器或耳机后可重试。";
                        }catch{ /* Keep the original Windows playback error. */ }
                        if(version==revision){status.Text=reason;action.Visibility=Visibility.Visible;action.Content="重试播放";}
                    });
                    element.SetMediaPlayer(player);player.Source=source;Children.Insert(0,element);action.Visibility=Visibility.Collapsed;player.Play();
                }else await OpenDocument(row,data,version);
            }catch(Exception ex){if(version==revision)status.Text=$"无法打开此附件（{ex.HResult:X8}），请检查格式或本机关联应用。";}
            finally{action.IsEnabled=true;}
        };
        if(row.Kind!="image")return;
        try{
            var data=await Read(row);if(version!=revision)return;
            var bitmap=await Picture(data,340);if(version!=revision)return;
            Children.Insert(0,new Image{Source=bitmap,MaxWidth=280,MaxHeight=190,HorizontalAlignment=HorizontalAlignment.Left,Stretch=Microsoft.UI.Xaml.Media.Stretch.Uniform});
        }catch{if(version==revision)status.Text="无法生成图片预览。";}
    }
    private async Task OpenDocument(PrivateDesk.Bubble row,byte[] data,int version){
        var ext=Path.GetExtension(row.Name).ToLowerInvariant();
        if(ext==".pdf"){
            using var stream=await NativeStream(data);
            var pdf=await Windows.Data.Pdf.PdfDocument.LoadFromStreamAsync(stream);
            if(version!=revision || pdf.PageCount==0)return;
            var picture=new Image{MaxWidth=600,MaxHeight=430};
            var prior=new Button{Content="上一页"};var next=new Button{Content="下一页"};
            var counter=new TextBlock{VerticalAlignment=VerticalAlignment.Center};
            var pager=new StackPanel{Orientation=Orientation.Horizontal,Spacing=8};
            pager.Children.Add(prior);pager.Children.Add(counter);pager.Children.Add(next);
            var panel=new StackPanel{Spacing=6};panel.Children.Add(picture);panel.Children.Add(pager);
            uint index=0;
            async Task Page(uint pageNumber){
                prior.IsEnabled=next.IsEnabled=false;index=pageNumber;
                using var page=pdf.GetPage(index);
                using var output=new InMemoryRandomAccessStream();
                await page.RenderToStreamAsync(output,new Windows.Data.Pdf.PdfPageRenderOptions{DestinationWidth=900});
                output.Seek(0);var bmp=new BitmapImage();await bmp.SetSourceAsync(output);
                picture.Source=bmp;counter.Text=$"{index+1} / {pdf.PageCount}";
                prior.IsEnabled=index>0;next.IsEnabled=index+1<pdf.PageCount;
            }
            async void Move(object sender,RoutedEventArgs args){
                try{await Page(ReferenceEquals(sender,prior)?index-1:index+1);}
                catch{counter.Text="此页无法预览";}
            }
            prior.Click+=Move;next.Click+=Move;
            await Page(0);if(version!=revision)return;
            var doc=new ContentDialog{XamlRoot=XamlRoot,Title=row.Name,Content=panel,PrimaryButtonText="另存为",CloseButtonText="关闭"};
            if(await doc.ShowAsync()!=ContentDialogResult.Primary || version!=revision)return;
        }
        if(ext is ".txt" or ".csv" or ".md" or ".log" or ".json"){
            using var reader=new StreamReader(new MemoryStream(data),true);
            var preview=new char[Math.Min(data.Length,64000)];
            int read=reader.ReadBlock(preview);
            var body=new TextBlock{Text=new string(preview,0,read),IsTextSelectionEnabled=true,TextWrapping=TextWrapping.Wrap};
            var dlg=new ContentDialog{XamlRoot=XamlRoot,Title=row.Name,Content=new ScrollViewer{Content=body,MaxHeight=440},PrimaryButtonText="另存为",CloseButtonText="关闭"};
            if(await dlg.ShowAsync()!=ContentDialogResult.Primary || version!=revision)return;
        }
        var picker=new FileSavePicker{SuggestedFileName=Path.GetFileNameWithoutExtension(row.Name)};
        WinRT.Interop.InitializeWithWindow.Initialize(picker,App.WindowHandle);
        bool launch=ext is ".docx" or ".xlsx" or ".pptx" or ".jpg" or ".png";
        var suffix=System.Text.RegularExpressions.Regex.IsMatch(ext,@"^\.[a-z0-9]{1,8}$")?ext:".bin";
        picker.FileTypeChoices.Add("附件",new[]{suffix});
        var destination=await picker.PickSaveFileAsync();if(destination==null || version!=revision)return;
        await FileIO.WriteBytesAsync(destination,data);
        File.WriteAllText(destination.Path+":Zone.Identifier","[ZoneTransfer]\r\nZoneId=3\r\n");
        if(launch && version==revision && string.Equals(destination.FileType,ext,StringComparison.OrdinalIgnoreCase)){
            if(!await Windows.System.Launcher.LaunchFileAsync(destination))status.Text="文件已保存，系统没有可用的打开方式。";
        }else status.Text="文件已保存。";
    }
}
