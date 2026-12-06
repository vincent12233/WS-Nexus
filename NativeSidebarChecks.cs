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
    private NavigationViewPaneDisplayMode RenderedNavigationMode=>PrimaryNav.IsPaneVisible && SideRail.Visibility==Visibility.Collapsed
        ?NavigationViewPaneDisplayMode.Top:RailTitle.Visibility==Visibility.Visible?NavigationViewPaneDisplayMode.Left:NavigationViewPaneDisplayMode.LeftCompact;

    private async Task CheckSidebar(string docs)
    {
        var passed=new List<string>();
        void Check(bool ok,string label)
        {
            if(!ok)throw new InvalidOperationException(label);
            passed.Add(label);
        }
        StylePicker.SelectedIndex=(int)ThemeId.FluentAurora;
        LayoutPicker.SelectedIndex=(int)NavigationLayout.Left;
        var items=PrimaryNav.MenuItems.OfType<NavigationViewItem>().ToArray();
        Check(PrimaryNav.FooterMenuItems.Count==0 && items.Length==9 && items.Select(i=>i.Tag).Distinct().Count()==9,"九个唯一模块使用同一导航列表");
        Check(items.All(i=>i.Icon is PathIcon {Data:not null,Width:18,Height:18}) && items.Select(i=>ModuleIcon.GetDesign(i.Icon)).Distinct().Count()==9,"九个原生图标尺寸统一且图形不同");
        foreach(var item in items)
        {
            RailList.SelectedItem=RailList.Items.OfType<ListViewItem>().Single(entry=>ReferenceEquals(entry.Tag,item));
            await NextPaint();
            Check(PageLinks.Items.Count>0 && new FrameworkElement[]{GroupDesk,Customers,Operations}.Count(p=>p.Visibility==Visibility.Visible)==1,"打开"+item.Content);
        }
        // Every design referenced while opening the nine modules must resolve; the two maintenance actions
        // previously pointed at symbols without resources and produced empty commands.
        var maintenanceIcons=new[]{ModuleIcon.Command(Symbol.Clear),ModuleIcon.Command(Symbol.Sync)};
        Check(maintenanceIcons.All(icon=>icon.Data!=null) && ModuleIcon.Missing.Count==0,
            "全部模块图标引用都有对应资源");
        foreach(var (alias,route,tab,center) in new[]{
            ("本地自动化","本地自动化","规则","自动化中心"),("系统设置","系统管理","工作区设置","系统管理"),
            ("分类视图","分类视图","运营阶段","客户运营中心"),("GPT 助手","GPT 助手","运营问答","AI 与翻译")})
        {
            NavigateModule(alias);await NextPaint();
            Check(PrimaryNav.SelectedItem is NavigationViewItem item && Equals(item.Tag,center) && Operations.ActiveRoute==route && Operations.ActiveTab==tab && FindFunctions(alias).Any(r=>r.Page?.Tab==tab),"旧入口、搜索与导航联动 · "+alias);
        }
        NavigateModule("业务管理");
        Invoke(QuickIntake);
        ContentDialog? Dialog()=>VisualTreeHelper.GetOpenPopupsForXamlRoot(XamlRoot).SelectMany(p=>Under<ContentDialog>(p.Child)).FirstOrDefault();
        await AwaitCenterState(()=>Dialog()!=null,"快速录入表单");
        var form=Dialog()!;
        var fields=Under<TextBox>(form).ToArray();
        fields.Single(t=>Equals(t.Header,"原始号码（含国际区号）")).Text="+12025550173";
        fields.Single(t=>Equals(t.Header,"姓名或昵称（可选）")).Text="侧栏录入合成客户";
        Invoke(Under<Button>(form).Single(b=>Equals(b.Content,form.PrimaryButtonText)));
        await AwaitCenterState(()=>Dialog()==null && Customers.Visibility==Visibility.Visible,"从业务管理录入并打开主档");
        Check(CrmStore.Current.Query("SELECT name FROM customer WHERE phone=$p0","+12025550173").Single()[0]=="侧栏录入合成客户","快速录入复用建档表单并保存至客户库");
        foreach(var layout in new[]{NavigationLayout.Compact,NavigationLayout.Top,NavigationLayout.Left})
        {
            LayoutPicker.SelectedIndex=(int)layout;
            await NextPaint();
            bool top=layout==NavigationLayout.Top;
            Check(PrimaryNav.IsPaneVisible==top && (SideRail.Visibility==Visibility.Visible)!=top
                && RailList.Items.Count==9 && items.All(i=>i.Visibility==Visibility.Visible),"布局切换保留九个入口 · "+layout);
        }
        await Customers.DirectoryReady;
        await CheckRenderedSidebar();
        await CaptureCenter(Path.Combine(docs,"sidebar.png"));
        // Gradient Theme opens light; the moon button flips its dark variant in place.
        StylePicker.SelectedIndex=(int)ThemeId.GradientTheme;
        LayoutPicker.SelectedIndex=(int)NavigationLayout.Left;
        await NextPaint();
        Check(ActualTheme==ElementTheme.Light,"Gradient Theme 默认浅色");
        await CaptureCenter(Path.Combine(docs,"sidebar-gradient.png"));
        ToggleDark(this,new RoutedEventArgs());
        await NextPaint();
        Check(ActualTheme==ElementTheme.Dark || ShellRoot.ActualTheme==ElementTheme.Dark,"深色侧栏使用原生主题前景");
        await CheckRenderedSidebar();
        await CaptureCenter(Path.Combine(docs,"sidebar-dark.png"));
        ToggleDark(this,new RoutedEventArgs());
        await NextPaint();
        Check(ActualTheme==ElementTheme.Light,"再按一次回到浅色");
        File.WriteAllText(Path.Combine(docs,"sidebar.json"),JsonSerializer.Serialize(passed));

        async Task CheckRenderedSidebar()
        {
            var watch=System.Diagnostics.Stopwatch.StartNew();
            var missing=new List<string>();
            do
            {
                await NextPaint();
                var bitmap=new Microsoft.UI.Xaml.Media.Imaging.RenderTargetBitmap();
                await bitmap.RenderAsync(this,(int)ActualWidth,(int)ActualHeight);
                var buffer=await bitmap.GetPixelsAsync();
                var pixels=new byte[buffer.Length];
                using(var reader=Windows.Storage.Streams.DataReader.FromBuffer(buffer))reader.ReadBytes(pixels);
                missing.Clear();
                foreach(var item in RailList.Items.OfType<ListViewItem>())
                {
                    var mark=Under<ModuleMark>(item).Single();
                    var origin=mark.TransformToVisual(this).TransformPoint(new Windows.Foundation.Point());
                    double sx=bitmap.PixelWidth/ActualWidth,sy=bitmap.PixelHeight/ActualHeight;
                    int x=(int)Math.Round((origin.X+1)*sx),y=(int)Math.Round((origin.Y+1)*sy);
                    int right=(int)Math.Round((origin.X+mark.ActualWidth-1)*sx),bottom=(int)Math.Round((origin.Y+mark.ActualHeight-1)*sy);
                    int min=255,max=0;
                    if(x>=0 && right<=bitmap.PixelWidth && y>=0 && bottom<=bitmap.PixelHeight)
                        for(int row=y;row<bottom;row++)
                            for(int col=x;col<right;col++){
                                int pos=(row*bitmap.PixelWidth+col)*4;
                                int light=(pixels[pos]+pixels[pos+1]+pixels[pos+2])/3;
                                min=Math.Min(min,light);max=Math.Max(max,light);
                            }
                    if(max-min<45)missing.Add(((NavigationViewItem)item.Tag).Content.ToString()!);
                }
                if(missing.Count==0){Check(true,"九个图标均在实际侧栏绘制 · "+ActualTheme);return;}
            }while(watch.Elapsed<TimeSpan.FromSeconds(6));
            await SaveWindowImage(Path.Combine(docs,"sidebar-render-failure.png"));
            throw new InvalidOperationException("未绘制侧栏图标："+string.Join("、",missing));
        }
    }
}
