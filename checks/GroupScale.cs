using System.Diagnostics;
using System.Text.Json;
using WSNexus;

internal static class GroupScale
{
    internal static int Run()
    {
        CrmQaWorkspace.Evidence(Environment.CurrentDirectory);
        var s=new CrmStore(CrmQaWorkspace.Data,true);
        var watch=Stopwatch.StartNew();using var process=Process.GetCurrentProcess();
        var rows=new List<object>();int completed=0;
        static int Owner(int group)=>group<100?group%10:group%30;
        foreach(var stage in new[]{(10,100,10000),(30,1000,100000),(50,1000,1000000)})
        {
            var at=DateTimeOffset.UtcNow;var sw=Stopwatch.StartNew();var cpu=process.TotalProcessorTime;
            var batches=new List<double>();
            for(int i=0;i<stage.Item1;i++){
                string name="测试专用-"+i;
                if(s.Query("SELECT 1 FROM account WHERE name=$p0",name).Length==0)s.AddAccount(name,"专用 WS");
            }
            for(int i=0;i<stage.Item2;i++){
                string account="测试专用-"+Owner(i),group="规模群-"+i;
                if(s.Query("SELECT 1 FROM group_title WHERE account=$p0 AND group_id=$p1",account,group).Length==0)s.SetGroup(account,group,group,false);
            }
            while(completed<stage.Item3){
                var batch=Enumerable.Range(completed,Math.Min(250,stage.Item3-completed)).Select(n=>{
                    int group=n%stage.Item2;
                    bool member=n%20==0;
                    return new CrmStore.GroupInput("测试专用-"+Owner(group),"规模群-"+group,"scale-"+n,
                        member?(n%40==0?"进群":"退群"):"来源状态",at,Phone:member?"+1212"+(1000000+n/40).ToString("D7"):"",Value:member?"":"正常");
                }).ToArray();
                var timer=Stopwatch.StartNew();s.ApplySyntheticBatch(batch);batches.Add(timer.Elapsed.TotalMilliseconds);completed+=batch.Length;
            }
            process.Refresh();batches.Sort();
            var dbCount=long.Parse(s.Query("SELECT COUNT(*) FROM group_inbox WHERE state='已处理' AND source='合成模拟'")[0][0]);
            if(dbCount!=completed)throw new InvalidOperationException("事件总数不符");
            rows.Add(new{accounts=int.Parse(s.Query("SELECT count(*) FROM account WHERE name LIKE '测试专用-%'")[0][0]),groups=int.Parse(s.Query("SELECT count(*) FROM group_title WHERE group_id LIKE '规模群-%'")[0][0]),events=completed,stageSeconds=sw.Elapsed.TotalSeconds,
                totalSeconds=watch.Elapsed.TotalSeconds,eventsPerSecond=(stage.Item3-(rows.Count==0?0:rows.Count==1?10000:100000))/sw.Elapsed.TotalSeconds,
                batchSize=250,batchP50Ms=batches[batches.Count/2],batchP95Ms=batches[(int)(batches.Count*.95)],databaseBytes=new FileInfo(s.DatabasePath).Length,
                workingSet=process.WorkingSet64,managed=GC.GetTotalMemory(false),cpuSeconds=(process.TotalProcessorTime-cpu).TotalSeconds});
            File.WriteAllText("group-scale.json",JsonSerializer.Serialize(rows));Console.WriteLine($"{completed} confirmed events");
        }
        return 0;
    }
}
