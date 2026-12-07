using System;
using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace WSNexus;

public sealed partial class OperationsPage
{
    private bool businessPulseStacked;
    private void BusinessPulseSizeChanged(object sender,SizeChangedEventArgs e)=>ArrangeBusinessPulse(e.NewSize.Width);
    private void ArrangeBusinessPulse(double width)
    {
        bool stacked=width<520;
        if(stacked==businessPulseStacked)return;
        businessPulseStacked=stacked;
        (FrameworkElement card,int column,int row)[] layout=stacked
            ? [(BizTodayCard,0,0),(BizWeekCard,1,0),(BizPendingCard,0,1),(BizUnverifiedCard,1,1)]
            : [(BizTodayCard,0,0),(BizWeekCard,1,0),(BizPendingCard,2,0),(BizUnverifiedCard,3,0)];
        foreach(var (card,column,row) in layout){Grid.SetColumn(card,column);Grid.SetRow(card,row);}
    }
    internal void RefreshBusinessPulse()
    {
        BusinessPulse.Visibility=Visibility.Visible;
        try
        {
            var pulse=Store.BusinessPulse(DateTime.Today);
            BizTodayValue.Text=pulse.TodayEntries.ToString(CultureInfo.InvariantCulture);
            BizWeekValue.Text=pulse.WeekEntries.ToString(CultureInfo.InvariantCulture);
            BizPendingValue.Text=pulse.PendingEntries.ToString(CultureInfo.InvariantCulture);
            BizUnverifiedValue.Text=pulse.UnverifiedDeposits.ToString(CultureInfo.InvariantCulture);
        }
        catch(Exception){BizTodayValue.Text=BizWeekValue.Text=BizPendingValue.Text=BizUnverifiedValue.Text="—";}
    }
}
