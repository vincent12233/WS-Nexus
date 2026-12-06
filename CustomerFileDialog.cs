using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace WSNexus;

internal static class CustomerFileDialog
{
    internal static async Task<bool> Open(FrameworkElement host,DirectoryView? current=null)
    {
        try{
            var category=WorkspaceForms.Choice("客户分类或台账",CrmStore.TransferNames);
            category.SelectedIndex=(int)(current?.Category??Section.Master);
            category.IsEnabled=current==null;
            var choices=current==null?new[]{"导出全部记录","导入文件","保存导入模板"}:
                new[]{"导出当前筛选结果","导出此名单全部记录","导入文件","保存导入模板"};
            var action=WorkspaceForms.Choice("操作",choices);
            var scope=current?.Scope;
            // A computed report does not own its members. Its import explicitly targets master profiles.
            string target=scope?.Dimension=="自定义分类"?"导入后加入当前自定义分类。":
                scope!=null?"此视图按条件生成。导入写入客户分类，符合条件的客户会出现在名单中。":"";
            var note=new TextBlock{Text="导出包含全部匹配行。入金逐笔列出币种、申报及核实金额。"+target,TextWrapping=TextWrapping.Wrap};
            if(!await WorkspaceForms.Form(host,"客户数据 · 导入与导出","继续",()=>{},category,action,note))return false;
            var section=(Section)category.SelectedIndex;
            var title=CrmStore.TransferNames[(int)section];
            var headers=CrmStore.TransferHeaders(section);
            var store=CrmStore.Current;
            string operation=WorkspaceForms.Value(action);
            if(operation.StartsWith("导出",StringComparison.Ordinal)){
                var view=operation=="导出当前筛选结果"?current!:new DirectoryView(section,"",0,current?.Sort??0,DirectoryFilters.Any,scope);
                await WorkspaceFiles.Export(title+"客户明细",headers,store.TransferRows(view));return false;
            }
            if(operation=="保存导入模板"){
                await WorkspaceFiles.Export(title+"导入模板",headers,[]);return false;
            }
            var path=await WorkspaceFiles.Pick(TabularFiles.InputTypes);if(path==null)return false;
            var rows=await Task.Run(()=>{
                if(new FileInfo(path).Length>64L*1024*1024)throw new InvalidDataException("单次导入限 64 MB，请分批处理。");
                var result=TabularFiles.Read(path).Take(100001).ToList();
                if(result.Count>100000)throw new InvalidDataException("单次导入限 10 万行，请分批处理。");
                return result;
            });
            var list=scope?.Dimension=="自定义分类"?scope.Bucket:null;
            var preview=await Task.Run(()=>store.ImportTable(section,rows,list,true));
            var details=new TextBlock{Text=Path.GetFileName(path)+"\n\n"+preview+
                "\n\n按号码识别客户，仅补全空字段。相同业务编号保留原单；没有编号的相同业务行合并。凭证文件名仅供查阅。",TextWrapping=TextWrapping.Wrap};
            if(!await WorkspaceForms.Form(host,"确认导入 · "+title,"导入",()=>{},details))return false;
            var committed=await Task.Run(()=>store.ImportTable(section,rows,list,false,preview));
            await WorkspaceForms.Notice(host,committed.ToString());return true;
        }catch(Exception ex){await WorkspaceForms.Notice(host,ex.Message);return false;}
    }
}
public sealed partial class AppShell
{
    private async void CustomerFilesClick(object sender,RoutedEventArgs e){
        if(await CustomerFileDialog.Open(this))MainCustomers.RefreshDirectory();
    }
}
public sealed partial class CustomerCenter
{
    private async void CustomerFilesClick(object sender,RoutedEventArgs e){
        if(await CustomerFileDialog.Open(this,CurrentView()))RefreshDirectory();
    }
}
public sealed partial class PrivateDesk
{
    private async void CustomerFilesClick(object sender,RoutedEventArgs e)=>await CustomerFileDialog.Open(this);
}
