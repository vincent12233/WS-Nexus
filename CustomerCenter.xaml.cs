using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Shapes;
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel.DataTransfer;
using Windows.UI;

namespace WSNexus;

public sealed partial class CustomerCenter : UserControl
{
    private sealed record Category(string Label, string Title, string Icon);
    private static readonly Category[] Categories =
    [
        new("主档案","客户主档案","Master"),
        new("热聊","热聊客户","Hot"),
        new("VIP","VIP 标签客户","Vip"),
        new("跟票","跟票台账","Stock"),
        new("报名","报名台账","Registration"),
        new("开户","开户台账","Account"),
        new("入金","入金台账","Deposit")
    ];
    internal sealed record Palette(uint Canvas, uint Surface, uint Band, uint Accent, uint Strong, double Radius, double RowHeight);
    internal static readonly Palette[] Palettes = Enum.GetValues<ThemeId>().Select(LoadPalette).ToArray();
    // Gradient Theme draws its own surfaces, so the dark variant needs its own palette too;
    // otherwise dark-theme text lands on the light sheets.
    private static readonly Palette DarkPalette = LoadPalette("GradientThemeDark");

    private static Palette LoadPalette(ThemeId themeId) => LoadPalette(themeId.ToString());
    private static Palette LoadPalette(string themeId)
    {
        var tokens = new ResourceDictionary { Source = new Uri($"ms-appx:///Themes/{themeId}.xaml") };
        uint Rgb(string key)
        {
            var color = ((SolidColorBrush)tokens["Nexus" + key + "Brush"]).Color;
            return (uint)(color.R << 16 | color.G << 8 | color.B);
        }
        return new Palette(Rgb("Canvas"), Rgb("Surface"), Rgb("SelectedSurface"), Rgb("Accent"), Rgb("SummarySurface"),
            ((CornerRadius)tokens["NexusPanelRadius"]).TopLeft, (double)tokens["RowHeight"]);
    }
    private static readonly (string Title,int Width)[] FlagColumns = [("热聊",44),("VIP",44)];
    private static readonly (string Title,int Width)[] ExtendedProfileColumns =
        [..Customer.MasterColumns[..^3],Customer.MasterColumns[^1]];
    private static readonly (string Title,int Width)[] ProfileColumns =
        [("选",32),("#",28),("头像",44),("原始号码",145),("标准号码",120),("职业",70),("所在城市",72),("年龄",40),("股民 / 投资年限",106),("备注",158)];
    private static readonly (string Title,int Width)[] LedgerColumns =
        [("选",32),("#",28),("头像",44),("客户",90),("标准号码",135),("业务内容",160),("登记日期",100),("状态",80),("金额",108),("业务编号",230)];

    private static readonly (string Title,int Width)[] DepositColumns =
        [..LedgerColumns[..8],("申报金额",108),("已核实金额",108),("外部流水号",145),LedgerColumns[^1]];

    private static readonly (string Title,int Width)[][] SpecificLedgerColumns =
        new[]{("标的","代码 / 申报数量"),("活动 / 项目","报名渠道"),("开户平台","资料 / 待补项目")}.Select(pair=>
            LedgerColumns.Select((col,i)=>i==5?(pair.Item1,col.Width):i==8?(pair.Item2,150):col).ToArray()).ToArray();

    private sealed class FilterState
    {
        public string Query = "";
        public string? LedgerState;
        public DirectoryFilters Attribution=DirectoryFilters.Any;
        public int Investor;
        public int Page;
        public int Sort;
        public Dictionary<string,int> SelectedRows { get; } = new();
    }
    private readonly FilterState[] states = Categories.Select(_ => new FilterState()).ToArray();
    private readonly Dictionary<int,string> drafts = new();
    private Section section;
    private int theme;
    private int? editing;
    private Customer? original;
    private Entry? selectedEntry;
    private HashSet<int> avatarIds = new();
    private int[] totals=new int[7];
    private CancellationTokenSource? directoryRequest;
    private CrmStore.DirectoryPage? currentPage;
    private (Section Section,string Query,int Investor,int Sort,int Page,DirectoryFilters Attribution)? currentKey;
    internal Task DirectoryReady {get;private set;}=Task.CompletedTask;
    internal void LeaveDirectory(){directoryRequest?.Cancel();followUpRequest?.Cancel();recordsRequest?.Cancel();}
    private bool ready;
    private bool switching;
    private Palette Colors => WorkspaceAppearance.IsDark((ThemeId)theme) ? DarkPalette : Palettes[theme];
    private FilterState State => customList==null?states[(int)section]:listStates[customList];
    private bool Ledger => section >= Section.Stock;
    private bool ExtendedMaster => section == Section.Master && ExtendedColumns.IsChecked == true;
    private void ChangeColumns(object sender, RoutedEventArgs e)
    {
        CrmStore.Current.SavePreference("directory.columns", ExtendedColumns.IsChecked == true ? "extended" : "basic");
        HorizontalTable.ChangeView(0, null, null, true);
        RenderTable();
    }
    // A fixed column sum leaves a dead band beside the pinned flags on wide windows. Text columns
    // share the remaining width up to +60% each; a short window keeps the base widths and scrolls.
    private double tableWidth;
    private bool refitPending;
    private (string Title,int Width)[] BaseColumns => ExtendedMaster ? ExtendedProfileColumns : section==Section.Deposit ? DepositColumns : Ledger ? SpecificLedgerColumns[(int)section-3] : ProfileColumns;
    private (string Title,int Width)[] Columns => Fit(BaseColumns);
    private (string Title,int Width)[] Fit((string Title,int Width)[] columns)
    {
        if(tableWidth<320)return columns;
        double target=tableWidth-44-8*(columns.Length-1);
        double extra=target-columns.Sum(c=>c.Width);
        if(extra<12)return columns;
        var flex=columns.Select((c,i)=>(c,i)).Where(x=>x.c.Width>=60).ToArray();
        if(flex.Length==0)return columns;
        double weight=flex.Sum(x=>x.c.Width);
        var fitted=columns.ToArray();
        double left=extra;
        foreach(var (c,i) in flex){
            int add=(int)Math.Min(left,Math.Min(c.Width*0.6,extra*c.Width/weight));
            if(add<=0)continue;
            fitted[i]=(c.Title,c.Width+add);
            left-=add;
        }
        if(left>=12){
            var widest=flex.OrderByDescending(x=>x.c.Width).First();
            fitted[widest.i]=(fitted[widest.i].Title,fitted[widest.i].Width+(int)left);
        }
        return fitted;
    }

