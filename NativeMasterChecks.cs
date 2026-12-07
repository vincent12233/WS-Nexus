using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using MarkPath = Microsoft.UI.Xaml.Shapes.Path;

namespace WSNexus;

public sealed partial class AppShell
{
    private Grid PinnedRow(int customerId) => ((StackPanel)Customers.FindName("FlagRows")).Children
        .OfType<Grid>().Single(row=>Equals(row.Tag,customerId));

    private static Point ControlCenter(FrameworkElement control) =>
        control.TransformToVisual(null).TransformPoint(new Point(control.ActualWidth/2,control.ActualHeight/2));

    private ToggleButton VisibleFlag(int customerId,Section category)
    {
        var button=PinnedRow(customerId).Children.OfType<ToggleButton>().Single(b=>Equals(b.Tag,category));
        var center=ControlCenter(button);
        if (!VisualTreeHelper.FindElementsInHostCoordinates(center,this).Contains(button))
            throw new InvalidOperationException($"客户 {customerId} 的 {category} 图标无法直接点击：{center}");
        return button;
    }

    private static async Task NextPaint()
    {
        var signal=new TaskCompletionSource();
        void Frame(object? s,object e){CompositionTarget.Rendering-=Frame;signal.TrySetResult();}
        CompositionTarget.Rendering+=Frame;
        try{await signal.Task.WaitAsync(TimeSpan.FromSeconds(3));}finally{CompositionTarget.Rendering-=Frame;}
    }
    private async Task WaitForFlagLayout(int id)
    {
        await Customers.DirectoryReady;
        var deadline=DateTime.UtcNow.AddSeconds(4);
        Point? previous=null;
        while(DateTime.UtcNow<deadline){
            UpdateLayout();await NextPaint();
            var row=((StackPanel)Customers.FindName("FlagRows")).Children.OfType<Grid>().FirstOrDefault(r=>Equals(r.Tag,id));
            if(row?.Children.OfType<ToggleButton>().FirstOrDefault() is {IsLoaded:true,ActualWidth:>0} flag){
                var center=ControlCenter(flag);
                var flags=row.Children.OfType<ToggleButton>().ToArray();
                if(previous==center && flags.Length==2 && flags.All(b=>b.IsLoaded && b.ActualWidth>0 && b.ActualHeight>0 &&
                    VisualTreeHelper.FindElementsInHostCoordinates(ControlCenter(b),this).Contains(b)))return;
                previous=center;
            }
        }
        var panel=(StackPanel)Customers.FindName("FlagRows");
        var rowIds=string.Join(",",panel.Children.OfType<Grid>().Select(row=>row.Tag));
        throw new TimeoutException($"固定标记布局未完成，客户 {id} · 可见性 {Customers.Visibility}/{panel.Visibility} · 行 {rowIds} · 标记区 {panel.ActualWidth}×{panel.ActualHeight} · 最后位置 {previous} · 窗口 {ActualWidth}×{ActualHeight} · {Customers.DirectoryGeometry()} · 通知 {FeedNotice.ActualHeight:0.#} 顶栏 {TopBar.ActualHeight:0.#}");
    }
    private async Task CheckCustomerFlags()
    {
        var list=(ListView)Customers.FindName("RowList");
        var tabs=(Grid)Customers.FindName("CategoryTabs");
        var person=CrmStore.Current.Customers().First(c=>!c.Active && !c.Vip);
        void NavigateTo(Section category) => Invoke(tabs.Children.OfType<Button>().Single(b=>Equals(b.Tag,category)));
        bool Listed() => list.Items.Cast<Grid>().Any(row=>((DirectoryRow)row.Tag).Customer.Id==person.Id);
        ToggleButton Flag(Section category) => VisibleFlag(person.Id,category);
        void Toggle(Section category)
        {
            var peer=FrameworkElementAutomationPeer.CreatePeerForElement(Flag(category));
            ((IToggleProvider)peer.GetPattern(PatternInterface.Toggle)).Toggle();
        }
        foreach (var category in new[]{Section.Vip,Section.Active})
        {
            int before=CrmStore.Current.DirectoryCounts()[(int)category];
            await WaitForFlagLayout(person.Id);Toggle(category);
            await Customers.DirectoryReady;
            NavigateTo(category);
            await NextPaint();await WaitForFlagLayout(person.Id);
            if (!Listed() || Flag(category).IsChecked!=true || ((MarkPath)Flag(category).Content).Fill==null ||
                CrmStore.Current.DirectoryCounts()[(int)category]!=before+1) throw new InvalidOperationException("添加客户标记失败："+category);
            Toggle(category);
            await NextPaint();await Customers.DirectoryReady;UpdateLayout();
            if (Listed() || CrmStore.Current.DirectoryCounts()[(int)category]!=before) throw new InvalidOperationException("分类取消标记失败："+category);
            NavigateTo(Section.Master);
            await NextPaint();await WaitForFlagLayout(person.Id);
            var saved=CrmStore.Current.Customers().Single(c=>c.Id==person.Id);
            if (saved!=person || Flag(category).IsChecked!=false || ((MarkPath)Flag(category).Content).Fill!=null)
                throw new InvalidOperationException("取消标记后主档或图标状态错误："+category);
        }
    }

