using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace WSNexus;

internal static partial class WorkspaceForms
{
    internal static async Task<int> ReschedulePage(FrameworkElement host,IReadOnlyList<ActivityItem> rows)
    {
        var date=new CalendarDatePicker{Header="新的跟进日期"};
        var choices=rows.Select(row=>new CheckBox{
            Content=row.Title+" · "+row.Detail.Replace("\n"," · "),
            Tag=new TaskDateChange(long.Parse(row.Key),row.DueDay!)
        }).ToArray();
        var list=new StackPanel();
        foreach(var choice in choices)list.Children.Add(choice);
        var count=new TextBlock();
        var (dialog,error)=BuildForm(host,"批量调整本页待办日期","保存改期",[date,count,list]);
        void Update()
        {
            int selected=choices.Count(c=>c.IsChecked==true);
            count.Text=$"已选 {selected} / 本页 {choices.Length} 项";
            dialog.IsPrimaryButtonEnabled=selected>0 && date.Date.HasValue;
        }
        foreach(var choice in choices){choice.Checked+=(_,_)=>Update();choice.Unchecked+=(_,_)=>Update();}
        date.DateChanged+=(_,_)=>Update();Update();
        int saved=0;
        dialog.PrimaryButtonClick+=async (_,args)=>{
            var deferral=args.GetDeferral();
            try
            {
                var changes=choices.Where(c=>c.IsChecked==true).Select(c=>(TaskDateChange)c.Tag).ToArray();
                var day=date.Date?.Date??throw new ArgumentException("请选择新的跟进日期。");
                await Task.Run(()=>CrmStore.Current.RescheduleTasks(changes,day));
                saved=changes.Count(c=>c.OriginalDue!=day.ToString("yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture));
            }
            catch(Exception ex){args.Cancel=true;error.Text=ex.GetBaseException().Message;error.StartBringIntoView();}
            finally{deferral.Complete();}
        };
        await dialog.ShowAsync();
        return saved;
    }
}