    internal DirectoryScope? ReportScope {get;}
    public CustomerCenter():this(null,0){}
    private readonly ICustomerDirectoryReader directoryReader;
    internal CustomerCenter(DirectoryScope? scope,int initialTheme,ICustomerDirectoryReader? reader=null)
    {
        directoryReader=reader??CrmStore.Current;
        ReportScope=scope;
        InitializeComponent();
        if(scope!=null){
            DirectoryHeading.Visibility=NavigationPanel.Visibility=PulseBand.Visibility=Visibility.Collapsed;
            CategoryActions.Visibility=NewCustomerButton.Visibility=NewEntryButton.Visibility=Visibility.Collapsed;
        }
        Loaded+=(_,_)=>CrmStore.Current.GroupDirectoryChanged+=VipMembershipChanged;
        Unloaded+=(_,_)=>{CrmStore.Current.GroupDirectoryChanged-=VipMembershipChanged;LeaveDirectory();};
        totals=directoryReader.DirectoryCounts();
        currentKey=null;
        foreach (var category in Categories) CompactCategories.Items.Add(category.Label);
        InvestorFilter.SelectedIndex = CompactCategories.SelectedIndex = 0;
        for (int i = 0; i < Categories.Length; i++)
        {
            var tab = new Button { Tag = (Section)i, HorizontalContentAlignment = HorizontalAlignment.Left };
            tab.Click += (_,_) => Navigate((Section)tab.Tag);
            CategoryTabs.Children.Add(tab);
        }
        ExtendedColumns.IsChecked = CrmStore.Current.Preference("directory.columns", "basic") == "extended";
        ready = true;
        ApplyStyle(initialTheme);
    }

    internal static SolidColorBrush Brush(uint rgb) => new(Color.FromArgb(255,(byte)(rgb >> 16),(byte)(rgb >> 8),(byte)rgb));
    private static TextBlock Label(string value, double size = 14) => new()
    {
        Text = value, FontSize = size, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis
    };

    internal void ApplyStyle(int selectedTheme)
    {
        theme = selectedTheme;
        RequestedTheme = WorkspaceAppearance.IsDark((ThemeId)theme) ? ElementTheme.Dark : ElementTheme.Light;
        CanvasRoot.Background = (ThemeId)theme == ThemeId.GradientTheme
            ? (Brush)Application.Current.Resources["NexusCanvasGradientBrush"]
            : Brush(Colors.Canvas);
        Sheet.Background = DetailPane.Background = Brush(Colors.Surface);
        HeaderBand.Background = (ThemeId)theme == ThemeId.GradientTheme
            ? (Brush)Application.Current.Resources["NexusNavigationBrush"]
            : Brush(Colors.Band);
        Sheet.CornerRadius = DetailPane.CornerRadius = new CornerRadius(Colors.Radius);
        DetailHeader.CornerRadius = new CornerRadius(Math.Max(10, Colors.Radius - 2));
        Workspace.RowSpacing = 12;
        ArrangeWorkspace(ActualWidth,ActualHeight);
        RefreshTabs();
        RenderTable();
        if (editing == null && ActualWidth >= SideBySideWidth && !DetailsOpen &&
            RowList.Items.FirstOrDefault() is Grid { Tag: DirectoryRow first })
            OpenCustomer(editing is int id ? CrmStore.Current.FindCustomer(id) ?? first.Customer : first.Customer);
    }

    private void RefreshTabs()
    {
        for (int i = 0; i < Categories.Length; i++)
        {
            var c = Categories[i];
            bool current = customList==null && (int)section == i;
            int count=totals[i];
            var tab = (Button)CategoryTabs.Children[i];
            tab.Background = Brush(current ? Colors.Strong : Colors.Surface);
            tab.CornerRadius = new CornerRadius(Colors.Radius);
            tab.BorderThickness = new Thickness(1);
            tab.BorderBrush = Brush(current ? Colors.Accent : Colors.Band);
            var body = new Grid { ColumnSpacing = 4 };
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            body.ColumnDefinitions.Add(new ColumnDefinition());
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var icon = new ModuleMark { Design=c.Icon, Width=20, Height=20 };
            body.Children.Add(icon.InTile(30));
            var caption = Label(c.Label);
            var number = Label(count.ToString(),12);
            if (current) caption.Foreground = number.Foreground = Brush(0xFFFFFF);
            caption.FontWeight = current ? FontWeights.Bold : FontWeights.SemiBold;
            AddCell(body,caption,1);
            AddCell(body,new Border{Child=number,CornerRadius=new CornerRadius(4),MinWidth=23,Padding=new Thickness(5,2,5,2),
                VerticalAlignment=VerticalAlignment.Center,Background=Brush(current?0x417379u:Colors.Band)},2);
            tab.HorizontalAlignment = HorizontalAlignment.Stretch;
            tab.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            tab.Content = body;
            if(i==(int)Section.Active)ToolTipService.SetToolTip(tab,"按热聊标记筛选客户");
            tab.MinHeight = 54;
            tab.Padding = new Thickness(7,9,7,9);
            AutomationProperties.SetName(tab,$"{c.Label}，{count} 位客户{(current ? "，当前分类" : "")}");
        }
        RefreshListTabs();
    }

