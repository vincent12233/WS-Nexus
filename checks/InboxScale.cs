using System.Diagnostics;
using System.Text.Json;
using WSNexus;

// Measures the conversation rail query the message workbench runs on refresh, at growing synthetic sizes.
internal static class InboxScale
{
    internal static int Run()
    {
        CrmQaWorkspace.Evidence(Environment.CurrentDirectory);
        var store=new CrmStore(CrmQaWorkspace.Data,false);
        string[] accounts=["普通 A","普通 B",store.SaveAssistantName(null,"规模助理 C"),store.SaveAssistantName(null,"规模助理 D")];
        foreach(var a in accounts)store.EnableAccountHistory(a);
        long now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        int seeded=0;
        var rows=new List<object>();
        foreach(int size in new[]{1000,3000,6000}){
            while(seeded<size){
                int count=Math.Min(96,size-seeded);
                foreach(var group in Enumerable.Range(seeded,count).GroupBy(n=>accounts[n%accounts.Length])){
                    var people=group.Select(n=>new CrmStore.RemoteThread(Phone(n),"合成联系人 "+n,now-n)).ToArray();
                    var texts=group.Select(n=>new CrmStore.RemoteText(Phone(n),"scale-"+n,"Synthetic message "+n,n%3==0,now-n)).ToArray();
                    store.AcceptPrivateHistory(group.Key,people,texts);
                }
                if(seeded%480==0)store.AddCustomer(Phone(seeded),"合成客户 "+seeded);
                seeded+=count;
            }
            store.PrivateThreads(false);
            var samples=new List<double>();
            for(int i=0;i<7;i++){
                var watch=Stopwatch.StartNew();
                int found=store.PrivateThreads(false).Length;
                samples.Add(watch.Elapsed.TotalMilliseconds);
                if(found!=size)throw new InvalidDataException($"expected {size} conversations, read {found}");
            }
            samples.Sort();
            rows.Add(new{conversations=size,medianMs=Math.Round(samples[3],1),maxMs=Math.Round(samples[^1],1)});
            Console.WriteLine($"{size} conversations: median {samples[3]:F1} ms, max {samples[^1]:F1} ms");
        }
        File.WriteAllText(Path.Combine(CrmQaWorkspace.Root!,"inbox-scale.json"),JsonSerializer.Serialize(rows));
        return 0;
    }
    private static string Phone(int n)=>"+1202"+(5000000+n).ToString("D7");
}
