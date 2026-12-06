using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace WSNexus;

public sealed partial class OperationsPage
{
    private sealed record TaskDeskView(TaskListFilter Filter,int Page=0)
    {
        internal TaskDeskView():this(new TaskListFilter(),0){}
    }
    private bool resetTaskCursor;
    private TaskDeskView taskView=new();
    private TaskDeskView? requestedTaskView;
    private (string Key,int Index)? requestedTaskSelection;
    private CancellationTokenSource? taskRead;
    internal Task TaskListReady {get;private set;}=Task.CompletedTask;

    private void CancelTaskRead()
    {
        taskRead?.Cancel();
        taskRead=null;
    }

    private async Task RenderTaskDesk()
    {
        var view=taskView;
        var selection=requestedTaskSelection;
        var previous=selection?.Key??(resetTaskCursor?null:(Items.SelectedItem as ActivityItem)?.Key);
        int fallback=selection?.Index??(resetTaskCursor?0:Items.SelectedIndex);
        resetTaskCursor=false;
        bool finished=tab=="已完成";
        var queue=CrmStore.TaskQueue(TodayKey,finished,tab=="已到期",taskScope.Period,taskScope.Day,chatTaskScope?.Phone,taskEntry?.Reference,taskRun?.Task);
        using var read=new CancellationTokenSource();
        taskRead=read;
        TaskPrevious.IsEnabled=TaskNext.IsEnabled=false;
        TaskClear.Visibility=view.Filter==new TaskListFilter()?Visibility.Collapsed:Visibility.Visible;
        try
        {
            CrmStore.TaskPage page;
            if(view.Page==0 && view.Filter==new TaskListFilter())
            {
                // Existing route and deep-link callers select a row immediately on the default indexed first page.
                page=Store.ReadTaskPage(queue,view.Filter,0,read.Token);
            }
            else
            {
                Items.ItemsSource=null;
                Summary.Text="正在读取待办…";TaskPageLabel.Text="";
                page=await Task.Run(()=>Store.ReadTaskPage(queue,view.Filter,view.Page,read.Token),read.Token);
            }
            if(read.IsCancellationRequested)return;
            taskView=view with{Page=page.Index};
            var rows=page.Rows.Select(r=>new ActivityItem(r[0],r[1],r[2]+"   ·   "+r[3]+"   "+r[4]+(r[5].Length==0?"":"\n原单 · "+r[5]))
                {DueDay=r[2],EntryReference=r[5].Length==0?null:r[5]}).ToList();
            Summary.Text="";
            TaskCommands(rows,finished);
            if(!finished && rows.Count>1)ActionButton("批量改期",Symbol.Calendar,async ()=>{
                int changed=await WorkspaceForms.ReschedulePage(this,rows);
                if(changed>0)Notify($"已调整 {changed} 项待办的日期。");
            });
            if(overviewDetail is {} queueOrigin)Summary.Text="运营总览 · "+QueueScopeText(queueOrigin);
            Summary.Text=string.Join(" · ",new[]{Summary.Text,view.Filter.Caption,rows.Count==0?"暂无符合条件的待办":$"本页 {rows.Count} 项"}.Where(s=>s.Length>0));
            TaskPageLabel.Text=$"第 {page.Index+1} 页";
            TaskPrevious.IsEnabled=page.Index>0;TaskNext.IsEnabled=page.More;
            Items.ItemsSource=rows;
            if(rows.Count>0){
                Items.SelectedItem=rows.FirstOrDefault(r=>r.Key==previous)??rows[Math.Clamp(fallback,0,rows.Count-1)];
                if(selection.HasValue)Items.ScrollIntoView(Items.SelectedItem);
            }
            ShowReader();
        }
        catch(Exception) when(read.IsCancellationRequested){}
        catch(Exception error)
        {
            Items.ItemsSource=null;Commands.PrimaryCommands.Clear();TaskPageLabel.Text="";
            Summary.Text="待办名单读取失败";Notify(error.GetBaseException().Message,true);
            ActionButton("重新读取",Symbol.Refresh,()=>Task.CompletedTask);
        }
        finally{if(ReferenceEquals(taskRead,read))taskRead=null;}
    }

    private void MoveTaskPage(object sender,RoutedEventArgs e)
    {
        resetTaskCursor=true;
        int step=ReferenceEquals(sender,TaskNext)?1:-1;
        taskView=taskView with{Page=Math.Max(0,taskView.Page+step)};Render();
    }

    private void ClearTaskListFilter(object sender,RoutedEventArgs e){resetTaskCursor=true;taskView=new();Render();}

    private async void FilterTaskList(object sender,RoutedEventArgs e)
    {
        var from=taskView.Filter;
        var text=WorkspaceForms.Text("任务、客户、号码或原单",from.Text);
        CalendarDatePicker Day(string title,string value)=>new(){Header=title,
            Date=value.Length>0?new DateTimeOffset(DateTime.ParseExact(value,"yyyy-MM-dd",CultureInfo.InvariantCulture)):null};
        var start=Day("到期日期从",from.From);var end=Day("到期日期至",from.Through);
        var order=WorkspaceForms.Choice("排序","较早到期在前","较晚到期在前");order.SelectedIndex=from.Newest?1:0;
        TaskListFilter? result=null;
        try
        {
            if(!await WorkspaceForms.Form(this,"筛选跟进名单","应用",()=>{
                if(start.Date?.Date>end.Date?.Date)throw new ArgumentException("结束日期应等于或晚于开始日期。");
                result=new(text.Text.Trim(),start.Date?.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture)??"",
                    end.Date?.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture)??"",order.SelectedIndex==1);
            },text,start,end,order))return;
            if(module=="跟进任务" && result!=null){resetTaskCursor=true;taskView=new(result);Render();}
        }
        catch(Exception ex){Notify(ex.GetBaseException().Message,true);}
    }
}
