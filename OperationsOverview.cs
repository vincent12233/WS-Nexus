using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace WSNexus;

public sealed partial class OperationsPage
{
    private enum OverviewQueue { Tasks, Review, Notices, Feed }
    private sealed record OverviewScope(int? Period,NoticeSelection Notices,string? ReviewAccount,string? FeedAccount);
    private static readonly OverviewScope AllQueues=new(null,new(),null,null);
    private OverviewScope overview=AllQueues;
    private OverviewQueue? requestedOverview,overviewDetail;
    private static readonly (string Label,string Icon,string Route,string Tab)[] OverviewPages=[
        ("到期跟进","Due","跟进任务","已到期"),("补档审核","Review","AI 智能中心","待审核"),
        ("群组提醒","Alert","通知","待处理"),("接收失败","Failure","采集任务","接收失败")];
    internal event Action? OverviewDetailOpened;
    private OverviewQueue lastOverviewCard;
    internal void FocusOverviewCard()
    {
        if(QueueCards.Children.Count>(int)lastOverviewCard && QueueCards.Children[(int)lastOverviewCard] is Button card)
            card.Focus(FocusState.Programmatic);
    }
    private void OpenOverviewQueue(OverviewQueue queue)
    {
        var page=OverviewPages[(int)queue];
        lastOverviewCard=queue;requestedOverview=queue;
        try{CenterPageRequested?.Invoke(CenterPage.Find(page.Route,page.Tab));}
        finally{requestedOverview=null;}
        OverviewDetailOpened?.Invoke();
    }
    private string QueueScopeText(OverviewQueue queue)=>queue switch{
        OverviewQueue.Tasks=>overview.Period is int i?TaskPeriods[i]:"今天到期及已逾期",
        OverviewQueue.Review=>overview.ReviewAccount??"全部普通账号",
        OverviewQueue.Feed=>overview.FeedAccount??"全部接收账号",
        _=>string.Join(" · ",new[]{overview.Notices.Account.Length==0?"全部群账号":overview.Notices.Account,
            overview.Notices.Group,overview.Notices.Kind,overview.Notices.Day}.Where(x=>x.Length>0))
    };

    private async Task FilterOverview()
    {
        var accounts=Store.Query("SELECT name,kind FROM account ORDER BY kind,name");
        ComboBox Accounts(string label,string? kind,string? current){
            var names=accounts.Where(r=>kind==null || r[1]==kind).Select(r=>r[0]).ToList();
            if(!string.IsNullOrEmpty(current) && !names.Contains(current))names.Add(current);
            var box=WorkspaceForms.Choice(label,["全部账号",..names]);box.SelectedIndex=names.IndexOf(current??"")+1;return box;
        }
        static string? AccountValue(ComboBox box)=>box.SelectedIndex>0?WorkspaceForms.Value(box):null;
        var period=WorkspaceForms.Choice("到期跟进","今天到期及已逾期","已逾期","今天到期");
        period.SelectedIndex=overview.Period+1??0;
        var notices=Accounts("群提醒账号","专用 WS",overview.Notices.Account);
        var group=WorkspaceForms.Text("群编号",overview.Notices.Group);
        var review=Accounts("补档审核账号","普通 WS",overview.ReviewAccount);
        var failed=Accounts("接收失败账号",null,overview.FeedAccount);
        await WorkspaceForms.Form(this,"筛选运营总览","应用",()=>{
            overview=new(period.SelectedIndex>0?period.SelectedIndex-1:null,overview.Notices with{Account=AccountValue(notices)??"",Group=group.Text.Trim()},
                AccountValue(review),AccountValue(failed));
        },period,notices,group,review,failed);
    }

    private void ShowQueues()
    {
        var counts=Store.QueueCounts(CrmStore.TaskQueue(TodayKey,false,true,overview.Period),
            CrmStore.ReviewQueue(true,overview.ReviewAccount),CrmStore.NoticeQueue(false,overview.Notices),CrmStore.FeedQueue(true,overview.FeedAccount));
        QueueCards.Children.Clear();
        for(int i=0;i<OverviewPages.Length;i++){
            var key=(OverviewQueue)i;var queue=OverviewPages[i];var countText=counts[i];var scopeText=QueueScopeText(key);
            // The first queue carries the Gradient hero surface so the page opens on its most urgent number.
            bool hero=i==0;
            var ink=hero?new SolidColorBrush(Microsoft.UI.Colors.White):(Brush)Application.Current.Resources["NexusContentBrush"];
            var sub=hero?new SolidColorBrush(Microsoft.UI.Colors.White):(Brush)Application.Current.Resources["NexusSecondaryContentBrush"];
            if(hero)sub.Opacity=.84;
            var body=new Grid {RowSpacing=8,Margin=new Thickness(16,13,16,13)};
            body.ColumnDefinitions.Add(new ColumnDefinition());
            body.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
            body.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
            body.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
            body.Children.Add(new TextBlock{Text=queue.Label,FontWeight=Microsoft.UI.Text.FontWeights.SemiBold,TextWrapping=TextWrapping.Wrap,Foreground=ink});
            var icon=new ModuleMark{Design=queue.Icon,Width=21,Height=21}.InTile(32);
            Grid.SetColumn(icon,1);body.Children.Add(icon);
            var count=new TextBlock{Text=countText,FontSize=30,Foreground=ink};
            Grid.SetRow(count,1);body.Children.Add(count);
            body.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
            var scope=new TextBlock{Text=scopeText,Style=(Style)Application.Current.Resources["WorkspaceCaption"],TextWrapping=TextWrapping.Wrap,Foreground=sub};
            Grid.SetRow(scope,2);Grid.SetColumnSpan(scope,2);body.Children.Add(scope);
            var frame=new Border{
                Background=(Brush)Application.Current.Resources[hero?"NexusHeroGradientBrush":"NexusSurfaceBrush"],
                BorderBrush=(Brush)Application.Current.Resources["NexusDividerBrush"],
                BorderThickness=hero?new Thickness(0):new Thickness(1),
                CornerRadius=(CornerRadius)Application.Current.Resources["NexusPanelRadius"],Child=body};
            var tile=new Button{Content=frame,HorizontalAlignment=HorizontalAlignment.Stretch,
                HorizontalContentAlignment=HorizontalAlignment.Stretch,Padding=new Thickness(0),
                Background=new SolidColorBrush(Microsoft.UI.Colors.Transparent),BorderThickness=new Thickness(0)};
            AutomationProperties.SetName(tile,queue.Label+"，"+countText+"，"+scopeText);
            tile.Click+=(_,_)=>OpenOverviewQueue(key);
            Grid.SetColumn(tile,i%2);Grid.SetRow(tile,i/2);QueueCards.Children.Add(tile);
        }
        ActionButton("筛选总览",Symbol.Filter,FilterOverview);
        if(overview!=AllQueues)ActionButton("清除筛选",Symbol.Clear,()=>Done(()=>overview=AllQueues));
        ActionButton("安排跟进",Symbol.Calendar,()=>WorkspaceForms.NewTask(this));
        ActionButton("业务登记",Symbol.Edit,()=>WorkspaceForms.NewEntry(this,Section.Stock));
    }
}
