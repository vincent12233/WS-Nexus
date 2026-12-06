using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace WSNexus;

public sealed partial class AppShell
{
    private static byte[] SilentWave(){
        using var stream=new MemoryStream();using var writer=new BinaryWriter(stream);
        writer.Write("RIFF"u8);writer.Write(32036);writer.Write("WAVEfmt "u8);writer.Write(16);writer.Write((short)1);
        writer.Write((short)1);writer.Write(8000);writer.Write(16000);writer.Write((short)2);writer.Write((short)16);
        writer.Write("data"u8);writer.Write(32000);writer.Write(new byte[32000]);return stream.ToArray();
    }
    private static byte[] FixturePdf(){
        var pdf=new StringBuilder("%PDF-1.4\n");
        string[] objects=["<< /Type /Catalog /Pages 2 0 R >>","<< /Type /Pages /Kids [3 0 R 4 0 R] /Count 2 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 200 120] /Resources << >> >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 160 200] /Resources << >> >>"];
        var offsets=new System.Collections.Generic.List<int>();
        foreach(var obj in objects){offsets.Add(pdf.Length);pdf.Append($"{offsets.Count} 0 obj\n{obj}\nendobj\n");}
        int start=pdf.Length;pdf.Append($"xref\n0 5\n0000000000 65535 f \n");
        foreach(int offset in offsets)pdf.Append($"{offset:0000000000} 00000 n \n");
        pdf.Append($"trailer\n<< /Size 5 /Root 1 0 R >>\nstartxref\n{start}\n%%EOF");
        return Encoding.ASCII.GetBytes(pdf.ToString());
    }
    private async Task CheckPrivateMedia(string docs){
        var s=CrmStore.Current;bool third=Environment.GetCommandLineArgs().Contains("--third-media-check");
        string a=third?s.SaveAssistantName(null,"合成三方",true):"普通 A";const string b="普通 B",p="+12025550112";
        long t=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        foreach(var owner in new[]{a,b}){s.AllowPrivatePeer(owner,p);if(!third || owner!=a)s.SetReceiveMedia(owner,true);}
        using var asset=typeof(AppShell).Assembly.GetManifestResourceStream("WSNexus.Demo.harbor-512.png")!;
        using var png=new MemoryStream();asset.CopyTo(png);
        s.StorePrivateMedia(a,p,"photo",false,t,"image","工作室.png","image/png",png.ToArray(),caption:"合成图片说明");
        s.StorePrivateMedia(a,p,"brief",true,t+1,"document","回访提纲.pdf","application/pdf",FixturePdf());
        s.StorePrivateMedia(a,p,"voice",false,t+2,"audio","语音.wav","audio/wav",SilentWave());
        s.StorePrivateMedia(b,p,"brief",false,t,"document","普通B.txt","text/plain",Encoding.UTF8.GetBytes("B 的原文"));
        OpenCenterPage(CenterPage.Find("普通 WS","私聊记录"));Invoke((Button)Operations.FindName("PrivateEntry"));
        var desk=(PrivateDesk)Operations.FindName("LiveChats");var timeline=(ListView)desk.FindName("Timeline");
        var checks=new System.Collections.Generic.List<string>();
        async Task Verify(Func<bool> ok,string name){await AwaitCenterState(ok,name);checks.Add(name);}
        desk.OpenPeer(a,p);
        await Verify(()=>Under<ChatAttachmentView>(timeline).SelectMany(x=>Under<Image>(x)).Any(x=>x.Source is BitmapImage image && image.PixelWidth>0),"原生聊天气泡解码图片");
        Button Action(string label)=>Under<Button>(timeline).First(x=>Equals(x.Content,label));
        ContentDialog? Dialog()=>VisualTreeHelper.GetOpenPopupsForXamlRoot(XamlRoot).SelectMany(popup=>Under<ContentDialog>(popup.Child)).FirstOrDefault();
        Invoke(Action("查看大图"));await Verify(()=>Dialog()?.Content is Image image && image.Source!=null,"点击图片查看大图");Dialog()!.Hide();
        await NextPaint();Invoke(Action("打开文件"));
        await Verify(()=>Dialog() is {} d && Under<Image>(d).Any(i=>i.Source is BitmapImage) && Under<TextBlock>(d).Any(x=>x.Text=="1 / 2"),"聊天内实际渲染 PDF");
        Invoke(Under<Button>(Dialog()!).Single(x=>Equals(x.Content,"下一页")));
        await Verify(()=>Dialog() is {} d && Under<TextBlock>(d).Any(x=>x.Text=="2 / 2"),"PDF 翻页");Dialog()!.Hide();
        await NextPaint();Invoke(Action("播放语音"));
        var outputs=await Windows.Devices.Enumeration.DeviceInformation.FindAllAsync(Windows.Devices.Enumeration.DeviceClass.AudioRender);
        if(outputs.Count>0)
            await Verify(()=>Under<MediaPlayerElement>(timeline).Any(x=>x.MediaPlayer?.PlaybackSession.NaturalDuration.TotalSeconds>0),"Windows 播放器实际解码语音");
        else{
            await Verify(()=>Under<TextBlock>(timeline).Any(x=>x.Text.Contains("未找到音频输出设备")),"无输出设备时提供重试并报告原因");
            using var sample=await ChatAttachmentView.NativeStream(s.MediaBytes(a,p,"WS-MEDIA/voice"));
            using var encoded=new Windows.Storage.Streams.InMemoryRandomAccessStream();
            var profile=Windows.Media.MediaProperties.MediaEncodingProfile.CreateM4a(Windows.Media.MediaProperties.AudioEncodingQuality.Medium);
            var conversion=await new Windows.Media.Transcoding.MediaTranscoder().PrepareStreamTranscodeAsync(sample,encoded,profile);
            if(!conversion.CanTranscode)throw new InvalidOperationException("合成语音无法解码");
            await conversion.TranscodeAsync();
            if(encoded.Size==0)throw new InvalidOperationException("语音解码没有输出");
            checks.Add("Windows 媒体引擎已将会话中的语音解码并重新编码；扬声器实播未验收");
        }
        using(var packet=WsDeviceSession.DevicePacket("WSN1 {\"state\":\"private-sent\"}",512)){
            if(WsDeviceSession.DevicePacket("Closing session",512)!=null || packet?.RootElement.GetProperty("state").GetString()!="private-sent")throw new InvalidOperationException("设备协议与普通日志未隔离");
            checks.Add("会话密钥轮换日志不终止原生接收循环");
        }
        await CaptureCenter(Path.Combine(docs,"聊天附件.png"));
        if(third){
            s.SetReceiveMedia(a,false);
            if(s.ShouldFetchMedia(a,p,"off"))throw new InvalidOperationException("关闭三方附件后仍可下载");
            if(!s.PrivateTimeline(a,p,20).Any(m=>m.Body.Contains("合成图片说明")))throw new InvalidOperationException("图片说明未入库");
            checks.Add("三方默认接收附件、保留图片说明，并尊重手动关闭");
        }
        desk.OpenPeer(b,p);
        await Verify(()=>timeline.Items.Count==1 && !Under<MediaPlayerElement>(timeline).Any() && timeline.Items.Cast<PrivateDesk.Bubble>().Single().Name=="普通B.txt" && Under<Button>(timeline).Any(x=>Equals(x.Content,"打开文件") && x.IsLoaded),"切换同一个联系人至普通 B 清除 A 的图片、文件及播放器");
        Invoke(Action("打开文件"));await Verify(()=>Dialog()?.Content is ScrollViewer {Content:TextBlock {Text:"B 的原文"}},"同编号文件只打开 B 的内容");Dialog()!.Hide();
        await AwaitCenterState(()=>Dialog()==null,"关闭最后一个预览窗口");
        File.WriteAllText(Path.Combine(docs,"private-media.json"),System.Text.Json.JsonSerializer.Serialize(checks));
    }
}
