using System;
using System.Linq;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace WSNexus;

public sealed partial class CustomerCenter
{
    private DirectoryView CurrentView()=>new(section,State.Query,State.Investor,State.Sort,State.Attribution,ListScope,State.LedgerState);

    private void UpdateEmptyDirectory()
    {
        bool filtered=State.Query.Length>0 || State.Investor!=0 || State.Attribution!=DirectoryFilters.Any || State.LedgerState!=null;
        bool first=!filtered && ListScope==null && section==Section.Master && totals[(int)Section.Master]==0;
        EmptyCreate.Visibility=first?Visibility.Visible:Visibility.Collapsed;
        EmptyReset.Visibility=filtered?Visibility.Visible:Visibility.Collapsed;
        (EmptyTitle.Text,EmptyHint.Text)=(first,filtered) switch
        {
            (true,_) => ("还没有客户档案","用一个含国际区号的号码建立主档，即可登记业务或安排跟进。"),
            (_,true) => ("没有匹配的客户","调整搜索或筛选条件后再查看。"),
            _ when ReportScope!=null => ("此名单暂无客户","此范围内的客户将在这里显示。"),
            _ when section==Section.Active => ("暂无热聊客户","在主档案表格右侧点亮火焰，即可在这里查看客户。"),
            _ when section==Section.Vip => ("暂无 VIP 客户","在主档案表格右侧点亮皇冠，即可在这里查看客户。"),
            _ => ("暂无"+CurrentCategory+"记录","在客户档案中登记相应业务后，记录会出现在这里。")
        };
    }

