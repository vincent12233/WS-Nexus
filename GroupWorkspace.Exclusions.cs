using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace WSNexus;

public sealed partial class GroupWorkspace
{
    private async void ManageExclusions(object sender,RoutedEventArgs args)
    {
        var account=Account;
        if(account.Length==0)return;
        var store=CrmStore.Current;
        var list=new ListView{Height=145,SelectionMode=ListViewSelectionMode.Multiple};
        var input=new TextBox{Header="添加国际号码，每行一个",AcceptsReturn=true,Height=86};
        var load=new Button{Content="选择通讯录文件"};
        var remove=new Button{Content="移除选中号码",IsEnabled=false};
        var status=new TextBlock{TextWrapping=TextWrapping.Wrap};
        var actions=new StackPanel{Orientation=Orientation.Horizontal,Spacing=8};
        actions.Children.Add(load);actions.Children.Add(remove);
        var body=new StackPanel{Spacing=8,MinWidth=300};
        body.Children.Add(new TextBlock{Text="白名单号码进群时跳过自动建档。已有档案继续记录群关系。",TextWrapping=TextWrapping.Wrap});
        foreach(var element in new UIElement[]{list,actions,input,status})body.Children.Add(element);
        var dialog=new ContentDialog{XamlRoot=XamlRoot,Title=account+" · 建档白名单",Content=body,PrimaryButtonText="添加有效号码",CloseButtonText="关闭"};
        CrmStore.ExclusionPreview? preview=null;
        void Preview()
        {
            preview=null;dialog.IsPrimaryButtonEnabled=false;
            try
            {
                preview=store.PreviewGroupExclusions(account,input.Text.Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries));
                status.Text=$"可添加 {preview.Add.Length} · 重复 {preview.Duplicate} · 无效 {preview.Invalid}";
                dialog.IsPrimaryButtonEnabled=preview.Add.Length>0;
            }
            catch(Exception ex){status.Text=ex.Message;}
        }
        void Refresh(){list.ItemsSource=store.GroupExclusions(account);Preview();}
        input.TextChanged+=(_,_)=>Preview();
        list.SelectionChanged+=(_,_)=>remove.IsEnabled=list.SelectedItems.Count>0;
        remove.Click+=(_,_)=>{
            try{store.ChangeGroupExclusions(account,list.SelectedItems.Cast<string>().ToArray(),false);Refresh();}
            catch(Exception ex){status.Text=ex.Message;}
        };
        load.Click+=async (_,_)=>{
            try
            {
                var path=await WorkspaceFiles.Pick(".txt",".csv",".tsv",".xlsx");
                if(path==null)return;
                var values=await Task.Run(()=>{
                    if(new FileInfo(path).Length>8*1024*1024)throw new InvalidDataException("请选择 8 MB 以内的通讯录。");
                    var rows=Path.GetExtension(path).Equals(".txt",StringComparison.OrdinalIgnoreCase)?File.ReadLines(path):WorkspaceFiles.ReadRows(path).Select(WorkspaceFiles.Phone);
                    var numbers=rows.Take(10001).ToArray();
                    if(numbers.Length>10000)throw new InvalidDataException("每批最多导入 10,000 行。");
                    if(numbers.All(string.IsNullOrWhiteSpace))throw new InvalidDataException("表格需要“号码”或“phone”等号码列。");
                    return string.Join(Environment.NewLine,numbers.Select(n=>string.IsNullOrWhiteSpace(n)?"（缺少号码）":n));
                });
                input.Text=values;
            }
            catch(Exception ex){status.Text=ex.Message;}
        };
        dialog.PrimaryButtonClick+=(_,e)=>{
            try{if(preview!=null)store.ChangeGroupExclusions(account,preview.Add,true);}
            catch(Exception ex){e.Cancel=true;status.Text=ex.Message;}
        };
        Refresh();
        await dialog.ShowAsync();
    }
}
