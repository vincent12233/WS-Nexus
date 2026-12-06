using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml;

namespace WSNexus;

public sealed partial class AppShell
{
    private async Task BenchmarkDirectory(string docs)
    {
        NavigateModule("客户运营中心");
        var store=CrmStore.Current;
        var rows=(ListView)Customers.FindName("RowList");
        var search=(TextBox)Customers.FindName("SearchBox");
        var count=(TextBlock)Customers.FindName("CountText");
        var page=(TextBlock)Customers.FindName("PageCount");
        var results=new List<object>();
        var heart=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(16)};
        var clock=Stopwatch.StartNew(); long last=clock.ElapsedMilliseconds,gap=0;
        heart.Tick+=(_,_)=>{long now=clock.ElapsedMilliseconds;gap=Math.Max(gap,now-last);last=now;};
        async Task Frame(){
            var ready=new TaskCompletionSource();
            void Painted(object? s,object e){CompositionTarget.Rendering-=Painted;ready.TrySetResult();}
            CompositionTarget.Rendering+=Painted;
            try{await ready.Task.WaitAsync(TimeSpan.FromSeconds(5));}finally{CompositionTarget.Rendering-=Painted;}
        }
        async Task Measure(int size,string operation,Action action,Func<bool> matches)
        {
            await Frame();last=clock.ElapsedMilliseconds;gap=0;
            var allocated=GC.GetTotalAllocatedBytes(true);var start=Stopwatch.StartNew();
            action();
            while(!matches() && start.Elapsed<TimeSpan.FromSeconds(20))await Frame();
            if(!matches())throw new TimeoutException(operation+" / "+count.Text+" / "+page.Text);
            UpdateLayout();await Frame();await Frame();
            var elapsed=start.ElapsedMilliseconds;gap=Math.Max(gap,clock.ElapsedMilliseconds-last);
            results.Add(new{size,operation,elapsedMs=elapsed,allocatedBytes=GC.GetTotalAllocatedBytes(true)-allocated,
                workingSet=Environment.WorkingSet,maxUiTickGapMs=gap,realizedRows=rows.Items.Count});
            File.WriteAllText(Path.Combine(docs,"performance.json"),System.Text.Json.JsonSerializer.Serialize(results));
        }
        int previous=0;heart.Start();
        try{
            foreach(var size in new[]{10000,100000,200000}){
                var data=Enumerable.Range(previous,size-previous).Select(i=>new CrmStore.ProfileRow("+1202"+i.ToString("D7"),"P15-"+i.ToString("D6"),null,null,null,null,null,"",false,false)).ToArray();
                store.ImportProfiles(data,false,false);previous=size;
                search.Text="";
                await Measure(size,"first-page",Customers.RefreshDirectory,()=>count.Text.StartsWith((size+9)+" ") && rows.Items.Count==50);
                await Measure(size,"next-page",()=>Invoke((Button)Customers.FindName("NextPage")),()=>page.Text.StartsWith("2 /") && rows.Items.Count==50);
                await Measure(size,"search",()=>search.Text="P15-000001",()=>rows.Items.Count==1 && ((DirectoryRow)((Grid)rows.Items[0]).Tag).Customer.Name=="P15-000001");
            }
        }finally{heart.Stop();}
    }
}
