using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;

namespace WSNexus;

internal sealed record TaskListFilter(string Text="",string From="",string Through="",bool Newest=false)
{
    internal string Caption => string.Join(" · ",new[]{Text,From.Length>0?"自 "+From:"",Through.Length>0?"至 "+Through:"",Newest?"日期倒序":""}.Where(s=>s.Length>0));
}

internal sealed record TaskDateChange(long Id,string OriginalDue);

internal sealed partial class CrmStore
{
    internal const int TaskPageSize=30;
    internal sealed record TaskPage(string[][] Rows,int Index,bool More);

    internal TaskPage ReadTaskPage(WorkQueue queue,TaskListFilter filter,int index,CancellationToken token=default)
    {
        var args=queue.Args.ToList();
        string source=queue.Source;
        string Param(string text){args.Add(text);return "$p"+(args.Count-1);}
        if(filter.Text.Length>0)
        {
            string term=Param(filter.Text);
            var fields=new List<string>{"title","name","phone","ref"};
            var terms=fields.Select(f=>$"instr(lower({f}),lower({term}))>0").ToList();
            var digits=string.Concat(filter.Text.Where(char.IsAsciiDigit));
            if(digits.Length>0 && filter.Text.All(c=>char.IsAsciiDigit(c)||"+()- .".Contains(c)))
                terms.Add($"instr(phone,{Param(digits)})>0");
            source+=" AND ("+string.Join(" OR ",terms)+")";
        }
        if(filter.From.Length>0)source+=" AND due>="+Param(filter.From);
        if(filter.Through.Length>0)source+=" AND due<="+Param(filter.Through);
        var parameters=args.ToArray();
        string sql="SELECT "+queue.Columns+" "+source+" ORDER BY "+(filter.Newest?"due DESC,id DESC":queue.Order);
        string[][] Read(int page)=>Query(token,sql+" LIMIT "+(TaskPageSize+1)+" OFFSET "+((long)page*TaskPageSize),parameters);
        index=Math.Max(index,0);
        var rows=Read(index);
        if(index>0 && rows.Length==0)
        {
            var count=int.Parse(Query(token,"SELECT COUNT(*) "+source,parameters).Single()[0],CultureInfo.InvariantCulture);
            index=Math.Min(index,Math.Max(0,count-1)/TaskPageSize);
            rows=Read(index);
        }
        return new(rows.Take(TaskPageSize).ToArray(),index,rows.Length>TaskPageSize);
    }

    internal void RescheduleTasks(IReadOnlyList<TaskDateChange> tasks,DateTime due)
    {
        if(tasks.Count is 0 or >TaskPageSize || tasks.Select(t=>t.Id).Distinct().Count()!=tasks.Count)
            throw new ArgumentException("请选择本页中互不重复的待办。");
        string day=due.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);
        Write(db=>{
            foreach(var task in tasks)
            {
                if(Run(db,"UPDATE task SET due=$p1 WHERE id=$p0 AND due=$p2 AND done=0 AND customer_id IN (SELECT id FROM current_customer)",task.Id,day,task.OriginalDue)!=1)
                    throw new InvalidOperationException($"待办 #{task.Id} 的日期、状态或客户已变化。本次调整未保存，请重新打开名单。");
                if(task.OriginalDue!=day)Audit(db,"调整跟进日期",$"{task.Id} · {task.OriginalDue} → {day}");
            }
        });
    }
}
