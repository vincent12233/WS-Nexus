using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Windows.Graphics.Imaging;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace WSNexus;

public sealed partial class CustomerCenter
{
    internal static async Task<BitmapImage> Decode(byte[] image,int width=0)
    {
        using var source=new MemoryStream(image);
        using var stream=source.AsRandomAccessStream();
        var bitmap=new BitmapImage();
        if(width>0)bitmap.DecodePixelWidth=width;
        await bitmap.SetSourceAsync(stream);
        return bitmap;
    }
    private async Task DisplayThumbnail(PersonPicture picture,int id)
    {
        var dispatcher = picture.DispatcherQueue;
        try
        {
            var bytes = await Task.Run(() => CrmStore.Current.Thumbnail(id) ?? CrmStore.Current.Avatar(id)).ConfigureAwait(false);
            if (bytes == null) return;
            dispatcher.TryEnqueue(() => {
                if (!picture.IsLoaded || (picture == DetailAvatar && !Equals(picture.Tag,id))) return;
                try
                {
                    using var source = new MemoryStream(bytes);
                    using var stream = source.AsRandomAccessStream();
                    var bitmap = new BitmapImage { DecodePixelWidth = 96 };
                    bitmap.SetSource(stream);
                    picture.ProfilePicture = bitmap;
                }
                catch (Exception ex) { ToolTipService.SetToolTip(picture,ex.Message); }
            });
        }
        catch (Exception ex) { dispatcher.TryEnqueue(() => { if(picture.IsLoaded) ToolTipService.SetToolTip(picture,ex.Message); }); }
    }
    internal static async Task<(uint Width,uint Height,byte[] Thumbnail)> MakeThumbnail(byte[] bytes)
    {
        using var source=new MemoryStream(bytes);
        using var stream=source.AsRandomAccessStream();
        var decoder=await BitmapDecoder.CreateAsync(stream);
        if((long)decoder.PixelWidth*decoder.PixelHeight>64_000_000)throw new InvalidDataException("图片尺寸超过 6400 万像素。");
        var scale = Math.Min(1d, 96d / Math.Max(decoder.PixelWidth, decoder.PixelHeight));
        using var reduced = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8,BitmapAlphaMode.Premultiplied,
            new BitmapTransform { ScaledWidth=(uint)Math.Max(1,Math.Round(decoder.PixelWidth*scale)),
                ScaledHeight=(uint)Math.Max(1,Math.Round(decoder.PixelHeight*scale)) },
            ExifOrientationMode.RespectExifOrientation,ColorManagementMode.ColorManageToSRgb);
        using var thumb = new MemoryStream();
        using (var output = thumb.AsRandomAccessStream())
        {
            var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId,output);
            encoder.SetSoftwareBitmap(reduced);
            await encoder.FlushAsync();
        }
        var thumbnail = thumb.ToArray();
        return (decoder.PixelWidth,decoder.PixelHeight,thumbnail);
    }

    private async void ImportAvatar(object sender,RoutedEventArgs e)
    {
        if(editing is not int id)return;
        try
        {
            var path=await WorkspaceFiles.Pick(".png",".jpg",".jpeg",".bmp");
            if(path==null)return;
            if(new FileInfo(path).Length>24*1024*1024)throw new InvalidDataException("请选择 24 MB 以内的原图。");
            var bytes=await File.ReadAllBytesAsync(path);
            var (width,height,thumbnail)=await MakeThumbnail(bytes);
            var preview=new Image{Source=await Decode(thumbnail,96),MaxHeight=120,Stretch=Stretch.Uniform};
            var consent=new CheckBox{Content="我已获得使用此客户头像的许可"};
            if(await WorkspaceForms.Form(this,"导入客户头像","保存原图",()=>{
                if(consent.IsChecked!=true)throw new ArgumentException("请确认已获得授权。");
                CrmStore.Current.SaveAvatar(id,bytes,Path.GetFileName(path),width,height,thumbnail);
            },preview,new TextBlock{Text=$"{Path.GetFileName(path)}   {width} × {height}"},consent))
                ShowProfile(id);
        }
        catch(Exception ex){await WorkspaceForms.Notice(this,ex.Message);}
    }
    private async Task LoadPrivatePortrait(Customer customer)
    {
        try{
            var accounts=await Task.Run(()=>CrmStore.Current.Query("SELECT account FROM private_chat_scope WHERE phone=$p0 ORDER BY account",customer.Number));
            foreach(var row in accounts){
                if(!Equals(DetailAvatar.Tag,customer.Id) || !IsLoaded || !IsVisibleForProfile())return;
                var device=WsDeviceSession.ForPrivate(row[0]);
                if(device.State!="online")continue;
                if(!await device.EnsurePortrait(customer.Id,customer.Number))continue;
                if(Equals(DetailAvatar.Tag,customer.Id) && IsVisibleForProfile()){
                    ViewOriginal.IsEnabled=DetailPhotoButton.IsEnabled=true;
                    await DisplayThumbnail(DetailAvatar,customer.Id);
                }
                return;
            }
        }catch(Exception ex){if(Equals(DetailAvatar.Tag,customer.Id))ToolTipService.SetToolTip(DetailPhotoButton,ex.Message);}
    }
    private bool IsVisibleForProfile()=>Visibility==Visibility.Visible && editing!=null;

    internal AvatarViewer? ActiveAvatarViewer { get; private set; }
    internal void CloseAvatarViewer()
    {
        ActiveAvatarViewer?.Close();
        ActiveAvatarViewer = null;
    }
    private void OpenAvatar(int id)
    {
        CloseAvatarViewer();
        var window = new AvatarViewer(id);
        ActiveAvatarViewer = window;
        window.Closed += (_,_) => { if (ReferenceEquals(ActiveAvatarViewer,window)) ActiveAvatarViewer = null; };
        window.Activate();
    }
    private void ViewAvatar(object sender,RoutedEventArgs e)
    {
        if (editing is int id && ViewOriginal.IsEnabled) OpenAvatar(id);
    }
    private async void ExplainCategories(object sender,RoutedEventArgs e)
    {
        if(editing is int id)await WorkspaceForms.Notice(this,string.Join(Environment.NewLine,CrmStore.Current.ExplainClassification(id)));
    }
    private async void ViewHistory(object sender,RoutedEventArgs e)
    {
        if(editing is not int id)return;
        var history=CrmStore.Current.History(id);
        var list=new ListView{MaxHeight=460,SelectionMode=ListViewSelectionMode.None};
        foreach(var r in history)list.Items.Add(new TextBlock{Text=r[0]+"   "+r[1]+"\n"+r[2],TextWrapping=TextWrapping.Wrap,Margin=new Thickness(4,8,4,8)});
        if(history.Length==0)list.Items.Add("此客户暂无业务、群组或私聊记录。");
        await new ContentDialog{Title="客户业务历程",Content=list,XamlRoot=XamlRoot,RequestedTheme=ActualTheme,CloseButtonText="关闭"}.ShowAsync();
    }
    private async void EditStatus(object sender,RoutedEventArgs e)
    {
        if(selectedEntry is not Entry entry)return;
        if(await WorkspaceForms.EditEntryStatus(this,entry))
        {
            RefreshDirectory();
            var current=CrmStore.Current.FindEntry(entry.Reference);
            if(current!=null && CrmStore.Current.FindCustomer(current.CustomerId) is {} customer)OpenCustomer(customer,current);
        }
    }
}

