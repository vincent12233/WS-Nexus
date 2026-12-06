using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Threading.Tasks;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel.DataTransfer;
using Windows.System;
using Windows.UI.Core;

namespace WSNexus;

public sealed partial class CustomerCenter
{
    private MenuFlyout? tableMenu;
    private MenuFlyout TableContextMenu => tableMenu ??= CreateTableMenu();

    private static string RowKey(DirectoryRow row) =>
        row.Entry?.Reference ?? row.Customer.Id.ToString(CultureInfo.InvariantCulture);

    private static string[] DisplayValues(DirectoryRow row,bool expanded)
    {
        var c=row.Customer;
        if(expanded){
            var fields=c.MasterValues();
            return [..fields[..^3],fields[^1]];
        }
        if(row.Entry is not {} e)
            return [c.RawNumber,c.Number,c.Profession??"—",c.City??"—",c.Age?.ToString()??"—",c.Investment,c.Notes];
        string Money(long? minor)=>minor.HasValue?$"{e.Currency} {minor.Value/100m:N2}":"—";
        string[] values=[c.Name,c.Number,e.Detail,e.Date,e.Status];
        return e.Section==Section.Deposit?[..values,Money(e.AmountMinor),Money(e.ConfirmedMinor),e.LedgerSummary,e.Reference]:[..values,e.LedgerSummary,e.Reference];
    }

    private void SelectTableRow(DirectoryRow row,bool select)
    {
        if(select)State.SelectedRows[RowKey(row)]=row.Customer.Id;
        else State.SelectedRows.Remove(RowKey(row));
    }

    private void UpdateTableChecks()
    {
        foreach(var grid in RowList.Items.OfType<Grid>()){
            var first=grid.Children.FirstOrDefault();
            var check=first as CheckBox ?? (first as Grid)?.Children.OfType<CheckBox>().FirstOrDefault();
            if(check!=null)check.IsChecked=State.SelectedRows.ContainsKey(RowKey((DirectoryRow)grid.Tag));
        }
        UpdateCopy();
    }

    private void SelectTablePage(object sender,RoutedEventArgs e)
    {
        foreach(var grid in RowList.Items.OfType<Grid>())SelectTableRow((DirectoryRow)grid.Tag,true);
        UpdateTableChecks();
    }
    private void ClearTableSelection(object sender,RoutedEventArgs e)
    {
        State.SelectedRows.Clear();
        UpdateTableChecks();
    }
    private async void CopyTableSelection(object sender,RoutedEventArgs e)=>await CopyMarkedTableRows(false);

    private static DirectoryRow? FindTableRow(DependencyObject? target)
    {
        while(target!=null){
            if(target is Grid {Tag:DirectoryRow row})return row;
            target=VisualTreeHelper.GetParent(target);
        }
        return null;
    }

    private MenuFlyout CreateTableMenu()
    {
        var menu=new MenuFlyout();
        DirectoryRow? row=null;
        string? value=null;
        MenuFlyoutItem Action(string label,Action action){
            var item=new MenuFlyoutItem{Text=label};
            item.Click+=(_,_)=>action();
            menu.Items.Add(item);
            return item;
        }
        var field=Action("复制单元格",()=>{if(value!=null)SetTableClipboard(value);});
        Action("复制这行",()=>{if(row!=null)CopyTableRows([row],false);});
        Action("复制标准号码",()=>{if(row!=null)SetTableClipboard(row.Customer.Number);});
        menu.Items.Add(new MenuFlyoutSeparator());
        var mark=Action("勾选这行",()=>{
            if(row==null)return;
            SelectTableRow(row,!State.SelectedRows.ContainsKey(RowKey(row)));
            UpdateTableChecks();
        });
        int baseCommands=menu.Items.Count;
        menu.Opening+=(_,_)=>{
            while(menu.Items.Count>baseCommands)menu.Items.RemoveAt(menu.Items.Count-1);
            row=FindTableRow(menu.Target);
            value=(menu.Target as TextBlock)?.Text;
            foreach(var item in menu.Items.OfType<MenuFlyoutItem>())item.IsEnabled=row!=null;
            field.IsEnabled=row!=null && value!=null;
            if(row!=null && ReportScope==null){
                menu.Items.Add(new MenuFlyoutSeparator());
                AddRowCommands(menu,row);
            }
            mark.Text=row!=null && State.SelectedRows.ContainsKey(RowKey(row))?"取消勾选这行":"勾选这行";
        };
        return menu;
    }

