using System;
using System.Runtime.CompilerServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace WSNexus;

internal static class TransientNotice
{
    private static readonly ConditionalWeakTable<InfoBar,DispatcherTimer> Timers=new();

    internal static void ShowBriefly(this InfoBar bar)
    {
        var timer=Timers.GetValue(bar,notice=>{
            var clock=new DispatcherTimer{Interval=TimeSpan.FromSeconds(5)};
            clock.Tick+=(_,_)=>{clock.Stop();notice.IsOpen=false;};
            notice.Closed+=(_,_)=>{if(!notice.IsOpen)clock.Stop();};
            notice.Unloaded+=(_,_)=>{clock.Stop();notice.IsOpen=false;};
            return clock;
        });
        timer.Stop();
        bar.IsOpen=true;
        // Warnings and errors stay until dismissed or replaced; only confirmations time out.
        if(bar.Severity is InfoBarSeverity.Error or InfoBarSeverity.Warning)return;
        timer.Start();
    }
}
