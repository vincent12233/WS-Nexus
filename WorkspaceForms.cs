using System;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace WSNexus;

internal static partial class WorkspaceForms
{
    internal static TextBox Text(string header,string value="") => new(){Header=header,Text=value,MinWidth=240};
    internal static ComboBox Choice(string header,params string[] options)
    {
        var box=new ComboBox{Header=header,HorizontalAlignment=HorizontalAlignment.Stretch};
        foreach(var option in options)box.Items.Add(option);
        box.SelectedIndex=options.Length>0?0:-1;return box;
    }
    internal sealed class CustomerChoice : StackPanel
    {
        internal ComboBox Choices {get;}=new(){Header="关联主档",HorizontalAlignment=HorizontalAlignment.Stretch};
        private System.Threading.CancellationTokenSource? pending;
        internal CustomerChoice(int? selected,bool fixedCustomer=false)
        {
            Spacing=4;
            if(fixedCustomer){
                if(selected is not int id || CrmStore.Current.FindCustomer(id) is not {} customer)
                    throw new InvalidOperationException("当前主档不可用。");
                Children.Add(Choices);Populate([customer],id);Choices.IsEnabled=false;return;
            }
            var search=new TextBox{PlaceholderText="按姓名或号码查找客户"};Children.Add(search);Children.Add(Choices);
            var store=CrmStore.Current;
            var initial=store.ReadDirectory(Section.Master,"",0,0,0,30).Rows.Select(r=>r.Customer).ToList();
            if(selected.HasValue && initial.All(c=>c.Id!=selected) && store.FindCustomer(selected.Value) is {} match)initial.Insert(0,match);
            Populate(initial,selected);
            search.TextChanged+=async (_,_)=>{
                pending?.Cancel();using var request=new System.Threading.CancellationTokenSource();pending=request;
                var text=search.Text;Choices.IsEnabled=false;
                try{
                    await Task.Delay(140,request.Token);
                    var page=await Task.Run(()=>store.ReadDirectory(Section.Master,text,0,0,0,30,request.Token),request.Token);
                    if(!request.IsCancellationRequested)Populate(page.Rows.Select(r=>r.Customer),null);
                }catch(Exception) when(request.IsCancellationRequested){}
                finally{if(ReferenceEquals(pending,request)){pending=null;Choices.IsEnabled=true;}}
            };
            Unloaded+=(_,_)=>pending?.Cancel();
        }
        private void Populate(System.Collections.Generic.IEnumerable<Customer> customers,int? selected)
        {
            Choices.Items.Clear();
            foreach(var c in customers){
                var item=new ComboBoxItem{Content=(c.Name.Length>0?c.Name+" · ":"")+c.Number,Tag=c.Id};
                Choices.Items.Add(item);if(c.Id==selected)Choices.SelectedItem=item;
            }
            if(Choices.SelectedIndex<0 && Choices.Items.Count>0)Choices.SelectedIndex=0;
        }
    }
    internal static CustomerChoice People(int? id=null)=>new(id);
    internal static int Person(CustomerChoice field)=>field.Choices.IsEnabled && field.Choices.SelectedItem is ComboBoxItem {Tag:int id}?id:throw new ArgumentException("请选择匹配的客户主档。");
    internal static string Value(ComboBox box)=>box.SelectedItem?.ToString()??"";
    internal static Task Notice(FrameworkElement host,string message)=>ShowNotice(host,message);
    private static async Task ShowNotice(FrameworkElement host,string message)
    {await new ContentDialog{Title="操作提示",Content=message,CloseButtonText="关闭",XamlRoot=host.XamlRoot,RequestedTheme=host.ActualTheme}.ShowAsync();}
    private static (ContentDialog Dialog, TextBlock Error) BuildForm(FrameworkElement host,string title,string submit,UIElement[] fields)
    {
        var panel=new StackPanel{Spacing=10};
        foreach(var field in fields)panel.Children.Add(field);
        var error=new TextBlock{TextWrapping=TextWrapping.Wrap};
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetLiveSetting(error,Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
        panel.Children.Add(error);
        var dialog=new ContentDialog{Title=title,Content=new ScrollViewer{Content=panel,MaxHeight=460},PrimaryButtonText=submit,
            CloseButtonText="取消",XamlRoot=host.XamlRoot,RequestedTheme=host.ActualTheme};
        return (dialog,error);
    }
    internal static async Task<bool> Form(FrameworkElement host,string title,string submit,Action commit,params UIElement[] fields)
    {
        var (dialog,error)=BuildForm(host,title,submit,fields);
        dialog.PrimaryButtonClick+=(_,args)=>{try{commit();}catch(Exception ex){args.Cancel=true;error.Text=ex.Message;error.StartBringIntoView();}};
        return await dialog.ShowAsync()==ContentDialogResult.Primary;
    }

    internal static async Task<int?> NewCustomer(FrameworkElement host,string? phone=null,Action? validate=null)
    {
        var number=Text("原始号码（含国际区号）",phone??"");number.IsReadOnly=phone!=null;
        var name=Text("姓名或昵称（可选）");
        // A live hint keeps the operator from submitting a number only to be told it is already on file.
        var hint=new TextBlock{TextWrapping=TextWrapping.Wrap,Visibility=Visibility.Collapsed};
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetLiveSetting(hint,Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
        var (dialog,error)=BuildForm(host,"新建客户主档","建档",[number,hint,name]);
        int? saved=null, existing=null;
        System.Threading.CancellationTokenSource? lookup=null;
        void ClearDuplicate(){existing=null;dialog.SecondaryButtonText="";}
        string? Standard(string text)
        {
            try{return CrmStore.Normalize(text);}catch(ArgumentException){return null;}
        }
        void ShowExisting(Customer match)
        {
            existing=match.Id;
            dialog.SecondaryButtonText="打开已有档案";
            hint.Text="已有档案："+(match.Name.Length>0?match.Name+" · ":"")+match.Number+"，建档将改为打开原档案。";
        }
        number.TextChanging+=(_,_)=>{lookup?.Cancel();ClearDuplicate();error.Text="";hint.Text="";hint.Visibility=Visibility.Collapsed;};
        number.TextChanged+=async (_,_)=>{
            lookup?.Cancel();using var request=new System.Threading.CancellationTokenSource();lookup=request;
            try{
                if(Standard(number.Text) is not string normalized)return;
                hint.Text="标准号码 "+normalized;hint.Visibility=Visibility.Visible;
                await Task.Delay(120,request.Token);
                var match=await Task.Run(()=>CrmStore.Current.CustomerByPhone(normalized),request.Token);
                if(request.IsCancellationRequested)return;
                if(match!=null)ShowExisting(match);
            }
            catch(Exception) when(request.IsCancellationRequested){}
            finally{if(ReferenceEquals(lookup,request))lookup=null;}
        };
        dialog.Unloaded+=(_,_)=>lookup?.Cancel();
        if(phone!=null && Standard(phone) is string fixedNumber && CrmStore.Current.CustomerByPhone(fixedNumber) is {} onFile)
            ShowExisting(onFile);
        dialog.PrimaryButtonClick+=(_,args)=>{
            try
            {
                validate?.Invoke();
                saved=CrmStore.Current.AddCustomer(phone??number.Text,name.Text);
            }
            catch(Exception ex)
            {
                args.Cancel=true;
                error.Text=ex.Message;
                if(phone==null && ex is CrmStore.ExistingCustomerException duplicate)
                {
                    existing=duplicate.CustomerId;
                    dialog.SecondaryButtonText="打开已有档案";
                }
                error.StartBringIntoView();
            }
        };
        dialog.SecondaryButtonClick+=(_,args)=>{
            try
            {
                if(existing is int id && CrmStore.Current.FindCustomer(id) is {} current &&
                    current.Number==CrmStore.Normalize(number.Text))
                {
                    saved=id;
                    return;
                }
                dialog.SecondaryButtonText="";
                error.Text="该客户档案已不可用，请重新核对号码。";
            }
            catch(Exception ex){error.Text=ex.Message;}
            args.Cancel=true;
        };
        var result=await dialog.ShowAsync();
        return result==ContentDialogResult.None?null:saved;
    }
    internal static Task<bool> EditEntryStatus(FrameworkElement host,Entry entry)=>LedgerEditor.Edit(host,entry.CustomerId,entry.Section,entry);

    internal static async Task NewEntry(FrameworkElement host,Section initial,int? customer=null)
    {
        var person=People(customer);var kind=Choice("业务类型",LedgerCatalog.Names);
        kind.SelectedIndex=(int)initial-(int)Section.Stock;
        int owner=0;
        if(!await Form(host,"选择登记客户","继续",()=>owner=Person(person),person,kind))return;
        await EditCustomerLedger(host,owner,(Section)(3+kind.SelectedIndex));
    }
    internal static async Task<bool> EditCustomerLedger(FrameworkElement host,int owner,Section section)
    {
        Entry? existing=null;
        if(section is Section.Registration or Section.Account){
            var rows=CrmStore.Current.SingleLedgerRows(owner,section);
            if(rows.Length>0){
                var choices=Choice("已有登记",rows.Select(r=>r[1]+" · "+r[2]+" · "+r[0]).ToArray());
                var notice=new TextBlock{Text="此客户已有"+LedgerCatalog.Name(section)+"登记。继续将编辑选中的原记录，并保留业务编号和修订历史。",TextWrapping=TextWrapping.Wrap};
                if(!await Form(host,"已有"+LedgerCatalog.Name(section)+"登记","继续编辑原记录",()=>{},notice,choices))return false;
                existing=CrmStore.Current.FindEntry(rows[choices.SelectedIndex][0])??throw new InvalidOperationException("登记已变化。");
            }
        }
        return await LedgerEditor.Edit(host,owner,section,existing);
    }
    internal static decimal ParseConfirmed(string text) =>
        decimal.TryParse(text,NumberStyles.Number,CultureInfo.CurrentCulture,out var value) ? value :
        throw new ArgumentException("请输入有效的核实金额。");
    internal static async Task<bool> FollowUp(FrameworkElement host,int customer,long? task=null,string? reference=null,ChatVisitSource? conversation=null)
    {
        var who=CrmStore.Current.FindCustomer(customer)??throw new InvalidOperationException("客户已封存或不存在。");
        var outcome=Choice("回访结果",CrmStore.FollowUpOutcomes);
        var note=Text("沟通记录");note.AcceptsReturn=true;note.TextWrapping=TextWrapping.Wrap;note.MaxLength=2000;
        var schedule=new CheckBox{Content="安排下次跟进"};
        var next=Text("下次跟进事项");next.MaxLength=120;
        var date=new CalendarDatePicker{Header="下次跟进日期",Date=DateTimeOffset.Now.AddDays(1)};
        var fields=new StackPanel{Spacing=8,Visibility=Visibility.Collapsed};
        fields.Children.Add(next);fields.Children.Add(date);
        schedule.Checked+=(_,_)=>fields.Visibility=Visibility.Visible;
        schedule.Unchecked+=(_,_)=>fields.Visibility=Visibility.Collapsed;
        var caption=who.Name+"  "+who.Number;
        if(task is long id)
        {
            var title=CrmStore.Current.Query("SELECT t.title,l.ref FROM task t LEFT JOIN task_entry l ON l.task_id=t.id WHERE t.id=$p0 AND t.customer_id=$p1 AND t.done=0",id,customer).SingleOrDefault();
            if(title==null)throw new InvalidOperationException("此待办已变化，请刷新。");
            if(reference==null && title[1].Length>0)reference=title[1];
            caption+="\n保存后完成本次任务 · "+title[0];
        }
        if(conversation!=null)caption+="\n来源私聊 · "+conversation.Account+" · "+conversation.Phone;
        if(reference!=null)caption+="\n关联原单 · "+reference;
        return await Form(host,"登记回访","保存回访",()=>CrmStore.Current.RecordFollowUp(customer,task,Value(outcome),note.Text,
            schedule.IsChecked==true?next.Text:"",schedule.IsChecked==true?date.Date?.Date??throw new ArgumentException("请选择下次跟进日期。"):null,reference,conversation),
            new TextBlock{Text=caption,TextWrapping=TextWrapping.Wrap},outcome,note,schedule,fields);
    }

    internal static async Task NewTask(FrameworkElement host,int? customer=null,bool fixedCustomer=false,string? reference=null)
    {
        var person=new CustomerChoice(customer,fixedCustomer);
        var subject=Text("跟进事项");
        var date=new CalendarDatePicker{Header="跟进日期",Date=DateTimeOffset.Now};
        await Form(host,"安排跟进","保存任务",()=>CrmStore.Current.AddTask(fixedCustomer?customer!.Value:Person(person),subject.Text,
            date.Date?.Date??throw new ArgumentException("请选择跟进日期。"),reference),person,new TextBlock{Text="关联原单 · "+reference,Visibility=reference==null?Visibility.Collapsed:Visibility.Visible},subject,date);
    }
    internal static async Task<bool> EditProfile(FrameworkElement host,Customer c)
    {
        var name=Text("姓名或昵称",c.Name);var city=Text("城市",c.City??"");var profession=Text("职业",c.Profession??"");
        var age=Text("年龄",c.Age?.ToString()??"");var years=Text("投资年限",c.Years?.ToString()??"");
        var investor=Choice("是否股民","未知","是","否");investor.SelectedIndex=c.Investor switch {true=>1,false=>2,_=>0};
        int? Number(TextBox box){if(string.IsNullOrWhiteSpace(box.Text))return null;
            return int.TryParse(box.Text,out int n)&&n>=0&&n<=120?n:throw new ArgumentException(box.Header+"需填写 0 至 120 的整数。");}
        return await Form(host,"编辑客户资料","保存",()=>CrmStore.Current.SaveCustomer(c,c with{
            Name=name.Text.Trim(),City=string.IsNullOrWhiteSpace(city.Text)?null:city.Text.Trim(),
            Profession=string.IsNullOrWhiteSpace(profession.Text)?null:profession.Text.Trim(),
            Age=Number(age),Years=Number(years),Investor=investor.SelectedIndex switch{1=>true,2=>false,_=>null}
        }),name,profession,city,age,investor,years);
    }
}