    internal int? DetailCustomerId=>DetailsOpen?editing:null;
    // Raised when the detail selection opens or closes so the host page can enable row commands.
    internal event Action? SelectionChanged;
    internal string CurrentCategory=>customList==null?Categories[(int)section].Label:lists.FirstOrDefault(l=>l.Id==customList)?.Name??"自定义分类";
    internal event Action<string>? CategoryChanged;
    internal void SetAccountCaption(string account)=>AccountCaption.Text=account.Length==0?"本地工作区":"工作账号 "+account+(CrmStore.DemoMode ? "  ·  本地演示数据" : "  ·  本地工作区");
    internal void OpenMaster(int id){Navigate(Section.Master);ShowProfile(id);}
    internal void Navigate(Section next)=>NavigateList(next,null);
    private void NavigateList(Section next,string? list)
    {
        if(section==next && customList==list)return;
        if(customList!=list || section>=Section.Stock || next>=Section.Stock){
            if(editing is int id)drafts[id]=DetailNotes.Text;
            editing=null;selectedEntry=null;original=null;SetDetailsOpen(false);
        }
        customList=list;
        if(list!=null)listStates.TryAdd(list,new FilterState());
        currentKey=null;
        section = next;
        tableMenu?.Hide();
        RowList.Items.Clear();
        FlagRows.Children.Clear();
        UpdateCopy();
        CategoryChanged?.Invoke(CurrentCategory);
        switching = true;
        LedgerFilter.Visibility=Ledger?Visibility.Visible:Visibility.Collapsed;
        LedgerFilter.ItemsSource=Ledger?new[]{"全部状态"}.Concat(LedgerCatalog.Statuses(section)).Append(CrmStore.RemovedLedgerFilter).ToArray():null;
        if(Ledger)LedgerFilter.SelectedItem=State.LedgerState??"全部状态";
        SearchBox.PlaceholderText=section switch{Section.Stock=>"搜索客户、标的或代码",Section.Registration=>"搜索客户、活动或报名渠道",Section.Account=>"搜索客户、平台或缺件",Section.Deposit=>"搜索客户、流水号或业务编号",_=>"搜索姓名、号码、城市或职业"};
        CompactCategories.SelectedIndex = (int)section;
        SearchBox.Text = State.Query;
        InvestorFilter.SelectedIndex = State.Investor;
        SortRows.SelectedIndex = State.Sort;
        switching = false;
        HorizontalTable.ChangeView(0,null,null,true);
        VerticalTable.ChangeView(null,0,null,true);
        RefreshTabs();
        RenderTable();
    }
    private void CompactCategoryChanged(object sender, SelectionChangedEventArgs e)
    {
        if(!ready || switching)return;
        int index=CompactCategories.SelectedIndex;
        if(index>=0 && index<Categories.Length)Navigate((Section)index);
        else if(index>=Categories.Length && index-Categories.Length<lists.Length)NavigateList(Section.Master,lists[index-Categories.Length].Id);
    }
    private void SearchChanged(object sender, TextChangedEventArgs e)
    {
        if (!ready || switching) return;
        State.Page = 0;
        VerticalTable.ChangeView(null,0,null,true);
        if(Ledger && State.Query!=SearchBox.Text){State.SelectedRows.Clear();UpdateCopy();}
        State.Query = SearchBox.Text;
        RenderTable(debounce:true);
    }
    private void FilterChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!ready || switching) return;
        State.Page = 0;
        VerticalTable.ChangeView(null,0,null,true);
        State.Investor = InvestorFilter.SelectedIndex;
        RenderTable();
    }
    private void LedgerFilterChanged(object sender,SelectionChangedEventArgs e)
    {
        if(!ready || switching || !Ledger)return;
        State.LedgerState=LedgerFilter.SelectedIndex>0?LedgerFilter.SelectedItem as string:null;
        State.Page=0;State.SelectedRows.Clear();currentKey=null;UpdateCopy();RenderTable();
    }

    private void ResetFilters(object sender, RoutedEventArgs e)
    {
        ApplyDirectoryView(new(section,"",0,State.Sort,DirectoryFilters.Any));
        SearchBox.Focus(FocusState.Programmatic);
    }

    private void LayoutChanged(object sender, SizeChangedEventArgs e)
    {
        if (!ready) return;
        ArrangeWorkspace(e.NewSize.Width,e.NewSize.Height);
    }

    private void ArrangeWorkspace(double width,double height)
    {
        ArrangeCategories(Workspace.ActualWidth);
        Workspace.Margin = width < 660 ? new Thickness(10) : new Thickness(24,18,24,18);
        ArrangeDetails(width);
        if(width>=SideBySideWidth && editing==null && RowList.Items.FirstOrDefault() is Grid { Tag:DirectoryRow first })
            OpenCustomer(first.Customer,first.Entry);
        CopyNumbers.Content = width < 580 ? "复制" : "复制所选号码";
        ArrangePulse(width,height);
    }

    internal string DirectoryGeometry() =>
        $"工作区 {Workspace.ActualHeight:0.#} 脉冲 {PulseBand.ActualHeight:0.#} · 表格 {Sheet.ActualHeight:0.#} · 视口 {RowsViewport.ActualHeight:0.#} · 固定区 {VerticalTable.ActualHeight:0.#}/{VerticalTable.ViewportHeight:0.#} 偏移 {VerticalTable.VerticalOffset:0.#} 可滚 {VerticalTable.ScrollableHeight:0.#}";

    private bool pulseStacked;
    private bool pulseCompact;
    private bool pulseHidden;
    private bool sheetHeadingStacked;
    private void SheetHeadingChanged(object sender,SizeChangedEventArgs e)
    {
        ArrangeSheetHeading(e.NewSize.Width);
        // A notice banner or a shorter window can push the opened row out of view; keep it reachable.
        if(DetailsOpen && editing is int id)RevealDirectoryRow(id);
    }
    private void RevealDirectoryRow(int id)
    {
        if(RowList.Items.OfType<Grid>().FirstOrDefault(g=>g.Tag is DirectoryRow r && r.Customer.Id==id) is {} row)
            RowList.ScrollIntoView(row);
    }
    private void ArrangeSheetHeading(double width)
    {
        bool stacked=width<560;
        if(stacked==sheetHeadingStacked)return;
        sheetHeadingStacked=stacked;
        Grid.SetRow(SheetActions,stacked?1:0);
        Grid.SetColumn(SheetActions,stacked?0:1);
        Grid.SetColumnSpan(SheetActions,stacked?2:1);
        SheetActions.HorizontalAlignment=stacked?HorizontalAlignment.Left:HorizontalAlignment.Right;
        SheetActions.Margin=stacked?new Thickness(0,2,0,0):new Thickness(0);
    }
    private void ArrangePulse(double width,double height)
    {
        // A narrow or short window must keep the roster usable, so the pulse band drops
        // its captions and shrinks, then leaves the page entirely, before it ever takes
        // the room the customer list needs. Both values are summaries, not controls.
        bool hidden=height<520;
        if(hidden!=pulseHidden)
        {
            pulseHidden=hidden;
            PulseBand.Visibility=hidden?Visibility.Collapsed:Visibility.Visible;
            AccountCaption.Visibility=hidden?Visibility.Collapsed:Visibility.Visible;
        }
        if(hidden)return;
        bool stacked=width<440;
        bool compact=width<820;
        AccountCaption.Visibility=height<560 ? Visibility.Collapsed : Visibility.Visible;
        if(stacked==pulseStacked && compact==pulseCompact)return;
        pulseStacked=stacked;
        pulseCompact=compact;
        PulseBand.ColumnDefinitions.Clear();
        PulseBand.ColumnDefinitions.Add(new ColumnDefinition());
        if(!stacked)PulseBand.ColumnDefinitions.Add(new ColumnDefinition());
        PulseBand.ColumnDefinitions.Add(new ColumnDefinition());
        if(!stacked)PulseBand.ColumnDefinitions.Add(new ColumnDefinition());
        (FrameworkElement card,int column,int row)[] layout=stacked
            ? [(PulseNewCard,0,0),(PulseTaskCard,1,0),(PulseDepositCard,0,1),(PulseRelationCard,1,1)]
            : [(PulseNewCard,0,0),(PulseTaskCard,1,0),(PulseDepositCard,2,0),(PulseRelationCard,3,0)];
        foreach(var (card,column,row) in layout){Grid.SetColumn(card,column);Grid.SetRow(card,row);}
        foreach(var card in new FrameworkElement[]{PulseNewCard,PulseTaskCard,PulseDepositCard,PulseRelationCard})
            if(card is Border border)border.Padding=compact?new Thickness(12,7,12,7):new Thickness(16,11,16,11);
        foreach(var note in new FrameworkElement[]{PulseNewNote,PulseTaskNote,PulseDepositNote,PulseRelationNote})
            note.Visibility=compact?Visibility.Collapsed:Visibility.Visible;
        foreach(var value in new TextBlock[]{PulseNewValue,PulseTaskValue,PulseDepositValue,PulseRelationValue})
            value.FontSize=compact?18:23;
    }

    internal void RefreshPulse()
    {
        try
        {
            var pulse=CrmStore.Current.CustomerPulse(DateTime.Today);
            PulseNewValue.Text=pulse.NewThisWeek.ToString(CultureInfo.InvariantCulture);
            PulseTaskValue.Text=pulse.PendingTasks.ToString(CultureInfo.InvariantCulture);
            PulseDepositValue.Text=pulse.DepositText;
            PulseRelationValue.Text=pulse.LiveRelations.ToString(CultureInfo.InvariantCulture);
        }
        catch(Exception){PulseNewValue.Text=PulseTaskValue.Text=PulseDepositValue.Text=PulseRelationValue.Text="—";}
    }

    private const double SideBySideWidth=760;
    private double? preferredDetailWidth;
    private void ResizeDetail(object sender,DragDeltaEventArgs e)=>ChangeDetailWidth(-e.HorizontalChange);
    private void DetailResizeKey(object sender,Microsoft.UI.Xaml.Input.KeyRoutedEventArgs e)
    {
        if(e.Key is not (Windows.System.VirtualKey.Left or Windows.System.VirtualKey.Right))return;
        ChangeDetailWidth(e.Key==Windows.System.VirtualKey.Left?16:-16);
        e.Handled=true;
    }
    private void ChangeDetailWidth(double delta)
    {
        if(!DetailsOpen || ActualWidth<SideBySideWidth)return;
        preferredDetailWidth=Math.Clamp(DetailColumn.ActualWidth+delta,310,ActualWidth-405);
        ArrangeDetails(ActualWidth);
    }
    private bool DetailsOpen => DetailPane.Visibility==Visibility.Visible;

    private void SetDetailsOpen(bool open)
    {
        if(!open)recordsRequest?.Cancel();
        DetailPane.Visibility=open ? Visibility.Visible : Visibility.Collapsed;
        ArrangeCategories(Workspace.ActualWidth);
        ArrangeDetails(ActualWidth);
    }

    private void ArrangeDetails(double width)
    {
        bool stacked=width<SideBySideWidth;
        Panel actionsHost=stacked ? DetailBody : DetailLayout;
        if (DetailActions.Parent is Panel previous && previous!=actionsHost)
        {
            previous.Children.Remove(DetailActions);
            actionsHost.Children.Add(DetailActions);
        }
        DetailLayout.Padding=new Thickness(stacked ? 10 : 16);
        DetailLayout.RowSpacing=stacked ? 4 : 12;
        Grid.SetRow(DetailPane,stacked ? 1 : 0);
        Grid.SetColumn(DetailPane,stacked ? 0 : 1);
        DetailResize.Visibility=DetailsOpen && !stacked?Visibility.Visible:Visibility.Collapsed;
        double sideWidth=DetailsOpen && !stacked ? Math.Clamp(preferredDetailWidth??Math.Min(width*0.35,445),310,width-405) : 0;
        DetailColumn.Width=new GridLength(sideWidth);
        // Reserve the compact table commands, header, pager and one complete 52-DIP customer row.
        DirectoryRowSlot.MinHeight=DetailsOpen && stacked ? 252 : 0;
        DetailRow.Height=DetailsOpen && stacked ? new GridLength(0.58,GridUnitType.Star) : new GridLength(0);
        Sheet.Margin=!DetailsOpen ? new Thickness(0) : stacked ? new Thickness(0,0,0,8) : new Thickness(0,0,12,0);
        SearchBox.Width=Math.Clamp(width-sideWidth-380,95,330);
    }

    private int categoryColumns;
    private void ContentWidthChanged(object sender, SizeChangedEventArgs e) => ArrangeCategories(e.NewSize.Width);

    private void ArrangeCategories(double width)
    {
        if(ReportScope!=null)return;
        if (CategoryTabs.Children.Count != Categories.Length || width <= 0) return;
        bool compact = width < 640 || (DetailsOpen && ActualWidth<SideBySideWidth);
        NavigationPanel.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        CompactCategories.Visibility = compact ? Visibility.Visible : Visibility.Collapsed;
        int columns = width >= 920 ? 7 : 12;
        if (compact || categoryColumns == columns) return;
        categoryColumns = columns;
        CategoryTabs.ColumnDefinitions.Clear();
        CategoryTabs.RowDefinitions.Clear();
        for (int i=0; i<columns; i++) CategoryTabs.ColumnDefinitions.Add(new ColumnDefinition());
        CategoryTabs.RowDefinitions.Add(new RowDefinition {Height=GridLength.Auto});
        if (columns == 12) CategoryTabs.RowDefinitions.Add(new RowDefinition {Height=GridLength.Auto});
        for (int i=0; i<Categories.Length; i++)
        {
            var tab=(Button)CategoryTabs.Children[i];
            tab.TabIndex=i;
            bool secondRow=columns==12 && i>=4;
            int span=columns==7?1:secondRow?4:3;
            Grid.SetRow(tab,secondRow?1:0);
            Grid.SetColumn(tab,(secondRow?i-4:i)*span);
            Grid.SetColumnSpan(tab,span);
        }
    }

    private const int PageSize = 50;
    private void PageBack(object sender,RoutedEventArgs e) { State.Page--; VerticalTable.ChangeView(null,0,null,true); RenderTable(); }
    private void PageForward(object sender,RoutedEventArgs e) { State.Page++; VerticalTable.ChangeView(null,0,null,true); RenderTable(); }
    private void SortChanged(object sender,SelectionChangedEventArgs e)
    {
        if (!ready || switching) return;
        VerticalTable.ChangeView(null,0,null,true);
        State.Sort=SortRows.SelectedIndex;
        State.Page=0;
        RenderTable();
    }
    private void RetryDirectory(object sender,RoutedEventArgs e)=>RenderTable();
    private void RenderTable(bool debounce=false)
    {
        RefreshFilterSummary();
        ViewMenu.Content=State.Attribution==DirectoryFilters.Any?"名单视图":"已筛选";
        ToolTipService.SetToolTip(ViewMenu,State.Attribution==DirectoryFilters.Any?"筛选归属或打开已存视图":State.Attribution.Caption);
        var key=(section,State.Query,State.Investor,State.Sort,State.Page,State.Attribution);
        directoryRequest?.Cancel();
        DirectoryError.Visibility=DirectoryLoading.Visibility=Visibility.Collapsed;
        if(currentPage!=null && currentKey==key){DisplayPage(currentPage);DirectoryReady=Task.CompletedTask;return;}
        DirectoryReady=LoadPage(debounce);
    }
    private async Task LoadPage(bool debounce)
    {
        using var request=new CancellationTokenSource();
        directoryRequest=request;
        DirectoryLoading.Visibility=Visibility.Visible;
        EmptyState.Visibility=Visibility.Collapsed;
        var category=section;var state=State;
        var attribution=state.Attribution;var ledgerState=state.LedgerState;
        var scope=ListScope;
        var refs=Ledger?state.SelectedRows.Keys.ToArray():null;
        var selected=state.SelectedRows.Values.Distinct().ToArray();var query=state.Query;int investor=state.Investor,sort=state.Sort,page=state.Page;
        try{
            if(debounce)await Task.Delay(80,request.Token);
            var data=await Task.Run(()=>directoryReader.ReadDirectory(category,query,investor,sort,page,PageSize,request.Token,selected,attribution,scope,ledgerState,refs),request.Token);
            if(request.IsCancellationRequested)return;
            currentPage=data;currentKey=(category,query,investor,sort,data.Index,attribution);
            if(data.RemovedSelections.Length>0){
                var removed=data.RemovedSelections.ToHashSet();
                foreach(var key in state.SelectedRows.Where(p=>removed.Contains(p.Value)).Select(p=>p.Key).ToArray())state.SelectedRows.Remove(key);
            }
            foreach(var key in data.RemovedReferences)state.SelectedRows.Remove(key);
            if((ListScope!=null || section!=Section.Master) && editing is int shown && !data.Rows.Any(r=>r.Customer.Id==shown && (!Ledger || r.Entry?.Reference==selectedEntry?.Reference))){
                drafts[shown]=DetailNotes.Text;
                editing=null;original=null;selectedEntry=null;SetDetailsOpen(false);
            }
            state.Page=data.Index;DisplayPage(data);
            if(editing==null && ActualWidth>=SideBySideWidth && !DetailsOpen && data.Rows.FirstOrDefault() is {} first)OpenCustomer(first.Customer,first.Entry);
        }
        catch(Exception) when(request.IsCancellationRequested){}
        catch(Exception ex){currentPage=null;RowList.Items.Clear();FlagRows.Children.Clear();PreviousPage.IsEnabled=NextPage.IsEnabled=false;
            UpdateCopy();
            CountText.Text="读取失败";DirectoryErrorReason.Text=ex.GetBaseException().Message;
            DirectoryError.Visibility=Visibility.Visible;EmptyState.Visibility=Visibility.Collapsed;}
        finally{if(ReferenceEquals(directoryRequest,request)){directoryRequest=null;DirectoryLoading.Visibility=Visibility.Collapsed;}}
    }
    private void DisplayPage(CrmStore.DirectoryPage data)
    {
        var rows=data.Rows;
        var ids=rows.Select(r=>r.Customer.Id).Append(editing??0).Distinct().ToArray();
        avatarIds=CrmStore.Current.PageAvatarIds(ids);
        ExtendedColumns.Visibility=section==Section.Master?Visibility.Visible:Visibility.Collapsed;
        SectionTitle.Text=customList!=null?CurrentCategory:section==Section.Master?"客户名册":Categories[(int)section].Title;
        CountText.Text=Ledger?$"{data.People} 位客户   ·   {data.Total} 条记录":$"{data.People} 位客户";
        TableHead.Children.Clear();
        SetColumns(TableHead,Columns);
        for (int col = 0; col < Columns.Length; col++)
        {
            var cell = Label(Columns[col].Title,12);
            cell.Style = (Style)Resources["ColumnTitle"];
            AddCell(TableHead,cell,col);
        }
        RowList.MinWidth = TableHead.MinWidth = Columns.Sum(c => c.Width) + 8 * (Columns.Length - 1) + 44;
        FlagRows.Children.Clear();
        FlagHead.Children.Clear();
        FlagHead.Visibility = FlagRows.Visibility = Ledger ? Visibility.Collapsed : Visibility.Visible;
        SetColumns(FlagHead,FlagColumns);
        for (int i=0;i<FlagColumns.Length;i++)
        {
            var title=Label(FlagColumns[i].Title,12);
            title.Style=(Style)Resources["ColumnTitle"];
            title.HorizontalAlignment=HorizontalAlignment.Center;
            AddCell(FlagHead,title,i);
        }
        RowList.Items.Clear();
        int pages=Math.Max(1,(data.Total+PageSize-1)/PageSize);
        PreviousPage.IsEnabled=State.Page>0;
        NextPage.IsEnabled=State.Page+1<pages;
        PageCount.Text=$"{State.Page+1} / {pages}";
        int index=State.Page*PageSize;
        foreach(var row in rows) RowList.Items.Add(CreateRow(row,++index));
        EmptyState.Visibility = rows.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        if(rows.Length==0) UpdateEmptyDirectory();
        UpdateCopy();
    }
    private bool synchronizingTableScroll;
    private void ScrollData(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (!synchronizingTableScroll && HorizontalTable != null)
            HorizontalTable.ChangeView(e.NewValue, null, null, true);
    }

    private void TableScrolled(object sender, ScrollViewerViewChangedEventArgs e)
    {
        if (DataScrollBar == null) return;
        synchronizingTableScroll = true;
        try
        {
            HeadScroll.ChangeView(HorizontalTable.HorizontalOffset, null, null, true);
            DataScrollBar.Value = HorizontalTable.HorizontalOffset;
        }
        finally { synchronizingTableScroll = false; }
    }

    private static void SetColumns(Grid grid, (string Title,int Width)[] columns)
    {
        grid.ColumnDefinitions.Clear();
        foreach (var col in columns) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(col.Width) });
    }
    private static void AddCell(Grid grid, FrameworkElement element, int col)
    {
        Grid.SetColumn(element,col);
        grid.Children.Add(element);
    }

    private void ViewportSizeChanged(object sender,SizeChangedEventArgs e)
    {
        if(e.NewSize.Height>0 && RowList.Height!=e.NewSize.Height)RowList.Height=e.NewSize.Height;
        double pinned=Ledger?0:118;
        double width=Math.Max(0,e.NewSize.Width-pinned-16);
        if(Math.Abs(width-tableWidth)<24 || width<320)return;
        tableWidth=width;
        if(currentPage==null || refitPending)return;
        // Only rebuild when the cached page belongs to the pane the user is on; during a tab or
        // section switch the cached page is the previous one and must not repaint the new table.
        var key=(section,State.Query,State.Investor,State.Sort,State.Page,State.Attribution);
        if(currentKey!=key)return;
        // Refit after the layout pass so header and rows share one column set; one pending rebuild
        // per resize burst keeps a window drag from rebuilding the list on every tick.
        refitPending=true;
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low,()=>{
            refitPending=false;
            if(currentPage==null)return;
            if(currentKey!=key)return;
            var keep=(HorizontalTable.HorizontalOffset,VerticalTable.VerticalOffset);
            DisplayPage(currentPage);
            HorizontalTable.ChangeView(keep.Item1,null,null,true);
            VerticalTable.ChangeView(null,keep.Item2,null,true);
        });
    }
    private ScrollViewer? rowScroller;
    private void DirectoryListLoaded(object sender,RoutedEventArgs args)
    {
        if(rowScroller!=null)rowScroller.ViewChanged-=RowsScrolled;
        rowScroller=FindScroll(RowList);
        if(rowScroller!=null)rowScroller.ViewChanged+=RowsScrolled;
    }
    internal static ScrollViewer? FindScroll(DependencyObject node)
    {
        if(node is ScrollViewer scroll)return scroll;
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(node);i++)
            if(FindScroll(VisualTreeHelper.GetChild(node,i)) is {} found)return found;
        return null;
    }
    private void RowsScrolled(object? sender,ScrollViewerViewChangedEventArgs args)
    {
        if(rowScroller!=null && Math.Abs(rowScroller.VerticalOffset-VerticalTable.VerticalOffset)>0.5)
            VerticalTable.ChangeView(null,rowScroller.VerticalOffset,null,true);
    }
    private void PinnedScrolled(object sender,ScrollViewerViewChangedEventArgs args)
    {
        if(rowScroller!=null && !Ledger && Math.Abs(rowScroller.VerticalOffset-VerticalTable.VerticalOffset)>0.5)
            rowScroller.ChangeView(null,VerticalTable.VerticalOffset,null,true);
    }
    private Grid CreateRow(DirectoryRow row,int index)
    {
        var grid=new Grid{Tag=row,Height=Math.Max(52,Colors.RowHeight),ColumnSpacing=8,Padding=new Thickness(15,0,15,0),
            BorderThickness=new Thickness(0,0,0,1),BorderBrush=Brush(Colors.Band)};
        Grid? flags=null;
        if(!Ledger){
            flags=new Grid{Tag=row.Customer.Id,Width=118,Height=grid.Height,Padding=new Thickness(8,0,14,0),ColumnSpacing=8,
                BorderBrush=Brush(Colors.Band),BorderThickness=new Thickness(1,0,0,1)};
            FlagRows.Children.Add(flags);
        }
        grid.Loaded+=(_,_)=>{
            if(grid.Children.Count==0)PopulateRow(grid,flags,(DirectoryRow)grid.Tag,index);
        };
        return grid;
    }
    private void PopulateRow(Grid grid,Grid? flags,DirectoryRow row,int index)
    {
        var c=row.Customer;
        SetColumns(grid,Columns);
        var check=new CheckBox{MinWidth=0,Width=32,Padding=new Thickness(0),IsChecked=State.SelectedRows.ContainsKey(RowKey(row))};
        AutomationProperties.SetName(check,"选择 "+c.Number+(row.Entry is {} e?" · "+e.Reference:""));
        check.Click+=(_,_)=>{SelectTableRow(row,check.IsChecked==true);UpdateCopy();};
        grid.ContextFlyout=TableContextMenu;
        var accent = Categories[(c.Id - 1) % Categories.Length];
        var avatar = new PersonPicture { DisplayName = c.Name, Initials = c.Name.Length > 0 ? c.Name[..1] : "客", Width = 32, Height = 32,
            HorizontalAlignment = HorizontalAlignment.Left, Style = ModuleMark.ToneStyle(accent.Icon,"Avatar") };
        if(avatarIds.Contains(c.Id)) avatar.Loaded += (_,_)=>{ _ = DisplayThumbnail(avatar,c.Id); };
        ToolTipService.SetToolTip(avatar,c.Name.Length==0?c.Number:c.Name);
        var portrait = new Button { Content = avatar, MinWidth = 0, MinHeight = 0, Padding = new Thickness(0),
            BorderThickness = new Thickness(0), Background = Brush(Colors.Surface), IsEnabled = avatarIds.Contains(c.Id) };
        AutomationProperties.SetName(portrait, "查看头像原图 " + (c.Name.Length > 0 ? c.Name : c.Number));
        portrait.Click += (_,_) => OpenAvatar(c.Id);
        if(ExtendedMaster)
        {
            var customerCell=new Grid {ColumnSpacing=6};
            customerCell.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
            customerCell.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
            customerCell.ColumnDefinitions.Add(new ColumnDefinition());
            var name=Label(c.Name,13);
            name.FontWeight=FontWeights.SemiBold;
            name.ContextFlyout=TableContextMenu;
            ToolTipService.SetToolTip(name,c.Name);
            AddCell(customerCell,check,0);
            AddCell(customerCell,portrait,1);
            AddCell(customerCell,name,2);
            AddCell(grid,customerCell,0);
        }
        else
        {
            AddCell(grid,check,0);
            AddCell(grid,Label(index.ToString("00"),12),1);
            AddCell(grid,portrait,2);
        }
        var values=DisplayValues(row,ExtendedMaster);
        for (int i = ExtendedMaster ? 1 : 0; i < values.Length; i++)
        {
            var cell = Label(values[i],13);
            cell.ContextFlyout=TableContextMenu;
            if (i == 0) cell.FontWeight = FontWeights.SemiBold;
            if (WorkspaceAppearance.Dark && (ExtendedMaster ? i is 1 or 2 : i == 1 || (!Ledger && i == 0))) cell.FontFamily = new FontFamily("Consolas");
            if(section==Section.Master && values[i].Length>0)ToolTipService.SetToolTip(cell,values[i]);
            AddCell(grid,cell,ExtendedMaster ? i : i+3);
        }
        if (flags!=null)
        {
            SetColumns(flags,FlagColumns);
            AddCell(flags,CreateFlagButton(grid,Section.Active,c.Active),0);
            AddCell(flags,CreateFlagButton(grid,Section.Vip,c.Vip),1);
        }
        AutomationProperties.SetName(grid,$"{c.Name}，{c.RawNumber}，{c.City ?? "城市未知"}，打开主档案");
        PaintActiveRow(grid);
    }

    private ToggleButton CreateFlagButton(Grid row, Section category, bool enabled)
    {
        var customer = ((DirectoryRow)row.Tag).Customer;
        bool vip = category == Section.Vip;
        string label = vip ? "VIP" : "热聊";
        var icon = (Path)((DataTemplate)Resources[vip ? "CrownMark" : "ChatMark"]).LoadContent();
        var button = new ToggleButton {
            Tag=category, Content=icon, IsChecked=enabled, Width=34, Height=32, MinWidth=0,
            Padding=new Thickness(0), VerticalAlignment=VerticalAlignment.Center
        };
        var tint = Brush(WorkspaceAppearance.Dark ? (vip ? 0x433B26u : 0x49342Du) : (vip ? 0xFFF3D2u : 0xFFF0E8u));
        var hover = Brush(WorkspaceAppearance.Dark ? (vip ? 0x554932u : 0x604038u) : (vip ? 0xFFE8A9u : 0xFFDDCCu));
        foreach (string state in new[]{"Checked","CheckedPointerOver","CheckedPressed"})
        {
            button.Resources["ToggleButtonBackground"+state] = state=="Checked" ? tint : hover;
            button.Resources["ToggleButtonBorderBrush"+state] = tint;
        }
        AutomationProperties.SetName(button,(customer.Name.Length>0 ? customer.Name : customer.Number) + " · " + label);
        void Paint(bool on)
        {
            var color = Brush(on ? (vip ? (WorkspaceAppearance.Dark ? 0xFFD569u : 0xAF7600u) : (WorkspaceAppearance.Dark ? 0xFFA77Fu : 0xC94F24u)) : (WorkspaceAppearance.Dark ? 0x9AA9B9u : 0x737E8Au));
            icon.Stroke = color;
            icon.Fill = on ? color : null;
            ToolTipService.SetToolTip(button,(on ? "取消" : "添加") + label);
        }
        if(vip){
            var options=new MenuFlyout();
            var manual=new MenuFlyoutItem{Text="保留手动 VIP"};
            manual.Click+=async (_,_)=>{
                try{CrmStore.Current.SetCustomerFlag(customer.Id,Section.Vip,true);RefreshDirectory();}
                catch(Exception ex){await WorkspaceForms.Notice(this,ex.Message);}
            };
            options.Items.Add(manual);button.ContextFlyout=options;
        }
        Paint(enabled);
        bool reverting = false;
        async void Changed(object sender, RoutedEventArgs args)
        {
            if (reverting) return;
            bool on = button.IsChecked == true;
            try {
                CrmStore.Current.SetCustomerFlag(customer.Id,category,on);
                if(vip && !on && CrmStore.Current.Query("SELECT 1 FROM current_customer WHERE id=$p0 AND vip=1",customer.Id).Length>0){
                    reverting=true;button.IsChecked=true;reverting=false;on=true;
                    await WorkspaceForms.Notice(this,"已取消手动标记。此客户仍在 VIP 群中，保留群授予的 VIP。");
                }
            }
            catch (Exception error)
            {
                reverting = true;
                button.IsChecked = !on;
                reverting = false;
                await WorkspaceForms.Notice(this,error.Message);
                return;
            }
            Paint(on);
            var record = (DirectoryRow)row.Tag;
            var updated = vip ? record.Customer with { Vip=on } : record.Customer with { Active=on };
            currentKey=null;
            totals=directoryReader.DirectoryCounts();
            row.Tag = record with { Customer=updated };
            if (original?.Id==customer.Id)
            {
                original = vip ? original with { Vip=on } : original with { Active=on };
                UpdateRecordFlags(original);
            }
            RefreshTabs();
            if ((section==category && !on) || ReportScope?.Dimension=="身份标签") RenderTable();
        }
        button.Checked += Changed;
        button.Unchecked += Changed;
        return button;
    }

    private void PaintActiveRow(Grid grid)
    {
        if(section!=Section.Master)return;
        bool active=DetailsOpen && ((DirectoryRow)grid.Tag).Customer.Id==editing;
        grid.Background=active?Brush(WorkspaceAppearance.Dark?0x263D50u:0xEAF3FAu):null;
        int id=((DirectoryRow)grid.Tag).Customer.Id;
        var flags=FlagRows.Children.OfType<Grid>().FirstOrDefault(r=>Equals(r.Tag,id));
        if (flags!=null) flags.Background=grid.Background;
    }

    private void UpdateCopy()
    {
        int count=State.SelectedRows.Count;
        QuickClear.Visibility=QuickCopy.Visibility=count>0?Visibility.Visible:Visibility.Collapsed;
        SelectionSummary.Text=$"已选 {count} 条";
        CopyNumbers.IsEnabled=count>0;
        ToolTipService.SetToolTip(CopyNumbers,$"复制 {count} 条选中记录的标准号码，重复号码只复制一次");
        CopyMarkedRows.IsEnabled=ClearMarkedRows.IsEnabled=count>0;
        SelectPageRows.IsEnabled=RowList.Items.Count>0;
    }
    private async void CopySelected(object sender,RoutedEventArgs e)=>await CopyMarkedTableRows(numbersOnly:true);
    private void RowClicked(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is not Grid { Tag: DirectoryRow row }) return;
        OpenCustomer(row.Customer,row.Entry);
    }

    private void OpenCustomer(Customer c, Entry? entry=null)
    {
        if (editing is int previous) drafts[previous] = DetailNotes.Text;
        bool differentOwner=editing!=c.Id;
        if(pendingVisit!=null && pendingVisit.CustomerId!=c.Id)SetPendingVisit();
        editing = c.Id;
        original = c;
        selectedEntry=entry;
        LedgerStatus.Visibility=entry==null?Visibility.Collapsed:Visibility.Visible;
        DetailAvatar.ProfilePicture=null;
        DetailAvatar.Tag=c.Id;
        DetailPhotoButton.IsEnabled = ViewOriginal.IsEnabled = CrmStore.Current.PageAvatarIds([c.Id]).Contains(c.Id);
        if(ViewOriginal.IsEnabled) _=DisplayThumbnail(DetailAvatar,c.Id);
        else if(!CrmStore.DemoMode) _=LoadPrivatePortrait(c);
        DetailName.Text = DetailAvatar.DisplayName = c.Name.Length > 0 ? c.Name : c.Number;
        DetailAvatar.Initials = c.Name.Length > 0 ? c.Name[..1] : "客";
        DetailFields.Children.Clear();
        DetailGroups.Text=c.GroupNumbers.Length==0?"群编号待确认":c.GroupNumbers;
        ToolTipService.SetToolTip(DetailGroups,DetailGroups.Text);
        ProfileFacts.Children.Clear();ProfileFacts.RowDefinitions.Clear();
        var facts=new (string Label,string? Value)[]{("原始号码",c.RawNumber),("标准号码",c.Number),("职业",c.Profession),
            ("所在城市",c.City),("年龄",c.Age?.ToString()),("是否股民 / 投资年限",c.MasterInvestment)};
        for(int i=0;i<facts.Length;i++)
        {
            if(i%2==0)ProfileFacts.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
            var field=new StackPanel{Spacing=3};
            field.Children.Add(new TextBlock{Text=facts[i].Label,Style=(Style)Resources["ColumnTitle"]});
            field.Children.Add(new TextBlock{Text=facts[i].Value??"待补充",IsTextSelectionEnabled=true,TextWrapping=TextWrapping.Wrap});
            Grid.SetRow(field,i/2);AddCell(ProfileFacts,field,i%2);
        }
        var recent=CrmStore.Current.Query("SELECT account,at FROM message WHERE phone=$p0 ORDER BY at DESC,id DESC LIMIT 1",c.Number).FirstOrDefault();
        RecentChat.Text=recent==null?"最近私聊   暂无记录":"最近私聊   "+recent[0]+"  ·  "+
            (DateTimeOffset.TryParse(recent[1],out var at)?at.ToLocalTime().ToString("yyyy-MM-dd HH:mm"):recent[1]);
        ShowLastFollowUp(c.Id);
        var ops=CrmStore.Current.OperationalProfile(c.Id);
        DetailFields.Children.Add(new TextBlock{Text="首次来源 · "+ops.Origin,TextWrapping=TextWrapping.Wrap});
        var governance=new Button{Content=string.Join(" · ",new[]{ops.Owner,ops.Stage,ops.Qualification}.Where(x=>x.Length>0))};
        if((string)governance.Content=="")governance.Content="设置负责人、阶段和资质";
        governance.Click+=async (_,_)=>{
            var owner=WorkspaceForms.Text("负责人",ops.Owner);var stage=WorkspaceForms.Text("运营阶段",ops.Stage);
            var qualification=WorkspaceForms.Text("客户资质",ops.Qualification);
            if(await WorkspaceForms.Form(this,"人工运营资料","保存",()=>CrmStore.Current.SaveOperationalFields(c.Id,ops,owner.Text,stage.Text,qualification.Text),owner,stage,qualification))
                ShowProfile(c.Id);
        };
        DetailFields.Children.Add(governance);
        if(section==Section.Master)
        {
            var attribution=new Button{Content="编辑渠道、页面和助理"};
            attribution.Click+=async (_,_)=>{
                var channel=WorkspaceForms.Text("渠道",c.Attribution.Channel);
                var page=WorkspaceForms.Text("页面",c.Attribution.Page);
                var assistant=WorkspaceForms.Text("助理",c.Attribution.Assistant);
                if(await WorkspaceForms.Form(this,"主档运营资料","保存",
                    ()=>CrmStore.Current.SaveAttribution(c.Id,c.Attribution,new(channel.Text,page.Text,assistant.Text)),channel,page,assistant))
                    ShowProfile(c.Id);
            };
            DetailFields.Children.Add(attribution);
        }
        var metadata=CrmStore.Current.Query("SELECT source,width,height,at FROM avatar WHERE customer_id=$p0",c.Id).FirstOrDefault();
        if(metadata!=null)DetailFields.Children.Add(new TextBlock {Text="头像来源 · "+metadata[0]+"  "+metadata[1]+" × "+metadata[2]+"\n"+metadata[3],TextWrapping=TextWrapping.Wrap});
        DetailNotes.Text=drafts.GetValueOrDefault(c.Id,c.Notes);
        SetDetailsOpen(true);
        UpdateRecordFlags(c);
        // A ledger row carries its own business section: show that section's records instead of the
        // previous tab or a reset to 档案资料, so the row the user clicked stays in context.
        int wanted=entry is {} opened ? (int)opened.Section-2 : differentOwner ? 0 : RecordArea.SelectedIndex;
        if(RecordArea.SelectedIndex!=wanted || wanted<0)RecordArea.SelectedIndex=Math.Max(0,wanted);
        else RefreshCustomerRecords();
        foreach(var item in RowList.Items.OfType<Grid>())PaintActiveRow(item);
        SelectionChanged?.Invoke();
    }
    internal event Action<CustomerCenter,string,string>? ConversationRequested;
    private async void OpenConversation(object sender,RoutedEventArgs e)
    {
        if(original is not Customer c)return;
        var accounts=CrmStore.Current.LinkedAccounts(c.Number);
        if(accounts.Length==0){await WorkspaceForms.Notice(this,"此客户暂无已关联的普通私聊。");return;}
        var account=accounts[0];
        if(accounts.Length>1)
        {
            var select=WorkspaceForms.Choice("普通账号",accounts);
            if(!await WorkspaceForms.Form(this,"选择会话账号","打开",()=>account=WorkspaceForms.Value(select),select))return;
        }
        if(editing!=c.Id || !CrmStore.Current.CanOpenChat(account,c.Number)){
            await WorkspaceForms.Notice(this,"来源客户或会话已变化，请重新选择。");return;
        }
        ConversationRequested?.Invoke(this,account,c.Number);
    }
    internal void ClearReportSelection()
    {
        if(ReportScope==null)return;
        editing=null;original=null;selectedEntry=null;SetDetailsOpen(false);
        foreach(var row in RowList.Items.OfType<Grid>())PaintActiveRow(row);
        SelectionChanged?.Invoke();
    }
    private void CloseDetails(object sender, RoutedEventArgs e) { SetDetailsOpen(false);foreach(var row in RowList.Items.OfType<Grid>())PaintActiveRow(row);SelectionChanged?.Invoke(); }
    private void VipMembershipChanged(string account){
        if(!CrmStore.VipSeat(account))return;
        DispatcherQueue.TryEnqueue(()=>{
            if(!IsLoaded || !ready)return;
            currentKey=null;
            if(Visibility!=Visibility.Visible)return;
            totals=directoryReader.DirectoryCounts();RefreshTabs();RenderTable();
        });
    }
    internal void RefreshDirectory()
    {
        RefreshPulse();
        totals=directoryReader.DirectoryCounts();
        currentKey=null;
        if (editing is int current && DetailAvatar.Tag is int shown && current == shown)
        {
            DetailPhotoButton.IsEnabled = ViewOriginal.IsEnabled = CrmStore.Current.PageAvatarIds([current]).Contains(current);
            if (ViewOriginal.IsEnabled) _ = DisplayThumbnail(DetailAvatar, current); else DetailAvatar.ProfilePicture = null;
        }
        if(editing is int id && CrmStore.Current.FindCustomer(id)==null)
        {
            editing=null;original=null;SetDetailsOpen(false);drafts.Clear();
        }
        RefreshTabs();
        RenderTable();
        RefreshCustomerRecords();
    }
    internal void ShowProfile(int id)
    {
        RefreshDirectory();
        if(CrmStore.Current.FindCustomer(id) is {} customer){OpenCustomer(customer);RevealDirectoryRow(id);}
    }
    private async void EditFields(object sender,RoutedEventArgs e)
    {
        if(original is null || !await WorkspaceForms.EditProfile(this,original))return;
        ShowProfile(original.Id);
    }
    private CancellationTokenSource? followUpRequest;
    private async void ShowLastFollowUp(int id)
    {
        followUpRequest?.Cancel();
        using var request=new CancellationTokenSource();followUpRequest=request;
        LastFollowUp.Text="";LastFollowUp.Visibility=Visibility.Collapsed;
        try
        {
            var last=await Task.Run(()=>CrmStore.Current.LatestFollowUp(id,request.Token).SingleOrDefault(),request.Token);
            if(request.IsCancellationRequested || editing!=id || last==null)return;
            LastFollowUp.Text="最近回访 · "+DateTimeOffset.Parse(last[0]).ToLocalTime().ToString("yyyy-MM-dd HH:mm")+"\n"+last[1];
            LastFollowUp.Visibility=Visibility.Visible;
        }
        catch(Exception) when(request.IsCancellationRequested){}
        catch(Exception ex){if(editing==id){LastFollowUp.Text="读取最近回访失败 · "+ex.Message;LastFollowUp.Visibility=Visibility.Visible;}}
        finally{if(ReferenceEquals(followUpRequest,request))followUpRequest=null;}
    }

    private async void RecordCustomerFollowUp(object sender,RoutedEventArgs e)
    {
        if(editing is not int id)return;
        try
        {
            if(!await SaveProfileVisit(id) || Visibility!=Visibility.Visible || editing!=id)return;
            if(State.Attribution.FollowUp==DirectoryFollowUp.Unrecorded)ApplyDirectoryView(CurrentView());
            else
            {
                if(State.Attribution.FollowUp!=DirectoryFollowUp.Any)RefreshDirectory();
                ShowLastFollowUp(id);
            }
        }
        catch(Exception ex){await WorkspaceForms.Notice(this,ex.GetBaseException().Message);}
    }
    private async void ScheduleFollowUp(object sender,RoutedEventArgs e)
    {
        if(editing is not int id)return;
        try{
            await WorkspaceForms.NewTask(this,id,fixedCustomer:true);
            if(editing==id && RecordArea.SelectedIndex==5){recordsPage=0;RefreshCustomerRecords();}
        }catch(Exception error){await WorkspaceForms.Notice(this,error.GetBaseException().Message);}
    }
    private async void CreateCustomer(object sender,RoutedEventArgs e)
    {
        if(await WorkspaceForms.NewCustomer(this) is int id) OpenMaster(id);
    }
    private async void CreateEntry(object sender,RoutedEventArgs e)
    {
        await WorkspaceForms.NewEntry(this,Ledger ? section : Section.Stock,editing);
        RefreshDirectory();
    }
    private async void SaveDetails(object sender, RoutedEventArgs e)
    {
        if (editing is not int id) return;
        if (original is null) return;
        try { CrmStore.Current.SaveCustomer(original,original with {Notes=DetailNotes.Text}); }
        catch(Exception error) { await WorkspaceForms.Notice(this,error.Message);return; }
        drafts.Remove(id);
        editing = null;
        SetDetailsOpen(false);
        RefreshDirectory();
    }
}
