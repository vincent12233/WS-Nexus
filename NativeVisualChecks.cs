using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;

namespace WSNexus;

public sealed partial class AppShell
{
    private async Task CheckVisualSystem(string docs)
    {
        var window=AppWindow.GetFromWindowId(Microsoft.UI.Win32Interop.GetWindowIdFromWindow(App.WindowHandle));
        var results=new List<object>();
        async Task Record(string name)
        {
            UpdateLayout();await NextPaint();
            var file=((ThemeId)theme)+"-"+name+".png";
            await CaptureCenter(Path.Combine(docs,file));
            results.Add(new {name,theme=((ThemeId)theme).ToString(),window.ClientSize.Width,window.ClientSize.Height,scale=XamlRoot.RasterizationScale,file});
        }
        foreach(var style in Enum.GetValues<ThemeId>())
        {
            StylePicker.SelectedIndex=(int)style;
            LayoutPicker.SelectedIndex=(int)(style==ThemeId.ChromaticPro?NavigationLayout.Top:NavigationLayout.Left);
            window.ResizeClient(style==ThemeId.FluentAurora?new SizeInt32(1366,768):new SizeInt32(1920,1080));
            NavigateModule("运营总览");await Record("今日工作台");
            NavigateModule("消息工作台");await Record("普通WS");
            NavigateModule("群组监控");await GroupDesk.ContentReady;await Record("专用WS");
            NavigateModule("客户运营中心");
            foreach(var section in Enum.GetValues<Section>())
            {
                Customers.Navigate(section);await Customers.DirectoryReady;
                await Record(Customers.CurrentCategory);
            }
            Customers.OpenMaster(1);await Customers.DirectoryReady;
            await Record("客户详情");
            var notes=(TextBox)Customers.FindName("DetailNotes");
            string draft="合成草稿 "+style;
            notes.Text=draft;
            var oldId=Customers.DetailCustomerId;
            var oldAccount=AccountA.IsChecked;
            StylePicker.SelectedIndex=(int)(style==ThemeId.FluentAurora?ThemeId.ChromaticPro:ThemeId.FluentAurora);
            await NextPaint();
            if(oldId!=1 || Customers.DetailCustomerId!=oldId || AccountA.IsChecked!=oldAccount || notes.Text!=draft)
                throw new InvalidOperationException("切换主题后客户或账号上下文发生变化");
            StylePicker.SelectedIndex=(int)style;
            Invoke(QuickIntake);
            ContentDialog? Dialog()=>VisualTreeHelper.GetOpenPopupsForXamlRoot(XamlRoot)
                .SelectMany(p=>Under<ContentDialog>(p.Child)).FirstOrDefault();
            await AwaitCenterState(()=>Dialog()!=null,"快捷录入");
            var dialog=Dialog()!;
            var file=style+"-快捷录入.png";
            await SaveWindowImage(Path.Combine(docs,file),dialog);
            results.Add(new {name="快捷录入",theme=style.ToString(),file});
            dialog.Hide();
            await AwaitCenterState(()=>Dialog()==null,"关闭快捷录入");
            foreach(var center in new[]{"系统管理","AI 与翻译","数据分析","自动化中心"})
            {
                NavigateModule(center);
                await Record(center);
            }
        }
        File.WriteAllText(Path.Combine(docs,"visual.json"),JsonSerializer.Serialize(results));
    }
}
