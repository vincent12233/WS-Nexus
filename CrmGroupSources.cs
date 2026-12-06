using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace WSNexus;

internal sealed partial class CrmStore
{
    private interface IGroupEventSource { IEnumerable<GroupInput> Read(); }
    private sealed record FileGroupSource(string Account,JsonElement Row):IGroupEventSource
    {
        public IEnumerable<GroupInput> Read()
        {
            AllowedFields(Row,"type","group","id","event","at","phone","member","message","value","complete","phones","count","correlation");
            string Get(string key)=>Row.TryGetProperty(key,out var v)?v.GetString()??"":"";
            var phones=Row.TryGetProperty("phones",out var roster)?roster.EnumerateArray().Select(v=>v.GetString()??"").ToArray():null;
            if(Row.TryGetProperty("complete",out var declared) && declared.GetBoolean() &&
               (phones==null||!Row.TryGetProperty("count",out var total)||total.GetInt32()!=phones.Length))
                throw new InvalidDataException("完整名单与来源人数不符。");
            if(!Row.TryGetProperty("at",out var at)||!at.TryGetDateTimeOffset(out var when))throw new InvalidDataException("事件时间必须为 ISO 时间。");
            yield return new(Account,Get("group"),Get("id"),Get("event"),when,Get("phone"),Get("member"),Get("message"),Get("value"),
                Row.TryGetProperty("complete",out var flag)&&flag.GetBoolean(),phones,Get("correlation"));
        }
    }
    private sealed record SyntheticGroupSource(string Account,string Group,string Scenario,string Phone,string Message,int Count):IGroupEventSource
    {
        public IEnumerable<GroupInput> Read()
        {
            if(Count is <1 or >1000)throw new ArgumentException("每次模拟 1 至 1000 条。");
            var time=DateTimeOffset.UtcNow;var batch=Guid.NewGuid().ToString("N");
            for(int i=0;i<Count;i++)
            {
                string key=batch+"-"+i;
                string raw=Count==1?Phone:"+1202"+(6000000+i).ToString("D7");
                string type=Scenario switch {"批量进群" or "重复进群" or "乱序" or "重新进群" or "入队后中断"=>"进群","批量退群"=>"退群","不完整回执"=>"阅读回执",_=>Scenario};
                var item=new GroupInput(Account,Group,key,type,time,raw,Message:Message,Value:type=="阅读回执"?"已读":"",Correlation:batch);
                if(Scenario=="重新进群")yield return item with{Key=key+"-leave",Type="退群",At=time.AddSeconds(-1)};
                if(Scenario=="不完整回执")item=item with{Phone=""};
                if(Scenario=="乱序")yield return item with{Key=key+"-later",Type="退群",At=time.AddSeconds(1)};
                yield return item;
                if(Scenario=="重复进群")yield return item;
            }
        }
    }
    internal void ApplySyntheticBatch(GroupInput[] batch)
    {
        RequireSyntheticGroupSource();
        if(batch.Length>1000)throw new ArgumentException("请分批提交事件。");
        Write(db=>{foreach(var e in batch){long seq=EnqueueGroup(db,e,"合成模拟");ApplyQueued(db,seq);}});
    }
    internal (int Applied,int Failed,int Pending) Simulate(string account,string group,string scenario,string phone,string message,int count)
    {
        RequireSyntheticGroupSource();
        if(scenario=="恢复待处理")return(RecoverGroupEvents(),0,0);
        int applied=0,failed=0,pending=0;
        var ids=new HashSet<long>();
        foreach(var e in new SyntheticGroupSource(account,group,scenario,phone,message,count).Read())
        {
            long seq=QueueSynthetic(e);
            if(!ids.Add(seq))continue;
            if(scenario=="入队后中断"){pending++;continue;}
            if(ProcessGroupEvent(seq)=="已处理")applied++;else failed++;
        }
        return(applied,failed,pending);
    }
}
