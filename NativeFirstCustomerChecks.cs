using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace WSNexus;

public sealed partial class AppShell
{
    private async Task CheckFirstCustomer(string docs)
    {
        var store=CrmStore.Current;
        if(CrmQaWorkspace.Root==null || store.WorkspaceKind!="普通" || store.DirectoryCounts()[0]!=0)
            throw new InvalidOperationException("首次建档专项需要空的隔离普通库。");
        var passed=new List<string>();
        void Verify(bool ok,string label)
        {
            if(!ok)throw new InvalidOperationException(label);
            passed.Add(label);
        }
        T Node<T>(string name) where T:FrameworkElement => (T)Customers.FindName(name);
        ContentDialog? Dialog()=>VisualTreeHelper.GetOpenPopupsForXamlRoot(XamlRoot).SelectMany(p=>Under<ContentDialog>(p.Child)).FirstOrDefault();
        async Task<ContentDialog> Start(Button button)
        {
            Invoke(button);
            await AwaitCenterState(()=>Dialog()!=null && Under<TextBox>(Dialog()!).Any(),"打开表单");
            return Dialog()!;
        }
        TextBox Field(ContentDialog dialog,string header)=>Under<TextBox>(dialog).Single(t=>Equals(t.Header,header));
        void Press(ContentDialog dialog,string caption)=>Invoke(Under<Button>(dialog).Single(b=>Equals(b.Content,caption)));
        async Task Closed()=>await AwaitCenterState(()=>Dialog()==null,"关闭原生表单");
        const string phoneField="原始号码（含国际区号）",nameField="姓名或昵称（可选）";
        var first=Node<Button>("EmptyCreate");
        var reset=Node<Button>("EmptyReset");
        NavigateModule("客户运营中心");await Customers.DirectoryReady;
        Verify(first.Visibility==Visibility.Visible && reset.Visibility==Visibility.Collapsed,"空普通库提供首次建档入口");
        await CaptureCenter(Path.Combine(docs,"首次建档.png"));
        var form=await Start(first);
        Press(form,"取消");await Closed();
        Verify(store.DirectoryCounts()[0]==0,"取消建档后仍为空库");
        form=await Start(first);
        Field(form,nameField).Text="首次录入甲";Field(form,phoneField).Text="123";
        Press(form,"建档");
        await AwaitCenterState(()=>Under<TextBlock>(form).Any(t=>t.Text=="请输入含 + 和国际区号的可靠号码。"),"号码校验");
        Verify(Dialog()==form && store.DirectoryCounts()[0]==0 && Field(form,nameField).Text=="首次录入甲","无效号码保留输入并阻止写入");
        Field(form,phoneField).Text="+1 (202) 555-0191";
        Press(form,"建档");await Closed();
        await AwaitCenterState(()=>Customers.DetailCustomerId.HasValue,"建档后打开主档");
        int firstId=Customers.DetailCustomerId!.Value;
        Verify(store.FindCustomer(firstId)?.Number=="+12025550191","首次建档直接打开已保存的客户");
        NavigateModule("业务管理");
        form=await Start(QuickIntake);
        Field(form,phoneField).Text="+1 (202) 555-0192";
        await AwaitCenterState(()=>Under<TextBlock>(form).Any(t=>t.Text.Contains("标准号码 +12025550192")),"标准号码预览");
        Verify(form.SecondaryButtonText=="","新号码不提供已有档案入口");
        Field(form,nameField).Text="首次录入乙";
        Press(form,"建档");await Closed();
        await AwaitCenterState(()=>Customers.Visibility==Visibility.Visible && Customers.DetailCustomerId!=firstId && Customers.DetailCustomerId.HasValue,"快速录入定位第二位客户");
        int secondId=Customers.DetailCustomerId!.Value;
        Verify(store.FindCustomer(secondId)?.Number=="+12025550192","跨中心快速录入定位第二位客户");
        form=await Start(Under<Button>(Customers).Single(b=>Equals(b.Content,"安排跟进")));
        Field(form,"跟进事项").Text="首次建档跟进";
        Press(form,"保存任务");await Closed();
        Verify(store.Query("SELECT customer_id FROM task WHERE title=$p0","首次建档跟进").Single()[0]==secondId.ToString(),"从新档案创建的跟进归属正确");
        var search=Node<TextBox>("SearchBox");
        search.Text="无此客户";
        await AwaitCenterState(()=>Node<ListView>("RowList").Items.Count==0 && Node<StackPanel>("EmptyState").Visibility==Visibility.Visible,"筛选结果呈现");
        Verify(reset.Visibility==Visibility.Visible && first.Visibility==Visibility.Collapsed,"无搜索匹配时提供清除筛选");
        form=await Start(Node<Button>("NewCustomerButton"));
        Field(form,phoneField).Text="+1 (202) 555-0191";Field(form,nameField).Text="不应覆盖姓名";
        await AwaitCenterState(()=>Under<TextBlock>(form).Any(t=>t.Text.StartsWith("已有档案：首次录入甲")),"输入号码即识别已有档案");
        Verify(form.SecondaryButtonText=="打开已有档案","重复号码无需提交即可打开原档案");
        Press(form,"建档");await AwaitCenterState(()=>form.SecondaryButtonText=="打开已有档案","重复号码提示");
        Verify(Under<TextBlock>(form).Any(t=>t.Text=="该标准号码已有主档。"),"提交重复号码仍给出原档案错误");
        Field(form,phoneField).Text="+12025550193";
        await AwaitCenterState(()=>form.SecondaryButtonText=="","更新重复号码操作");
        Verify(Dialog()==form && store.DirectoryCounts()[0]==2,"修改号码后撤销旧档案入口");
        Field(form,phoneField).Text="+12025550191";Press(form,"建档");
        await AwaitCenterState(()=>form.SecondaryButtonText=="打开已有档案","标准号码匹配同一客户");
        Press(form,"打开已有档案");await Closed();
        await AwaitCenterState(()=>Customers.DetailCustomerId==firstId,"打开原有客户");
        Verify(store.DirectoryCounts()[0]==2 && store.FindCustomer(firstId)?.Name=="首次录入甲" && search.Text=="无此客户","重复号码打开原档案，保留姓名、条数与原搜索");
        Invoke(reset);
        await AwaitCenterState(()=>search.Text=="" && Node<ListView>("RowList").Items.Count==2,"清除筛选后的名单呈现");
        Verify(search.Text=="" && Node<ListView>("RowList").Items.Count==2,"清除搜索恢复两位客户");
        foreach(var category in new[]{Section.Active,Section.Vip,Section.Stock})
        {
            Customers.Navigate(category);await Customers.DirectoryReady;
            Verify(first.Visibility==Visibility.Collapsed && reset.Visibility==Visibility.Collapsed && Node<TextBlock>("EmptyTitle").Text.Contains(Customers.CurrentCategory),"空分类提供对应提示 · "+Customers.CurrentCategory);
        }
        File.WriteAllText(Path.Combine(docs,"first-customer.json"),JsonSerializer.Serialize(new{workspace=store.WorkspaceKind,passed}));
    }
}
