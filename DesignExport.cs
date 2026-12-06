using System;
using System.IO;
using System.Linq;
using System.Globalization;
using System.Threading.Tasks;
using System.Xml.Linq;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics.Imaging;
using Windows.Foundation;

namespace WSNexus;

public sealed partial class AppShell
{
    internal async Task ExportDesign(string folder)
    {
        string[] styles=["fluent-aurora","chromatic-pro","midnight-intelligence"];
        (string Name,string Route,int Category)[] boards = [
            ("chat","普通 WS",-1),("groups","专用 WS",-1),("customers","客户运营中心",0),
            ("active","客户运营中心",1),("vip","客户运营中心",2),("stocks","客户运营中心",3),
            ("registration","客户运营中心",4),("opening","客户运营中心",5),("deposits","客户运营中心",6),
            ("today","今日工作台",-1),("tasks","跟进任务",-1),("ai-review","AI 智能中心",-1),
            ("analytics","数据分析",-1),("data","数据中心",-1),("accounts","账号管理",-1),("settings","系统管理",-1)];
        var pages=boards.Select(board=>board.Name).ToArray();
        for(int i=0;i<styles.Length;i++)
        {
            StylePicker.SelectedIndex=i;
            LayoutPicker.SelectedIndex=i switch {0=>(int)NavigationLayout.Left,1=>(int)NavigationLayout.Top,_=>(int)NavigationLayout.Compact};
            foreach(var board in boards)
            {
                NavigateModule(board.Route);
                if (board.Route=="普通 WS") Operations.SelectDemoQuestion();
                if (board.Category>=0)
                {
                    var tabs=(Grid)Customers.FindName("CategoryTabs");
                    Invoke(tabs.Children.OfType<Button>().ElementAt(board.Category));
                }
                UpdateLayout();await Task.Delay(250);UpdateLayout();
                var stem=Path.Combine(folder,styles[i]+"-"+board.Name);
                await SaveWindowImage(stem+".png");
                WriteLayers(stem+".svg",styles[i]+" · "+board.Route+" · "+board.Name);
            }
        }
        SketchDocument.Write(folder,styles,pages);
    }

    private async Task SaveWindowImage(string path,Microsoft.UI.Xaml.FrameworkElement? element=null)
    {
        var bitmap=new RenderTargetBitmap();await bitmap.RenderAsync(element??this);
        if(element==null && (bitmap.PixelWidth<500||bitmap.PixelHeight<300))throw new InvalidOperationException("窗口尺寸不足，无法导出页面。");
        using var file=File.Create(path);
        using var target=file.AsRandomAccessStream();
        var encoder=await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId,target);
        var pixels=await bitmap.GetPixelsAsync();var bytes=new byte[pixels.Length];
        using(var reader=Windows.Storage.Streams.DataReader.FromBuffer(pixels))reader.ReadBytes(bytes);
        encoder.SetPixelData(BitmapPixelFormat.Bgra8,BitmapAlphaMode.Premultiplied,(uint)bitmap.PixelWidth,(uint)bitmap.PixelHeight,96,96,bytes);
        await encoder.FlushAsync();
    }

    private void WriteLayers(string file,string title)
    {
        XNamespace ns="http://www.w3.org/2000/svg";
        string F(double n)=>n.ToString("0.##",CultureInfo.InvariantCulture);
        string? Color(Brush? b)=>b is SolidColorBrush s && s.Color.A>0?$"#{s.Color.R:X2}{s.Color.G:X2}{s.Color.B:X2}":null;
        var root=new XElement(ns+"svg",new XAttribute("width",F(ActualWidth)),new XAttribute("height",F(ActualHeight)),new XElement(ns+"title",title));
        root.Add(new XElement(ns+"rect",new XAttribute("width","100%"),new XAttribute("height","100%"),new XAttribute("fill",WorkspaceAppearance.Dark?"#101926":"#f5f6f8")));
        var defs=new XElement(ns+"defs");root.Add(defs);int serial=0;
        void Add(DependencyObject node,XElement parent)
        {
            if(node is not FrameworkElement el || el.Visibility!=Visibility.Visible||el.Opacity<=0 ||el.ActualWidth<0.1||el.ActualHeight<0.1)return;
            var p=el.TransformToVisual(this).TransformPoint(new Point(0,0));
            if(p.X+el.ActualWidth<0||p.Y+el.ActualHeight<0||p.X>=ActualWidth||p.Y>=ActualHeight)return;
            XElement Rect()=>new(ns+"rect",new XAttribute("x",F(p.X)),new XAttribute("y",F(p.Y)),new XAttribute("width",F(el.ActualWidth)),new XAttribute("height",F(el.ActualHeight)));
            if(el is ScrollContentPresenter || el.Clip!=null)
            {
                var id="clip"+(++serial);defs.Add(new XElement(ns+"clipPath",new XAttribute("id",id),Rect()));
                var clipped=new XElement(ns+"g",new XAttribute("clip-path","url(#"+id+")"));parent.Add(clipped);parent=clipped;
            }
            if(el.Name.Length>0)
            {
                var group=new XElement(ns+"g",new XAttribute("id",el.Name+"-"+(++serial)));parent.Add(group);parent=group;
            }
            Brush? bg=el switch{Panel panel=>panel.Background,Border border=>border.Background,_=>null};
            if(Color(bg) is string fill)
            {
                var box=Rect();box.SetAttributeValue("fill",fill);
                if(bg is SolidColorBrush solid)box.SetAttributeValue("fill-opacity",F(solid.Color.A/255.0*solid.Opacity));
                if(el is Border b)box.SetAttributeValue("rx",F(b.CornerRadius.TopLeft));parent.Add(box);
            }
            if(el is TextBlock t && t.Text.Length>0)
            {
                var label=new XElement(ns+"text",new XAttribute("x",F(p.X)),new XAttribute("y",F(p.Y+t.FontSize)),
                    new XAttribute("font-size",F(t.FontSize)),new XAttribute("font-family",t.FontFamily.Source),
                    new XAttribute("font-weight",t.FontWeight.Weight),new XAttribute("fill",Color(t.Foreground)??(WorkspaceAppearance.Dark?"#fafafa":"#182334")));
                int line=0;foreach(string value in t.Text.Split('\n'))label.Add(new XElement(ns+"tspan",new XAttribute("x",F(p.X)),new XAttribute("dy",line++==0?"0":F(t.FontSize*1.3)),value));
                parent.Add(label);
            }
            for(int i=0;i<VisualTreeHelper.GetChildrenCount(el);i++)Add(VisualTreeHelper.GetChild(el,i),parent);
        }
        Add(this,root);new XDocument(root).Save(file);
    }
}