    private async void TableKeyDown(object sender,KeyRoutedEventArgs e)
    {
        if(!InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control).HasFlag(CoreVirtualKeyStates.Down))return;
        if(e.Key==VirtualKey.A){e.Handled=true;SelectTablePage(sender,e);return;}
        if(e.Key!=VirtualKey.C)return;
        if(State.SelectedRows.Count>0){e.Handled=true;await CopyMarkedTableRows(false);}
        else if(FindTableRow(e.OriginalSource as DependencyObject) is {} row){e.Handled=true;CopyTableRows([row],false);}
        else if(RowList.SelectedItem is Grid {Tag:DirectoryRow selected}){e.Handled=true;CopyTableRows([selected],false);}
    }

    private async Task CopyMarkedTableRows(bool numbersOnly)
    {
        var readiness=DirectoryReady;
        await readiness;
        if(readiness!=DirectoryReady || !IsLoaded || State.SelectedRows.Count==0)return;
        var state=State;
        var category=section;
        var selected=state.SelectedRows.Keys.ToArray();
        var scope=ListScope;
        int sort=state.Sort;
        var store=CrmStore.Current;
        try{
            var rows=await Task.Run(()=>store.ReadTableSelection(category,selected,sort,scope));
            if(!IsLoaded || category!=section || readiness!=DirectoryReady || !selected.SequenceEqual(state.SelectedRows.Keys))return;
            if(rows.Length==0)return;
            if(numbersOnly)SetTableClipboard(string.Join(Environment.NewLine,rows.Select(r=>r.Customer.Number).Distinct()));
            else CopyTableRows(rows,true);
        }catch(Exception ex){await WorkspaceForms.Notice(this,"复制选中记录时出错："+ex.Message);}
    }

    private void CopyTableRows(DirectoryRow[] rows,bool includeHeader)
    {
        var lines=new List<string[]>();
        bool expanded=ExtendedMaster;
        if(includeHeader){
            var titles=Columns.Skip(expanded?0:3).Select(c=>c.Title).ToArray();
            if(!Ledger && !expanded)titles=["客户",..titles];
            lines.Add(Ledger?titles:[..titles,"热聊","VIP"]);
        }
        foreach(var row in rows){
            var fields=DisplayValues(row,expanded);
            if(!Ledger && !expanded)fields=[row.Customer.Name,..fields];
            lines.Add(Ledger?fields:[..fields,row.Customer.Active?"是":"否",row.Customer.Vip?"是":"否"]);
        }
        static string Quote(string s)=>s.IndexOfAny(['\t','\r','\n','"'])<0?s:"\""+s.Replace("\"","\"\"")+"\"";
        var text=string.Join("\r\n",lines.Select(line=>string.Join("\t",line.Select(Quote))));
        var html="<table>"+string.Concat(lines.Select(line=>"<tr>"+string.Concat(line.Select(s=>
            "<td style=\"mso-number-format:'\\@'\">"+WebUtility.HtmlEncode(s).ReplaceLineEndings("<br>")+"</td>"))+"</tr>"))+"</table>";
        SetTableClipboard(text,html);
    }

    private async void SetTableClipboard(string text,string? html=null)
    {
        try{
            var package=new DataPackage();
            package.SetText(text);
            if(html!=null)package.SetHtmlFormat(HtmlFormatHelper.CreateHtmlFormat(html));
            Clipboard.SetContent(package);
            Clipboard.Flush();
        }catch(Exception ex){await WorkspaceForms.Notice(this,"写入剪贴板时出错："+ex.Message);}
    }
}
