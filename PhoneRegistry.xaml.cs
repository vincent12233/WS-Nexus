using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Number=WSNexus.CrmStore.RegistryNumber;

namespace WSNexus;

public sealed partial class PhoneRegistry:UserControl
{
    private const int PageSize=50;
    private int page,generation;
    private static readonly string[] headers=["号码","手机位置","编号","所属角色","渠道"];
    public PhoneRegistry(){InitializeComponent();}
    internal async void Refresh(){
        int ticket=++generation;
        string search=Search.Text.Trim();int current=page;
        try{
            var rows=await Task.Run(()=>CrmStore.Current.RegistryRows(search,current*PageSize,PageSize+1));
            if(ticket!=generation)return;
            if(rows.Length==0 && page>0){page--;Refresh();return;}
            Numbers.ItemsSource=rows.Take(PageSize).ToArray();
            Prev.IsEnabled=page>0;Next.IsEnabled=rows.Length>PageSize;
            EditButton.IsEnabled=DeleteButton.IsEnabled=false;
            Status.Text=rows.Length==0?"没有符合条件的号码":$"第 {page+1} 页 · 本页 {Math.Min(rows.Length,PageSize)} 条";
        }catch(Exception ex){if(ticket==generation)Status.Text=ex.GetBaseException().Message;}
    }
    private void SearchChanged(object sender,TextChangedEventArgs e){if(Status!=null){page=0;Refresh();}}
    private void Page(object sender,RoutedEventArgs e){page=Math.Max(0,page+(ReferenceEquals(sender,Next)?1:-1));Refresh();}
    private void SelectNumber(object sender,SelectionChangedEventArgs e){EditButton.IsEnabled=DeleteButton.IsEnabled=Numbers.SelectedItem is Number;}
    private async void Add(object sender,RoutedEventArgs e)=>await EditNumber(null);
    private async void Edit(object sender,RoutedEventArgs e){if(Numbers.SelectedItem is Number row)await EditNumber(row);}
    private async Task EditNumber(Number? row){
        var fields=headers.Select((h,i)=>new TextBox{Header=h,Text=row?.Fields()[i]??"",MaxLength=120}).ToArray();
        fields[0].PlaceholderText="+ 国际区号和号码";
        if(await WorkspaceForms.Form(this,row==null?"新增手机号":"编辑手机号","保存",()=>CrmStore.Current.SaveRegistry(
            [new(fields[0].Text,fields[1].Text,fields[2].Text,fields[3].Text,fields[4].Text)],row),fields)){page=0;Refresh();}
    }
    private async void Delete(object sender,RoutedEventArgs e){
        if(Numbers.SelectedItem is not Number row)return;
        if(await WorkspaceForms.Form(this,"删除这条手机号登记？","删除",()=>CrmStore.Current.DeleteRegistry(row),
            new TextBlock{Text=row.Phone})){Refresh();}
    }
    private async void Export(object sender,RoutedEventArgs e){
        try{string term=Search.Text.Trim();
            var rows=await Task.Run(()=>CrmStore.Current.RegistryRows(term,0,-1).Select(x=>x.Fields()).ToArray());
            await WorkspaceFiles.Export("手机号登记",headers,rows,WorkspaceFiles.PickPhoneDestination);
        }catch(Exception ex){await WorkspaceForms.Notice(this,ex.GetBaseException().Message);}
    }
    private async void Import(object sender,RoutedEventArgs e){
        try{
            var path=await WorkspaceFiles.Pick([..TabularFiles.InputTypes,".vcf"]);if(path==null)return;
            var result=await Task.Run(()=>{
                if(new FileInfo(path).Length>8*1024*1024)throw new InvalidDataException("单次导入限 8 MB。");
                var known=CrmStore.Current.RegistryRows("",0,-1).ToDictionary(x=>x.Phone);
                var seen=new HashSet<string>();var updates=new List<Number>();
                var add=new List<Number>();int duplicate=0,invalid=0,total=0;
                foreach(var row in TabularFiles.Read(path,phoneList:true)){
                    if(++total>10000)throw new InvalidDataException("单次导入限 10000 行。");
                    string Field(params string[] keys)=>keys.Select(k=>row.GetValueOrDefault(k,"")).FirstOrDefault(x=>x.Length>0)??"";
                    try{
                        var r=new Number(Field("号码","手机号","手机号码","标准号码","原始号码","phone","TEL").TrimStart('\''),Field("手机位置","设备"),Field("编号"),Field("所属角色","角色"),Field("渠道","接码渠道")).Validated();
                        if(!seen.Add(r.Phone)){duplicate++;continue;}
                        if(known.TryGetValue(r.Phone,out var old)){
                            r=r with {Device=r.Device.Length>0?r.Device:old.Device,Code=r.Code.Length>0?r.Code:old.Code,
                                Role=r.Role.Length>0?r.Role:old.Role,Channel=r.Channel.Length>0?r.Channel:old.Channel};
                            if(r==old){duplicate++;continue;}
                            updates.Add(old);
                        }
                        add.Add(r);
                    }catch(ArgumentException){invalid++;}
                }
                return (add,updates,duplicate,invalid);
            });
            string summary=$"新增 {result.add.Count-result.updates.Count} 条，更新 {result.updates.Count} 条，相同或重复 {result.duplicate} 条，无效 {result.invalid} 条。";
            if(result.add.Count==0){await WorkspaceForms.Notice(this,summary);return;}
            if(await WorkspaceForms.Form(this,"预览手机号导入","确认导入",()=>CrmStore.Current.SaveRegistry(result.add,expected:result.updates),
                new TextBlock{Text=summary,TextWrapping=TextWrapping.Wrap})){page=0;Refresh();}
        }catch(Exception ex){await WorkspaceForms.Notice(this,ex.GetBaseException().Message);}
    }
}
