using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

namespace WSNexus;

internal sealed partial class WsDeviceSession
{
    private sealed record PortraitRequest(string Phone,TaskCompletionSource<byte[]?> Result);
    private readonly Dictionary<string,PortraitRequest> portraits=new();
    private readonly Dictionary<string,Task<byte[]?>> portraitJobs=new();
    private readonly Dictionary<string,DateTime> portraitRetry=new();

    internal async Task<bool> EnsurePortrait(int customer,string phone)
    {
        if(CrmStore.Current.PageAvatarIds([customer]).Contains(customer))return true;
        var bytes=await ContactPortrait(phone);
        if(bytes==null)return false;
        var picture=await CustomerCenter.MakeThumbnail(bytes);
        await Task.Run(()=>CrmStore.Current.SavePrivatePortrait(owner,phone,customer,bytes,picture.Width,picture.Height,picture.Thumbnail));
        return CrmStore.Current.PageAvatarIds([customer]).Contains(customer);
    }

    internal Task<byte[]?> ContactPortrait(string phone)
    {
        if(!isPrivate || State!="online" || CrmStore.DemoMode)return Task.FromResult<byte[]?>(null);
        CrmStore.Current.CheckPrivatePeer(owner,phone);
        if(portraitJobs.TryGetValue(phone,out var job))return job;
        if(portraitRetry.TryGetValue(phone,out var after) && after>DateTime.UtcNow)return Task.FromResult<byte[]?>(null);
        return portraitJobs[phone]=FetchPortrait(phone);
    }

    private async Task<byte[]?> FetchPortrait(string phone)
    {
        await Task.Yield();
        var id=Guid.NewGuid().ToString("N");
        var result=new TaskCompletionSource<byte[]?>(TaskCreationOptions.RunContinuationsAsynchronously);
        portraits.Add(id,new(phone,result));
        try{
            await Command(new{action="add",phone});
            await Command(new{action="portrait",id,phone});
            var bytes=await result.Task.WaitAsync(TimeSpan.FromSeconds(25));
            CrmStore.Current.CheckPrivatePeer(owner,phone);
            if(bytes is {Length:>0})return bytes;
            return null;
        }finally{
            portraits.Remove(id);portraitJobs.Remove(phone);
            foreach(var expired in portraitRetry.Where(x=>x.Value<=DateTime.UtcNow).Select(x=>x.Key).ToArray())portraitRetry.Remove(expired);
            if(!result.Task.IsCompletedSuccessfully || result.Task.Result is not {Length:>0})portraitRetry[phone]=DateTime.UtcNow.AddMinutes(5);
        }
    }

    private void AcceptPortrait(JsonElement packet)
    {
        if(packet.GetProperty("id").GetString() is not {} id || !portraits.TryGetValue(id,out var pending) ||
            packet.GetProperty("phone").GetString()!=pending.Phone)return;
        var image=packet.GetProperty("data");
        if(image.TryGetBytesFromBase64(out var bytes) && bytes.Length<=4*1024*1024)pending.Result.TrySetResult(bytes);
        else pending.Result.TrySetResult(null);
    }
}
