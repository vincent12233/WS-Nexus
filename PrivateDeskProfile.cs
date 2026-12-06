using System;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;

namespace WSNexus;

public sealed partial class PrivateDesk
{
    internal event Action<int>? ProfileRequested;
    private void OpenConversationProfile(object sender,RoutedEventArgs args)
    {
        if(profileCustomer<=0 || current==null || !active)return;
        try{ProfileRequested?.Invoke(profileCustomer);}
        catch(InvalidOperationException ex){Error(ex.Message);RefreshProfile();}
    }
    internal Func<Task> PauseForProfile()
    {
        var owner=Account;
        var selected=current;
        Leave();
        return ()=>{
            Enter(owner,selected==null?null:(selected.Account,selected.Phone));
            return Task.CompletedTask;
        };
    }

    private string? profileOwner,profilePhone,profileConnection;
    private int profileGeneration,profileCustomer;
    private AvatarViewer? portraitViewer;
    private string? displayedPhoto;
    private byte[]? contactOriginal;

    private void UpdateProfileConnection(string state)
    {
        if(profileConnection==state)return;
        profileConnection=state;
        if(state=="online" && current!=null)RefreshProfile();
    }

    private async void RefreshProfile()
    {
        var thread=current;
        ReviewChatProfile.Visibility=thread!=null && !IsGroupLane?Visibility.Visible:Visibility.Collapsed;
        DialogueProfile.Visibility=ReviewChatProfile.Visibility;
        int request=++profileGeneration;
        bool changed=profileOwner!=thread?.Account || profilePhone!=thread?.Phone;
        if(changed || thread==null){
            profileOwner=thread?.Account;profilePhone=thread?.Phone;
            profileCustomer=0;displayedPhoto=null;contactOriginal=null;ContactFacts.Visibility=Visibility.Collapsed;PortraitButton.IsEnabled=false;
            ChatPhoto.ProfilePicture=ProfilePhoto.ProfilePicture=null;ProfileFacts.Visibility=Visibility.Collapsed;
            portraitViewer?.Close();
        }
        ProfileName.Text=thread?.Title??"未选择会话";
        ProfilePhoto.DisplayName=thread?.Title??"";
        ProfileContact.Text=thread==null?"":PrivateRole+" "+thread.Assistant+" · "+thread.Phone;
        if(thread==null){ProfileStatus.Text="选择左侧会话查看客户资料。";return;}
        if(ProfilePane.Visibility!=Visibility.Visible && !changed)return;
        if(changed)ProfileStatus.Text="正在读取客户档案…";
        bool Valid()=>Showing(thread) && request==profileGeneration;
        try{
            var profile=await Task.Run(()=>CrmStore.Current.ConversationProfile(thread.Account,thread.Phone));
            if(!Valid())return;
            if(profile==null){
                if(profileCustomer>0){
                    displayedPhoto=null;contactOriginal=null;PortraitButton.IsEnabled=false;
                    ChatPhoto.ProfilePicture=ProfilePhoto.ProfilePicture=null;
                }
                profileCustomer=0;ProfileFacts.Visibility=Visibility.Collapsed;ContactFacts.Visibility=Visibility.Visible;
                var last=DateTimeOffset.TryParse(thread.At,out var at)?"最近活动  "+at.ToLocalTime().ToString("yyyy-MM-dd HH:mm"):"尚无活动时间";
                ContactActivity.Text=last+(thread.NeedsReply?"\n待回复":"")+(thread.HasDraft?"\n有本地草稿":"");
                if(contactOriginal!=null){ProfileStatus.Text="点头像查看原图";return;}
                var channel=WsDeviceSession.ForPrivate(thread.Account);
                if(channel.State!="online"){ProfileStatus.Text="账号连接后可读取私聊头像。";return;}
                ProfileStatus.Text="正在读取私聊头像…";
                var image=await channel.ContactPortrait(thread.Phone);
                if(!Valid())return;
                if(image==null){ProfileStatus.Text="此账号暂未取得可用头像。";return;}
                var thumb=await CustomerCenter.MakeThumbnail(image);
                if(!Valid())return;
                var picture=await CustomerCenter.Decode(thumb.Thumbnail,112);
                if(!Valid())return;
                contactOriginal=image;ChatPhoto.ProfilePicture=ProfilePhoto.ProfilePicture=picture;
                CacheRowPortrait(RowPhotoKey.From(thread),picture);QueueRowPortraits();
                PortraitButton.IsEnabled=true;ProfileStatus.Text="点头像查看原图";return;
            }
            contactOriginal=null;ContactFacts.Visibility=Visibility.Collapsed;
            profileCustomer=profile.Id;
            ProfileName.Text=profile.Name.Length>0?profile.Name:thread.Title;
            ProfileBasics.Text=profile.Basics;ProfileGroups.Text=profile.Groups;
            ProfileLedger.Text=profile.Business;ProfileTasks.Text=profile.Tasks;
            ProfileFacts.Visibility=Visibility.Visible;
            var photoKey=profile.Photo;
            if(photoKey.Length==0){
                var device=WsDeviceSession.ForPrivate(thread.Account);
                displayedPhoto=null;ChatPhoto.ProfilePicture=ProfilePhoto.ProfilePicture=null;PortraitButton.IsEnabled=false;
                ProfileStatus.Text=device.State=="online"?"正在读取私聊头像…":"账号连接后可读取私聊头像。";
                if(device.State!="online")return;
                bool available=await device.EnsurePortrait(profile.Id,thread.Phone);
                if(!Valid())return;
                if(!available){ProfileStatus.Text="此账号暂未取得可用头像。";return;}
                photoKey="saved";
            }
            if(displayedPhoto!=photoKey){
                var bytes=await Task.Run(()=>CrmStore.Current.Thumbnail(profile.Id)??CrmStore.Current.Avatar(profile.Id));
                if(!Valid() || bytes==null)return;
                var bitmap=await CustomerCenter.Decode(bytes,112);
                if(!Valid())return;
                ChatPhoto.ProfilePicture=ProfilePhoto.ProfilePicture=bitmap;displayedPhoto=photoKey;PortraitButton.IsEnabled=true;
            }
            ProfileStatus.Text="点头像查看原图";
        }catch(Exception){if(Valid())ProfileStatus.Text="资料或头像暂时无法读取，可重新打开资料栏。";}
    }
    private void ShowDeskPortrait(object sender,RoutedEventArgs args)
    {
        if(!active || (profileCustomer<=0 && contactOriginal==null) || !PortraitButton.IsEnabled)return;
        portraitViewer?.Close();
        var viewer=profileCustomer>0?new AvatarViewer(profileCustomer):new AvatarViewer(contactOriginal!);portraitViewer=viewer;
        viewer.Closed+=(_,_)=>{if(ReferenceEquals(viewer,portraitViewer))portraitViewer=null;};
        viewer.Activate();
    }
}
