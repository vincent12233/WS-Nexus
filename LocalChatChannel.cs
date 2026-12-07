using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Dispatching;

namespace WSNexus;

// Gives the workbench a counterpart without a paired phone: in a synthetic workspace a sent text
// moves through sent, delivered and read, the contact types, and an answer arrives. That makes the
// same send and receipt UI usable and testable end to end. Real device sessions never use this path.
internal static class LocalChatChannel
{
    // Demo workspaces answer by default; QA runs opt in explicitly so message counts stay predictable.
    internal static bool Forced {get;set;}
    internal static double Speed {get;set;}=1;
    internal static bool Enabled=>Forced || (CrmStore.DemoMode && !CrmQaWorkspace.Required);
    private static readonly Dictionary<(string Account,string Phone),CancellationTokenSource> flows=new();
    private static readonly Dictionary<(string Account,string Phone),bool> typing=new();
    private static readonly Dictionary<(string Account,string Phone),int> turns=new();
    private static DispatcherQueue? queue;

    internal static event Action<string,string,bool>? TypingChanged;
    internal static event Action<string,string>? MessageChanged;
    internal static bool IsTyping(string account,string phone)=>typing.GetValueOrDefault((account,phone));

    internal static void Reset()
    {
        foreach(var request in flows.Values)request.Cancel();
        flows.Clear();typing.Clear();turns.Clear();
        Forced=false;Speed=1;
    }

    // Called right after the bubble is queued.
    internal static void Accept(string account,string phone,string key)
    {
        if(!Enabled)return;
        queue??=DispatcherQueue.GetForCurrentThread();
        var owner=(account,phone);
        if(flows.TryGetValue(owner,out var prior))prior.Cancel();
        var request=new CancellationTokenSource();
        flows[owner]=request;
        _=Run(account,phone,key,request);
    }

    private static async Task Run(string account,string phone,string key,CancellationTokenSource request)
    {
        var token=request.Token;
        var owner=(account,phone);
        try{
            await Wait(400,token);
            await Change(()=>Advance(account,phone,key,ChatStatus.Sent));
            await Wait(600,token);
            await Change(()=>Advance(account,phone,key,ChatStatus.Delivered));
            await Wait(500,token);
            await Change(()=>Advance(account,phone,key,ChatStatus.Read));
            await Wait(600,token);
            await Change(()=>SetTyping(account,phone,true));
            await Wait(1400,token);
            await Change(()=>SetTyping(account,phone,false));
            await Wait(120,token);
            string reply=NextReply(account,phone);
            await Change(()=>{
                if(CrmStore.Current.AcceptPrivateText(account,phone,NewKey(),reply,false,DateTimeOffset.UtcNow.ToUnixTimeSeconds(),notify:true)>0)
                    MessageChanged?.Invoke(account,phone);
            });
        }
        catch(OperationCanceledException){}
        finally{
            if(flows.TryGetValue(owner,out var current) && ReferenceEquals(current,request))flows.Remove(owner);
            await Change(()=>SetTyping(account,phone,false));
            request.Dispose();
        }
    }

    // Everything that touches the store or raises UI events runs on the window's own thread.
    private static Task Change(Action action)
    {
        var done=new TaskCompletionSource();
        var target=queue;
        void RunHere(){try{action();}catch(Microsoft.Data.Sqlite.SqliteException){}catch(InvalidOperationException){}finally{done.TrySetResult();}}
        if(target==null || target.HasThreadAccess)RunHere();
        else if(!target.TryEnqueue(RunHere))done.TrySetResult();
        return done.Task;
    }

    private static Task Wait(int milliseconds,CancellationToken token)=>Task.Delay(Scale(milliseconds),token);

    private static int Scale(int milliseconds)=>Math.Max(1,(int)Math.Round(milliseconds*Speed));

    private static void Advance(string account,string phone,string key,string status)
    {
        if(CrmStore.Current.AdvanceMessageStatus(account,phone,key,status))MessageChanged?.Invoke(account,phone);
    }

    private static void SetTyping(string account,string phone,bool value)
    {
        var owner=(account,phone);
        if(typing.GetValueOrDefault(owner)==value)return;
        typing[owner]=value;
        TypingChanged?.Invoke(account,phone,value);
        if(!value)typing.Remove(owner);
    }

    private static string NewKey()=>Guid.NewGuid().ToString("N").ToUpperInvariant();

    private static string NextReply(string account,string phone)
    {
        // The answer follows the language the conversation is actually using.
        string? last=CrmStore.Current.Query("""
            SELECT body FROM message WHERE account=$p0 AND phone=$p1 AND body<>''
            ORDER BY at DESC,id DESC LIMIT 1
            """,account,phone).FirstOrDefault()?[0];
        bool chinese=last!=null && CrmStore.ContainsHan(last);
        bool question=last!=null && (last.Contains('?')||last.Contains('？')||
            last.Contains("吗",StringComparison.Ordinal)||last.Contains("could",StringComparison.OrdinalIgnoreCase)||
            last.Contains("can you",StringComparison.OrdinalIgnoreCase));
        var owner=(account,phone);
        int turn=turns.GetValueOrDefault(owner);
        turns[owner]=turn+1;
        string[] chineseReplies=question
            ?["我先确认一下，稍后回复你。","可以的，我看下时间再回你。","这个问题我整理清楚后发给你。"]
            :["收到，谢谢你。","好的，我这边确认一下。","明白，稍后回复你。","可以，按你说的来。"];
        string[] englishReplies=question
            ?["Let me check and get back to you.","Sure — I'll confirm the details and reply.","Good question. I'll look into it."]
            :["Got it, thanks.","Sounds good.","Understood — I'll follow up shortly.","That works for me."];
        var pool=chinese?chineseReplies:englishReplies;
        return pool[turn%pool.Length];
    }
}
