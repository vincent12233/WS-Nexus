using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.UI;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace WSNexus;

// Gives each private-chat account a stable identity color so the same contact under two assistants is
// distinguishable at a glance. Mid-tone hues stay legible as dots and borders in all three themes.
public sealed partial class AccountTone : IValueConverter
{
    private static readonly Color[] Palette=[
        Color.FromArgb(255,0x0E,0x8C,0x7E),Color.FromArgb(255,0x5B,0x5F,0xC7),Color.FromArgb(255,0xC2,0x7C,0x0E),
        Color.FromArgb(255,0xC2,0x39,0xB3),Color.FromArgb(255,0x2E,0x7D,0x32),Color.FromArgb(255,0x0F,0x6C,0xBD),
        Color.FromArgb(255,0xB4,0x47,0x2A),Color.FromArgb(255,0x6E,0x56,0xCF)];
    private static readonly Dictionary<int,SolidColorBrush> Brushes=new();
    private static string[] order=[];

    // Accounts are colored by their position in the stable account list, so two assistants never share a hue
    // unless there are more accounts than palette entries.
    internal static void Register(IEnumerable<string> accounts)=>order=accounts.ToArray();

    // Appends accounts without recolouring the ones already registered, so opening another desk keeps every
    // existing identity colour stable.
    internal static void RegisterMore(IEnumerable<string> accounts){
        var list=order.ToList();
        foreach(var account in accounts)
            if(account.Length>0 && !list.Contains(account))list.Add(account);
        order=list.ToArray();
    }

    internal static SolidColorBrush For(string account)
    {
        int index=Array.IndexOf(order,account);
        if(index<0){
            uint hash=2166136261;
            foreach(char c in account)hash=(hash^c)*16777619;
            index=(int)(hash%(uint)Palette.Length);
        }
        index%=Palette.Length;
        if(!Brushes.TryGetValue(index,out var brush))Brushes[index]=brush=new SolidColorBrush(Palette[index]);
        return brush;
    }

    public object Convert(object value,Type targetType,object parameter,string language)=>
        value is string account && account.Length>0?For(account):new SolidColorBrush(Colors.Transparent);
    public object ConvertBack(object value,Type targetType,object parameter,string language)=>throw new NotSupportedException();
}
