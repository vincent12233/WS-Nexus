using WSNexus;
internal static class PrivateMediaChecks
{
    internal static int Run(){
        var s=new CrmStore(CrmQaWorkspace.Data,false);
        const string a="普通 A",b="普通 B",p="+12025550121",k="same-key";
        void Check(bool value,string name){if(!value)throw new Exception(name);Console.WriteLine("PASS "+name);}
        bool Reject(Action action){try{action();return false;}catch(InvalidOperationException){return true;}catch(InvalidDataException){return true;}}
        s.AllowPrivatePeer(a,p);s.AllowPrivatePeer(b,p);
        byte[] one=[1,2,3],two=[4,5];var at=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        int Save(string account,byte[] bytes)=>s.StorePrivateMedia(account,p,k,false,at,"document","a.txt","text/plain",bytes);
        Check(!s.ShouldFetchMedia(a,p,k) && Save(a,one)==0,"text scope alone cannot download or store an attachment");
        s.SetReceiveMedia(a,true);s.SetReceiveMedia(b,true);
        Check(s.ShouldFetchMedia(a,p,k) && Save(a,one)==1 && Save(a,two)==0 && !s.ShouldFetchMedia(a,p,k),"receipt and replay are idempotent");
        Check(Reject(()=>s.MediaBytes(b,p,"WS-MEDIA/"+k)) && Save(b,two)==1 && s.MediaBytes(a,p,"WS-MEDIA/"+k).SequenceEqual(one)
              && s.MediaBytes(b,p,"WS-MEDIA/"+k).SequenceEqual(two),"same sender and message id isolated per account");
        Check(s.PrivateTimeline(a,p,10).Single() is {Kind:"document",Name:"a.txt"} && s.PrivateSyncCounts(a)[1]=="0","attachment visible in timeline without inflating text count");
        s.SetReceiveMedia(a,false);
        Check(s.StorePrivateMedia(a,p,"out",true,at,"audio","voice.m4a","audio/mp4",two,true)==1 && !s.ShouldFetchMedia(a,p,"new"),"confirmed outgoing works independently of receiving permission");
        Check(Reject(()=>s.SetReceiveMedia("专用 A",true)) && Reject(()=>s.StorePrivateMedia(a,p,"bad",true,at,"audio","v","audio/mp4",[],true)),"dedicated account and empty attachment rejected");
        var plan=s.PreviewRetention(b,DateTimeOffset.UtcNow.AddDays(1));
        s.ClearExpired(plan);
        Check(Reject(()=>s.MediaBytes(b,p,"WS-MEDIA/"+k)) && Save(b,two)==0 && s.MediaBytes(a,p,"WS-MEDIA/"+k).Length==3,"retention erases payload and replay cannot restore it");
        return 0;
    }
}
