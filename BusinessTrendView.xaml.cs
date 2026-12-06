using System;
using System.Linq;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.UI.ViewManagement;

namespace WSNexus;

public sealed partial class BusinessTrendView : UserControl
{
    private BusinessWeek[] weeks=[];
    private int selected;
    private bool initialized;
    internal event Action<AnalysisSlice,string>? DetailsRequested;
    internal event Action<AnalysisSlice,string>? WeekReportRequested;
    private AnalysisSlice Slice(DateOnly from,DateOnly to)=>new(from.ToString("yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture),
        to.ToString("yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture),Kind.SelectedIndex>0?(Section)(Kind.SelectedIndex+2):null);
    private void OpenMetric(object sender,RoutedEventArgs args)
    {
        if(weeks.Length==0)return;
        var week=weeks[selected];var key=((FrameworkElement)sender).Tag;
        var scope=key is DateOnly day?Slice(day,day):Slice(Equals(key,"period")?weeks[0].Start:week.Start,Equals(key,"period")?weeks[^1].End:week.End);
        DetailsRequested?.Invoke(scope,"业务走势");
    }
    private void OpenWeeklyReport(object sender,RoutedEventArgs args)
    {
        if(weeks.Length>0)WeekReportRequested?.Invoke(Slice(weeks[selected].Start,weeks[selected].End),((Button)sender).Tag.ToString()!);
    }

    public BusinessTrendView()
    {
        InitializeComponent();
        initialized=true;
        ActualThemeChanged+=(_,_)=>Draw();
    }

    internal (int Period,int Kind,DateOnly Week) Location=>(Period.SelectedIndex,Kind.SelectedIndex,weeks[selected].Start);
    internal void RestoreWeek((int Period,int Kind,DateOnly Week) location)
    {
        initialized=false;
        try{Period.SelectedIndex=location.Period;Kind.SelectedIndex=location.Kind;}
        finally{initialized=true;}
        Refresh();
        int index=Array.FindIndex(weeks,w=>w.Start==location.Week);
        if(index>=0)SelectWeek(index);
    }

    private void FilterChanged(object sender,SelectionChangedEventArgs e)
    {
        if(initialized && Visibility==Visibility.Visible) Refresh();
    }

    internal void Refresh()
    {
        var prior=selected<weeks.Length ? weeks[selected].Start : (DateOnly?)null;
        int span=Period.SelectedIndex switch {0=>4,2=>12,_=>8};
        var kind=Kind.SelectedIndex>0 ? (Section?)(Kind.SelectedIndex+2) : null;
        weeks=CrmStore.Current.BusinessTrend(DateOnly.FromDateTime(DateTime.Today),span,kind);
        selected=Array.FindIndex(weeks,w=>w.Start==prior);
        if(selected<0) selected=weeks.Length-1;
        RangeLabel.Text=$"{weeks[0].Start:yyyy.MM.dd} — {weeks[^1].End:yyyy.MM.dd}    ·    共 {weeks.Sum(w=>w.Total)} 笔";
        WeekDeposits.IsEnabled=kind==null || kind==Section.Deposit;
        Draw();
    }

    private void PlotSizeChanged(object sender,SizeChangedEventArgs e)=>Draw();

    private static void Place(Canvas canvas,FrameworkElement child,double x,double y)
    {
        Canvas.SetLeft(child,x);
        Canvas.SetTop(child,y);
        canvas.Children.Add(child);
    }

    private void Draw()
    {
        if(!initialized || weeks.Length==0 || Plot.ActualWidth<60)return;
        Plot.Children.Clear();
        int peak=weeks.Max(w=>w.High);
        Empty.Visibility=peak==0?Visibility.Visible:Visibility.Collapsed;
        if(peak==0){SelectWeek(selected);return;}
        bool contrast=new AccessibilitySettings().HighContrast;
        Brush ink=Foreground;
        Brush ThemeInk(string resource)=>contrast?ink:(Brush)Application.Current.Resources[resource];
        Brush grid=ThemeInk("NexusDividerBrush");
        Brush rise=ThemeInk("NexusSuccessBrush");
        Brush fall=ThemeInk("NexusWarningBrush");
        const double left=40,top=16,bottom=180;
        double width=Plot.ActualWidth-left-8, slot=width/weeks.Length;
        double scale=Math.Pow(10,Math.Floor(Math.Log10(Math.Max(1,peak/4d))));
        double step=new[]{1d,2d,5d,10d}.First(v=>v*scale>=peak/4d)*scale;
        double max=Math.Ceiling(peak/step)*step;
        double Y(double v)=>bottom-v/max*(bottom-top);
        for(double tick=0;tick<=max;tick+=step)
        {
            double y=Y(tick);
            Place(Plot,new Rectangle{Width=width,Height=1,Fill=grid},left,y);
            Place(Plot,new TextBlock{Text=tick.ToString("0"),FontSize=11,Opacity=0.8},2,y-8);
        }
        for(int i=0;i<weeks.Length;i++)
        {
            var w=weeks[i];
            var brush=w.Close>w.Open?rise:w.Close<w.Open?fall:ink;
            double candle=Math.Clamp(slot*0.44,3,28);
            var glyph=new Canvas{Width=slot,Height=bottom+4,IsHitTestVisible=false};
            Place(glyph,new Rectangle{Width=2,Height=Math.Max(2,Y(w.Low)-Y(w.High)),Fill=brush},slot/2-1,Y(w.High));
            Place(glyph,new Rectangle{Width=candle,Height=Math.Max(2,Math.Abs(Y(w.Open)-Y(w.Close))),Stroke=brush,
                StrokeThickness=1.5,Fill=w.Close>w.Open?BackgroundBrush():brush},(slot-candle)/2,Math.Min(Y(w.Open),Y(w.Close))-1);
            var button=new Button{Content=glyph,Width=slot,Height=bottom+4,MinWidth=0,MinHeight=0,
                Padding=new Thickness(0),BorderThickness=new Thickness(0),Background=new SolidColorBrush(Microsoft.UI.Colors.Transparent),Tag=i};
            string description=$"{w.Start:MM/dd} 至 {w.End:MM/dd}，开 {w.Open}，高 {w.High}，低 {w.Low}，收 {w.Close}，共 {w.Total} 笔";
            AutomationProperties.SetName(button,description);ToolTipService.SetToolTip(button,description);
            button.Click+=(_,_)=>SelectWeek((int)button.Tag);
            Place(Plot,button,left+i*slot,0);
            if(i==0 || i==weeks.Length-1 || (slot>=56 || (i==weeks.Length/2 && width>180)))
            {
                var label=new TextBlock{Text=w.Start.ToString("MM/dd"),FontSize=11,Opacity=0.8};
                Place(Plot,label,Math.Clamp(left+(i+0.5)*slot-15,left,Plot.ActualWidth-37),bottom+9);
            }
        }
        SelectWeek(selected);
    }

    private Brush BackgroundBrush()=>ActualTheme==ElementTheme.Dark?CustomerCenter.Brush(0x23303Eu):CustomerCenter.Brush(0xFFFFFFu);

    private void SelectWeek(int index)
    {
        selected=index;
        var w=weeks[index];
        foreach(var b in Plot.Children.OfType<Button>())
        {
            b.BorderThickness=(int)b.Tag==index?new Thickness(0,0,0,2):new Thickness(0);
            b.BorderBrush=Foreground;
        }
        WeekTitle.Text=$"{w.Start:MM.dd} — {w.End:MM.dd}   ·   该周合计 {w.Total} 笔";
        WeekValues.Children.Clear();
        foreach(var (label,number,day) in new[]{("开",w.Open,w.Start),("高",w.High,w.HighDay),("低",w.Low,w.LowDay),("收",w.Close,w.End)}){
            var link=new HyperlinkButton{Padding=new Thickness(2),Content=$"{label} {number}",Tag=day};
            string hint=$"{label} · {day:MM月dd日} · 查看 {number} 笔登记";
            ToolTipService.SetToolTip(link,hint);AutomationProperties.SetName(link,hint);
            link.Click+=OpenMetric;WeekValues.Children.Add(link);
        }
    }
}
