using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Foundation;

namespace WSNexus;

public sealed partial class PrivateDesk
{
    private sealed record RowPhotoKey(string Account,string Phone,int Customer,string Version)
    {
        internal static RowPhotoKey From(CrmStore.DeskThread row)=>new(row.Account,row.Phone,row.CustomerId,row.PortraitVersion);
    }
    private sealed record CachedRowPhoto(BitmapImage? Image,DateTime Expires);
    private readonly Dictionary<RowPhotoKey,CachedRowPhoto> rowPhotos=new();
    private readonly HashSet<PersonPicture> rowPictures=new();
    private readonly HashSet<RowPhotoKey> loadingPhotos=new();
    private bool rowUpdateQueued;
    private int rowSession;

    private void RowPortraitLoaded(object sender,RoutedEventArgs args)
    {
        rowPictures.Add((PersonPicture)sender);QueueRowPortraits();
    }
    private void RowPortraitUnloaded(object sender,RoutedEventArgs args)
    {
        var picture=(PersonPicture)sender;
        rowPictures.Remove(picture);ClearRowPicture(picture);
    }
    private void RowPortraitChanged(FrameworkElement sender,DataContextChangedEventArgs args)
    {
        var picture=(PersonPicture)sender;
        if(args.NewValue is not CrmStore.DeskThread row || !Equals(picture.Tag,RowPhotoKey.From(row)))
            ClearRowPicture(picture);
        QueueRowPortraits();
    }
    private static void ClearRowPicture(PersonPicture picture)
    {
        picture.ProfilePicture=null;picture.Tag=null;
        AutomationProperties.SetHelpText(picture,"");
    }
    private void RowPortraitViewportChanged(FrameworkElement sender,EffectiveViewportChangedEventArgs args)=>QueueRowPortraits();

    private void QueueRowPortraits()
    {
        if(!active || rowUpdateQueued)return;
        rowUpdateQueued=DispatcherQueue.TryEnqueue(UpdateRowPortraits);
    }
    private void UpdateRowPortraits()
    {
        rowUpdateQueued=false;
        if(!active || !IsLoaded || Visibility!=Visibility.Visible)return;
        foreach(var picture in rowPictures){
            if(!picture.IsLoaded || picture.DataContext is not CrmStore.DeskThread row)continue;
            var top=picture.TransformToVisual(Threads).TransformPoint(new Point()).Y;
            if(top+picture.ActualHeight<=0 || top>=Threads.ActualHeight)continue;
            var key=RowPhotoKey.From(row);
            if(rowPhotos.TryGetValue(key,out var cached) && cached.Expires>DateTime.UtcNow){
                if(!Equals(key,picture.Tag) || !ReferenceEquals(picture.ProfilePicture,cached.Image)){
                    picture.ProfilePicture=cached.Image;picture.Tag=key;
                    AutomationProperties.SetHelpText(picture,cached.Image==null?"暂无可用头像":"已显示联系人头像");
                }
                continue;
            }
            if(loadingPhotos.Count>=3 || key.Version.Length==0 && WsDeviceSession.ForPrivate(key.Account).State!="online")continue;
            if(loadingPhotos.Add(key))_ = LoadRowPortrait(key,rowSession);
        }
    }
    private async Task LoadRowPortrait(RowPhotoKey key,int session)
    {
        BitmapImage? image=null;
        try{
            byte[]? bytes;
            if(key.Version.Length>0){
                bytes=await Task.Run(()=>CrmStore.Current.Thumbnail(key.Customer)??CrmStore.Current.Avatar(key.Customer));
            }else{
                var original=await WsDeviceSession.ForPrivate(key.Account).ContactPortrait(key.Phone);
                if(original==null || !active || session!=rowSession)return;
                bytes=(await CustomerCenter.MakeThumbnail(original)).Thumbnail;
            }
            if(bytes!=null && active && session==rowSession)image=await CustomerCenter.Decode(bytes,96);
        }catch(Exception ex) when(ex is not OutOfMemoryException){
            System.Diagnostics.Debug.WriteLine("会话头像暂不可用："+ex.GetType().Name);
        }finally{
            loadingPhotos.Remove(key);
            if(active && session==rowSession){
                if(image!=null || !rowPhotos.TryGetValue(key,out var cached) || cached.Expires<=DateTime.UtcNow)
                    CacheRowPortrait(key,image);
            }
            QueueRowPortraits();
        }
    }
    private void CacheRowPortrait(RowPhotoKey key,BitmapImage? image)
    {
        if(rowPhotos.Count>=128 && !rowPhotos.ContainsKey(key))rowPhotos.Remove(rowPhotos.MinBy(x=>x.Value.Expires).Key);
        rowPhotos[key]=new(image,DateTime.UtcNow.AddMinutes(image==null?5:20));
    }
    private void ResetRowPortraits()
    {
        rowSession++;rowPhotos.Clear();
        foreach(var picture in rowPictures)ClearRowPicture(picture);
    }
}