    private string[] HeaderTitles() => new[]{"TableHead","FlagHead"}
        .SelectMany(name=>((Grid)Customers.FindName(name)).Children.OfType<TextBlock>()).Select(t=>t.Text).ToArray();

    private async Task CheckMasterDirectory(string docs)
    {
        string[] expected=["客户","原始号码","标准号码","职业","所在城市","年龄","是否股民 / 投资年限","备注",
            "渠道","页面","助理","进群状态","客户阶段","热聊","VIP","群编号"];
        var folder=Directory.CreateDirectory(Path.Combine(docs,"master-sample")).FullName;
        var customers=CrmStore.Current.Customers();
        var rows=customers.Select(c=>c.MasterValues()).ToArray();
        PrimaryNav.SelectedItem=CustomerDestination;
        var scroll=(ScrollViewer)Customers.FindName("HorizontalTable");
        var columnToggle = (Microsoft.UI.Xaml.Controls.Primitives.ToggleButton)Customers.FindName("ExtendedColumns");
        await Customers.DirectoryReady;UpdateLayout();
        var basic = HeaderTitles();
        if (!basic.SequenceEqual(new[]{"选","#","头像","原始号码","标准号码","职业","所在城市","年龄","股民 / 投资年限","备注","热聊","VIP"}))
            throw new InvalidOperationException("客户主档默认列错误");
        if (RenderedNavigationMode != NavigationViewPaneDisplayMode.Top) throw new InvalidOperationException("Chromatic Pro 默认顶部");
        StylePicker.SelectedIndex = (int)ThemeId.FluentAurora;
        if (RenderedNavigationMode != NavigationViewPaneDisplayMode.Left) throw new InvalidOperationException("Fluent Aurora 默认侧边栏");
        StylePicker.SelectedIndex = (int)ThemeId.ChromaticPro;
        if (RenderedNavigationMode != NavigationViewPaneDisplayMode.Top) throw new InvalidOperationException("主题切换未恢复顶部");
        await Task.Delay(200);
        await CheckCustomerFlags();
        columnToggle.IsChecked = true;
        Customers.RefreshDirectory();
        var styleNames=new[]{"fluent-aurora","chromatic-pro","midnight-intelligence","midnight-sidebar"};
        for(int style=0;style<styleNames.Length;style++)
        {
            StylePicker.SelectedIndex=Math.Min(style,2);
            LayoutPicker.SelectedIndex=(int)(style is 0 or 3 ? NavigationLayout.Left : NavigationLayout.Top);
            scroll.ChangeView(0,null,null,true);
            await Task.Delay(650);UpdateLayout();
            bool side=style is 0 or 3;
            if(RenderedNavigationMode!=(side?NavigationViewPaneDisplayMode.Left:NavigationViewPaneDisplayMode.Top) ||
                ((Border)Customers.FindName("DetailPane")).Visibility!=Visibility.Visible || PrimaryNav.MenuItems.Count!=9)
                throw new InvalidOperationException("主档布局与定稿不一致");
            if(side && (SideRail.Visibility!=Visibility.Visible || Math.Abs(SideRail.ActualWidth-192)>1))
                throw new InvalidOperationException("侧栏宽度："+SideRail.ActualWidth);
            var titles=HeaderTitles();
            if(!titles.SequenceEqual([..expected[..^3],expected[^1],"热聊","VIP"]))throw new InvalidOperationException("主档列表表头与约定不一致");
            var rowList=(ListView)Customers.FindName("RowList");
            var visualRows=rowList.Items.Cast<Grid>().ToArray();
            if(visualRows.Length!=rows.Length)throw new InvalidOperationException("主档列表行数有误");
            for(int i=0;i<rows.Length;i++)
            {
                var visual=visualRows[i];
                if(visual.Children.Count==0)
                {
                    rowList.ScrollIntoView(visual,ScrollIntoViewAlignment.Leading);
                    var realization=System.Diagnostics.Stopwatch.StartNew();
                    while(visual.Children.Count==0)
                    {
                        if(realization.Elapsed.TotalSeconds>=4)
                            throw new TimeoutException($"主档第 {i+1} 行滚入后未绘制，主题 {styleNames[style]}");
                        await NextPaint();
                    }
                }
                var cells=visual.Children;
                var name=((Grid)cells[0]).Children.OfType<TextBlock>().Single().Text;
                var flags=PinnedRow(customers[i].Id).Children.OfType<ToggleButton>().Where(b=>b.Tag is Section).Select(b=>b.IsChecked==true ? "是" : "否");
                if(!cells.OfType<TextBlock>().Select(t=>t.Text).Prepend(name).Concat(flags).SequenceEqual([..rows[i][..^3],rows[i][^1],rows[i][^3],rows[i][^2]]))
                    throw new InvalidOperationException("主档显示值与库内数据不符，行 "+(i+1));
            }
            rowList.ScrollIntoView(visualRows[0],ScrollIntoViewAlignment.Leading);
            var rowScroller=Under<ScrollViewer>(rowList).First();
            rowScroller.ChangeView(null,0,null,true);
            ((ScrollViewer)Customers.FindName("VerticalTable")).ChangeView(null,0,null,true);
            int firstId=customers[0].Id;
            await WaitForFlagLayout(firstId);
            var hot=VisibleFlag(firstId,Section.Active);
            var vip=VisibleFlag(firstId,Section.Vip);
            var start=ControlCenter(vip);
            var hotStart=ControlCenter(hot);
            var rowStart=ControlCenter(visualRows[0]);
            if (Math.Abs(start.Y-rowStart.Y)>3) throw new InvalidOperationException($"标记与客户行未对齐: flags={start.Y}, data={rowStart.Y}, shell={visualRows[0].ActualHeight}, flagsTop={ControlCenter(PinnedRow(firstId)).Y}, nativeOffset={Under<ScrollViewer>((ListView)Customers.FindName("RowList")).First().VerticalOffset}, pinnedOffset={((ScrollViewer)Customers.FindName("VerticalTable")).VerticalOffset}");
            await SaveWindowImage(Path.Combine(folder,styleNames[style]+"-left.png"));
            scroll.ChangeView(scroll.ScrollableWidth,null,null,true);
            await Task.Delay(150);UpdateLayout();
            if(scroll.HorizontalOffset<=0)throw new InvalidOperationException("主档后半列不可横向浏览");
            double headOffset=((ScrollViewer)Customers.FindName("HeadScroll")).HorizontalOffset;
            if (Math.Abs(headOffset-scroll.HorizontalOffset)>2 ||
                Math.Abs(ControlCenter(VisibleFlag(firstId,Section.Vip)).X-start.X)>1 ||
                Math.Abs(ControlCenter(VisibleFlag(firstId,Section.Active)).X-hotStart.X)>1)
                throw new InvalidOperationException("资料横向滚动后表头或固定标记错位");
            var vertical=(ScrollViewer)Customers.FindName("VerticalTable");
            vertical.ChangeView(null,vertical.ScrollableHeight,null,true);
            await Task.Delay(80); UpdateLayout();
            int last=visualRows.Length-1;
            if(Math.Abs(ControlCenter(VisibleFlag(customers[last].Id,Section.Vip)).Y-ControlCenter(visualRows[last]).Y)>3)
                throw new InvalidOperationException("纵向滚动后标记错行");
            vertical.ChangeView(null,0,null,true);
            await Task.Delay(80);
            await SaveWindowImage(Path.Combine(folder,styleNames[style]+"-right.png"));
        }
        LayoutPicker.SelectedIndex=(int)NavigationLayout.Top;
        columnToggle.IsChecked = false;
        Customers.RefreshDirectory();
        NavigateModule("数据中心");
        await Task.Delay(120);
        var path=Path.Combine(folder,"客户主档案.csv");
        var destination=Operations.MasterCsvDestination;
        try
        {
            var finished=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            Operations.MasterCsvDestination=_=>{finished.SetResult(true);return Task.FromResult<string?>(path);};
            Invoke(((CommandBar)Operations.FindName("Commands")).PrimaryCommands.OfType<AppBarButton>().Single(b=>b.Label=="导出主档"));
            await finished.Task.WaitAsync(TimeSpan.FromSeconds(5));
            for(int i=0;i<100 && Operations.IsWorking;i++)await Task.Delay(50);
            var result=WorkspaceFiles.Read(path);
            if(result.Count!=rows.Length)throw new InvalidOperationException("主档 CSV 行数有误");
            for(int i=0;i<rows.Length;i++)
            {
                string Escape(string s)=>s.TrimStart().FirstOrDefault() is '=' or '+' or '-' or '@' ? "'"+s : s;
                if(!result[i].Keys.SequenceEqual(expected) || !expected.Select(k=>result[i][k]).SequenceEqual(rows[i].Select(Escape)))
                    throw new InvalidOperationException("主档 CSV 表头或数据有误，行 "+(i+1));
            }
        }
        finally { Operations.MasterCsvDestination=destination; }
    }
}
