using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Data.Pdf;
using Windows.Storage.Streams;

namespace WSNexus;

internal static class LedgerEditor
{
    internal static Func<Task<string?>> PickProof {get;set;}=()=>WorkspaceFiles.Pick(".pdf",".png",".jpg",".jpeg");
    internal static async Task<bool> Edit(FrameworkElement host,int owner,Section kind,Entry? original,string? requestedStatus=null)
    {
        var store=CrmStore.Current;
        if(original!=null){
            original=store.FindEntry(original.Reference);
            if(original==null || original.CustomerId!=owner || original.Section!=kind)throw new ArgumentException("这笔业务已不可用，请刷新名单。");
        }
        var who=store.FindCustomer(owner)??throw new ArgumentException("客户已封存。");
        var sheet=original==null?new LedgerSheet(0,new(),""):store.Sheet(original.Reference);
        string name=LedgerCatalog.Name(kind);
        string Value(string key)=>sheet.Fields.GetValueOrDefault(key,"");
        var title=WorkspaceForms.Text(kind switch{Section.Stock=>"标的名称（名称或代码至少一项）",Section.Registration=>"活动或项目名称",Section.Account=>"开户平台",_=>"业务摘要（可选）"},original?.Detail??"");
        var day=new CalendarDatePicker{Header="业务日期",Date=original==null?DateTimeOffset.Now:DateTime.ParseExact(original.Date,"yyyy-MM-dd",CultureInfo.InvariantCulture)};
        var status=WorkspaceForms.Choice(original==null?"业务状态":"新状态",LedgerCatalog.Statuses(kind));
        if(original!=null){if(!status.Items.Contains(original.Status))status.Items.Add(original.Status);status.SelectedItem=original.Status;}
        if(requestedStatus!=null)status.SelectedItem=requestedStatus;
        var content=new StackPanel{Spacing=10};
        void Add(UIElement field)=>content.Children.Add(field);
        Add(new TextBlock{Text=who.Name+" · "+who.Number+(original==null?"":"\n业务编号 "+original.Reference),TextWrapping=TextWrapping.Wrap,IsTextSelectionEnabled=true});
        Add(title);Add(day);Add(status);
        var amount=WorkspaceForms.Text("客户申报金额",(original?.AmountMinor/100m)?.ToString("0.00")??"");
        var currency=WorkspaceForms.Text("币种",original?.Currency??"USD");
        var confirmed=WorkspaceForms.Text("已核实金额",(original?.ConfirmedMinor/100m)?.ToString("0.00")??"");
        var difference=new TextBlock();
        if(kind==Section.Deposit){Add(amount);Add(currency);Add(confirmed);Add(difference);}
        var inputs=new Dictionary<string,Func<string>>();
        var controls=new Dictionary<string,FrameworkElement>();
        var missing=new TextBox{Header="新增待补项目（每行一项）",AcceptsReturn=true,TextWrapping=TextWrapping.Wrap};
        var checklist=new StackPanel();
        foreach(var key in CrmStore.LedgerFields(kind)){
            FrameworkElement control;
            if(key=="关联开户"){
                var accounts=store.SingleLedgerRows(owner,Section.Account);
                var choice=new ComboBox{Header=key,HorizontalAlignment=HorizontalAlignment.Stretch};
                choice.Items.Add(new ComboBoxItem{Content="未关联",Tag=""});
                string selected=original==null && accounts.Length==1?accounts[0][0]:Value(key);
                choice.SelectedIndex=0;
                foreach(var row in accounts){
                    var item=new ComboBoxItem{Content=row[1]+" · "+row[2]+" · "+row[0],Tag=row[0]};
                    choice.Items.Add(item);
                    if(row[0]==selected)choice.SelectedItem=item;
                }
                control=choice;inputs[key]=()=>(string)((ComboBoxItem)choice.SelectedItem).Tag;
            }else if(key=="资料状态"){
                var box=WorkspaceForms.Choice(key,"未核对","待补","齐备");
                box.SelectedItem=Value(key)==""?"未核对":Value(key);control=box;inputs[key]=()=>WorkspaceForms.Value(box);
            }else if(key=="回表日期"){
                string prior=Value(key);
                var date=new CalendarDatePicker{Header="实际收到表格的日期",MaxDate=DateTimeOffset.Now,
                    Date=DateTime.TryParse(prior!=""?prior:original?.Status=="已确认"?original.Date:"",out var saved)?new DateTimeOffset(saved):DateTimeOffset.Now};
                control=date;inputs[key]=()=>WorkspaceForms.Value(status)=="已确认"?date.Date?.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture)??throw new ArgumentException("请选择回表日期。"):"";
            }else if(key=="待补项目"){
                var panel=new StackPanel{Spacing=4};
                foreach(var item in Value(key).ReplaceLineEndings("\n").Split('\n',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries))
                    checklist.Children.Add(new CheckBox{Content=item});
                if(checklist.Children.Count>0)panel.Children.Add(new TextBlock{Text="勾选已补齐的项目"});
                panel.Children.Add(checklist);panel.Children.Add(missing);control=panel;
                inputs[key]=()=>string.Join("\n",checklist.Children.OfType<CheckBox>().Where(x=>x.IsChecked!=true).Select(x=>(string)x.Content)
                    .Concat(missing.Text.ReplaceLineEndings("\n").Split('\n',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries)).Distinct());
            }else{
                string value=Value(key);
                if(key=="报名渠道" && original==null)value=who.Attribution.Channel;
                if(key=="数量更正原因")value="";
                var box=WorkspaceForms.Text(key,value);box.MaxLength=2000;control=box;inputs[key]=()=>box.Text;
            }
            controls[key]=control;Add(control);
        }
        var duplicate=new CheckBox{Content="已核对相同流水号，确认为另一笔入金",Visibility=Visibility.Collapsed};
        if(kind==Section.Deposit)Add(duplicate);
        void DisplayConditions(){
            string selected=WorkspaceForms.Value(status);
            void Show(string key,bool show){if(controls.TryGetValue(key,out var field))field.Visibility=show?Visibility.Visible:Visibility.Collapsed;}
            Show("回表日期",selected=="已确认");
            Show("取消原因",selected=="已取消");Show("撤销原因",selected=="已撤销");
            Show("数量更正原因",Value("申报数量")!="");
            if(kind==Section.Account)Show("待补项目",inputs["资料状态"]()=="待补");
            confirmed.Visibility=difference.Visibility=selected=="已核实"?Visibility.Visible:Visibility.Collapsed;
            bool haveDeclared=decimal.TryParse(amount.Text,out var a);
            bool differs=decimal.TryParse(confirmed.Text,out var v) && haveDeclared && a!=v;
            difference.Text=differs?$"核实减申报：{v-a:N2} {currency.Text}":"";
            Show("差异原因",selected=="已核实" && differs);
        }
        status.SelectionChanged+=(_,_)=>DisplayConditions();
        if(kind==Section.Account)((ComboBox)controls["资料状态"]).SelectionChanged+=(_,_)=>DisplayConditions();
        amount.TextChanged+=(_,_)=>DisplayConditions();confirmed.TextChanged+=(_,_)=>DisplayConditions();
        if(kind==Section.Deposit)((TextBox)controls["外部流水号"]).TextChanged+=(_,_)=>{duplicate.IsChecked=false;duplicate.Visibility=Visibility.Collapsed;};
        DisplayConditions();
        LedgerProof? attachment=null;
        if(kind==Section.Deposit){
            var pick=new Button{Content="选择本地凭证"};
            var proofName=new TextBlock{Text=sheet.ProofName,TextWrapping=TextWrapping.Wrap};
            var preview=new Button{Content="查看凭证",IsEnabled=sheet.ProofName.Length>0};
            var picture=new Image{MaxHeight=340,HorizontalAlignment=HorizontalAlignment.Left};
            var pages=WorkspaceForms.Choice("凭证页码");pages.Visibility=Visibility.Collapsed;
            Add(pick);Add(proofName);Add(preview);Add(pages);Add(picture);
            byte[]? loaded=null;string filename="";
            async Task ShowPage(int index){
                if(loaded==null || index<0)return;
                using var data=new MemoryStream(loaded);using var stream=data.AsRandomAccessStream();
                var image=new BitmapImage();
                if(Path.GetExtension(filename).Equals(".pdf",StringComparison.OrdinalIgnoreCase)){
                    var pdf=await PdfDocument.LoadFromStreamAsync(stream);
                    if(index>=pdf.PageCount)return;
                    using var page=pdf.GetPage((uint)index);using var png=new InMemoryRandomAccessStream();
                    await page.RenderToStreamAsync(png);png.Seek(0);await image.SetSourceAsync(png);
                    if(pages.Items.Count!=pdf.PageCount){pages.Items.Clear();for(int i=1;i<=pdf.PageCount;i++)pages.Items.Add(i);}
                    if(pages.SelectedIndex!=index)pages.SelectedIndex=index;
                    pages.Visibility=pdf.PageCount>1?Visibility.Visible:Visibility.Collapsed;
                }else await image.SetSourceAsync(stream);
                picture.Source=image;
            }
            pages.SelectionChanged+=async (_,_)=>{try{await ShowPage(pages.SelectedIndex);}catch(Exception ex){proofName.Text=ex.Message;}};
            pick.Click+=async (_,_)=>{try{
                var path=await PickProof();if(path==null)return;
                CrmQaWorkspace.ValidateInputFile(path);
                using var file=File.OpenRead(path);
                if(file.Length is 0 or >10485760)throw new ArgumentException("请选择 10 MB 以内的凭证。");
                var bytes=new byte[(int)file.Length];await file.ReadExactlyAsync(bytes);
                var candidate=new LedgerProof(Path.GetFileName(path),bytes);CrmStore.ValidateProof(candidate);
                attachment=candidate;proofName.Text=candidate.Name;preview.IsEnabled=true;
                picture.Source=null;pages.Visibility=Visibility.Collapsed;
            }catch(Exception ex){proofName.Text=ex.Message;}};
            preview.Click+=async (_,_)=>{try{
                loaded=attachment?.Data??await Task.Run(()=>store.ProofBytes(original!.Reference));
                filename=attachment?.Name??sheet.ProofName;await ShowPage(0);
            }catch(Exception ex){proofName.Text="打开凭证失败："+ex.Message;}};
        }
        if(original!=null){
            var rows=store.Query("SELECT at,action,detail FROM history WHERE customer_id=$p0 AND (detail=$p1 OR instr(detail,$p1||' / ')=1) ORDER BY at DESC,id DESC",owner,original.Reference);
            var history=new StackPanel{Spacing=6};
            foreach(var row in rows)history.Children.Add(new TextBlock{Text=row[0]+" · "+row[1]+"\n"+row[2][original.Reference.Length..].TrimStart(' ','/'),TextWrapping=TextWrapping.Wrap,IsTextSelectionEnabled=true});
            if(rows.Length==0)history.Children.Add(new TextBlock{Text="暂无修订记录"});
            Add(new Expander{Header="本笔业务历史",Content=history});
        }
        return await WorkspaceForms.Form(host,original==null?name+"登记":"更新业务状态",original==null?"保存登记":"保存",()=>{
            DisplayConditions();
            var fields=inputs.Where(pair=>controls[pair.Key].Visibility==Visibility.Visible).ToDictionary(pair=>pair.Key,pair=>pair.Value());
            if(kind==Section.Account && fields.GetValueOrDefault("资料状态")=="待补" && fields.GetValueOrDefault("待补项目")=="" && checklist.Children.Count>0)fields["资料状态"]="齐备";
            try{store.SaveEntry(owner,kind,title.Text,WorkspaceForms.Value(status),day.Date?.Date??throw new ArgumentException("请选择日期。"),
                kind==Section.Deposit?WorkspaceForms.ParseConfirmed(amount.Text):null,currency.Text,
                kind==Section.Deposit && confirmed.Visibility==Visibility.Visible?WorkspaceForms.ParseConfirmed(confirmed.Text):null,fields,attachment,original,sheet.Version,duplicate.IsChecked==true);}
            catch(DuplicateTransferException){duplicate.Visibility=Visibility.Visible;throw;}
        },content);
    }
}