    private void ApplyDirectoryView(DirectoryView view)
    {
        if(editing is int previous)drafts[previous]=DetailNotes.Text;
        editing=null;original=null;selectedEntry=null;SetDetailsOpen(false);
        currentKey=null;
        var target=customList!=null && view.Category==Section.Master?State:states[(int)view.Category];
        target.LedgerState=view.LedgerState;target.Query=view.Query;target.Investor=view.Investor;target.Sort=view.Sort;
        target.Attribution=view.Attribution;target.Page=0;
        target.SelectedRows.Clear();
        if(section!=view.Category){Navigate(view.Category);return;}
        switching=true;
        try{if(Ledger)LedgerFilter.SelectedItem=view.LedgerState??"全部状态";SearchBox.Text=view.Query;InvestorFilter.SelectedIndex=view.Investor;SortRows.SelectedIndex=view.Sort;}
        finally{switching=false;}
        VerticalTable.ChangeView(null,0,null,true);
        RenderTable();
    }
    private void RefreshFilterSummary()
    {
        FilterSummary.Children.Clear();
        void Caption(string text)=>FilterSummary.Children.Add(new TextBlock{Text=text,Style=(Style)Resources["ColumnTitle"]});
        void Chip(string text,Action remove){
            var button=new Button{Content=text+" ×",Padding=new Thickness(6,2,6,2)};
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button,"移除筛选 "+text);
            button.Click+=(_,_)=>{remove();State.Page=0;RenderTable();};
            FilterSummary.Children.Add(button);
        }
        if(customList!=null)Caption(CurrentCategory);
        else if(ReportScope is {} scope)Caption(scope.Dimension+" · "+(scope.Bucket??"全部"));
        if(State.LedgerState!=null)Chip("状态 "+State.LedgerState,()=>LedgerFilter.SelectedIndex=0);
        if(State.Query.Length>0)Chip("搜索 "+State.Query,()=>SearchBox.Text="");
        if(State.Investor>0)Chip(((ComboBoxItem)InvestorFilter.SelectedItem).Content.ToString()!,()=>InvestorFilter.SelectedIndex=0);
        var filter=State.Attribution;
        if(filter.Channel.Length>0)Chip("渠道 "+filter.Channel,()=>State.Attribution=State.Attribution with{Channel=""});
        if(filter.Owner.Length>0)Chip("负责人 "+filter.Owner,()=>State.Attribution=State.Attribution with{Owner=""});
        if(filter.Assistant.Length>0)Chip("助理 "+filter.Assistant,()=>State.Attribution=State.Attribution with{Assistant=""});
        if(filter.FollowUp!=DirectoryFollowUp.Any)Chip(DirectoryFilters.FollowUpLabels[(int)filter.FollowUp],()=>State.Attribution=State.Attribution with{FollowUp=DirectoryFollowUp.Any});
        if(FilterSummary.Children.Count==0)Caption("无附加筛选");
    }

    private async void FilterAttribution(object sender,RoutedEventArgs e)
    {
        var view=CurrentView();var filter=view.Attribution;
        var channel=WorkspaceForms.Text("客户渠道",filter.Channel);
        var owner=WorkspaceForms.Text("负责人",filter.Owner);
        var assistant=WorkspaceForms.Text("跟进助理",filter.Assistant);
        var follow=WorkspaceForms.Choice("跟进情况",DirectoryFilters.FollowUpLabels);
        follow.SelectedIndex=(int)filter.FollowUp;
        if(await WorkspaceForms.Form(this,"筛选客户名单","应用筛选",()=>{},new TextBlock{Text="渠道与人员按完整名称匹配，留空表示全部。"},channel,owner,assistant,follow))
            ApplyDirectoryView(view with{Attribution=new(channel.Text.Trim(),owner.Text.Trim(),assistant.Text.Trim(),(DirectoryFollowUp)follow.SelectedIndex)});
    }
    private async void SaveDirectoryView(object sender,RoutedEventArgs e)
    {
        var view=CurrentView();
        var name=WorkspaceForms.Text("视图名称");
        await WorkspaceForms.Form(this,"保存当前视图","保存",()=>CrmStore.Current.AddDirectoryView(name.Text,view),name,
            new TextBlock{Text=DescribeView(view),TextWrapping=TextWrapping.Wrap});
    }
    private static string DescribeView(DirectoryView view)=>string.Join(" · ",new[]{Categories[(int)view.Category].Label,
        view.Query,new[]{"全部身份","股民","非股民","身份未知"}[view.Investor],
        new[]{"默认排序","号码升序","号码降序"}[view.Sort],view.Attribution.Caption}.Where(s=>s.Length>0));

    private async void ManageDirectoryViews(object sender,RoutedEventArgs e)
    {
        var views=CrmStore.Current.DirectoryViews().Where(v=>v.View.Scope==ListScope).ToArray();
        if(views.Length==0){await WorkspaceForms.Notice(this,"还没有已存视图。先筛选客户，再选择“保存当前视图”。");return;}
        var choices=new ComboBox{Header="选择名单视图",ItemsSource=views,SelectedIndex=0,HorizontalAlignment=HorizontalAlignment.Stretch};
        var description=new TextBlock{Text=DescribeView(views[0].View),TextWrapping=TextWrapping.Wrap};
        choices.SelectionChanged+=(_,_)=>{if(choices.SelectedItem is NamedDirectoryView v)description.Text=DescribeView(v.View);};
        var body=new StackPanel{Spacing=12};body.Children.Add(choices);body.Children.Add(description);
        var dialog=new ContentDialog{Title="已存视图",Content=body,PrimaryButtonText="应用视图",SecondaryButtonText="移除",CloseButtonText="取消",XamlRoot=XamlRoot,RequestedTheme=ActualTheme};
        var result=await dialog.ShowAsync();
        if(choices.SelectedItem is not NamedDirectoryView saved)return;
        if(result==ContentDialogResult.Primary)ApplyDirectoryView(saved.View);
        if(result==ContentDialogResult.Secondary)
            await WorkspaceForms.Form(this,"移除名单视图","确认移除",()=>CrmStore.Current.RemoveDirectoryView(saved),new TextBlock{Text=saved.Name});
    }
}
