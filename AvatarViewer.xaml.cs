using System;
using System.IO;
using System.Threading.Tasks;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Foundation;
using Windows.System;

namespace WSNexus;

public sealed partial class AvatarViewer : Window
{
    private readonly int customerId;
    private bool fit = true;
    private bool closed;
    private Point? dragStart;
    private double dragX, dragY;

    private readonly byte[]? contactOriginal;
    internal AvatarViewer(byte[] original):this(0){ contactOriginal=original; }
    internal AvatarViewer(int id)
    {
        customerId = id;
        InitializeComponent();
        Title = "WS Nexus · 客户头像";
        AppWindow.Resize(new Windows.Graphics.SizeInt32(920,720));
        var escape = new KeyboardAccelerator { Key = VirtualKey.Escape };
        escape.Invoked += (_,e) => { e.Handled = true; Close(); };
        Stage.KeyboardAccelerators.Add(escape);
        Stage.Loaded += async (_,_) => await LoadImage();
        Closed += (_,_) => { closed = true; Photo.Source = null; };
    }

    private async Task LoadImage()
    {
        Busy.IsActive = true;
        Retry.Visibility = Visibility.Collapsed;
        Message.Text = "正在读取头像原图…";
        try
        {
            var bytes = contactOriginal ?? await Task.Run(() => CrmStore.Current.Avatar(customerId))
                ?? throw new InvalidDataException("当前客户没有可访问的原图。");
            if (closed) return;
            using var source = new MemoryStream(bytes);
            using var stream = source.AsRandomAccessStream();
            var bitmap = new BitmapImage();
            await bitmap.SetSourceAsync(stream);
            if (closed) return;
            Photo.Source = bitmap;
            Photo.Width = bitmap.PixelWidth / Stage.XamlRoot.RasterizationScale;
            Photo.Height = bitmap.PixelHeight / Stage.XamlRoot.RasterizationScale;
            Dimensions.Text = $"{bitmap.PixelWidth} × {bitmap.PixelHeight} px";
            Message.Text = "滚轮缩放　·　双击切换原始尺寸　·　拖动平移　·　Esc 关闭";
            Photo.UpdateLayout();
            FitImage();
        }
        catch (Exception ex)
        {
            if (closed) return;
            Photo.Source = null;
            Dimensions.Text = "";
            Message.Text = ex.GetBaseException().Message;
            Retry.Visibility = Visibility.Visible;
        }
        finally { if (!closed) Busy.IsActive = false; }
    }

    private void FitImage()
    {
        if (Photo?.Source == null || Viewport.ActualWidth <= 0 || Viewport.ActualHeight <= 0) return;
        fit = true;
        SetZoom(Math.Min(1,Math.Min(Viewport.ActualWidth / Photo.Width,Viewport.ActualHeight / Photo.Height)));
    }
    private void SetZoom(double value) => Viewport.ChangeView(null,null,(float)Math.Clamp(value,Viewport.MinZoomFactor,Viewport.MaxZoomFactor),true);
    private void Fit(object sender,RoutedEventArgs e) => FitImage();
    private void Original(object sender,RoutedEventArgs e) { fit = false; SetZoom(1); }
    private void ViewportChanged(object sender,SizeChangedEventArgs e) { if (fit) FitImage(); }
    private void ToggleZoom(object sender,DoubleTappedRoutedEventArgs e)
    { e.Handled=true; if (fit) Original(sender,e); else FitImage(); }
    private void Wheel(object sender,PointerRoutedEventArgs e)
    {
        fit=false; SetZoom(Viewport.ZoomFactor * Math.Pow(1.15,e.GetCurrentPoint(Photo).Properties.MouseWheelDelta / 120d));
        e.Handled=true;
    }
    private void StartDrag(object sender,PointerRoutedEventArgs e)
    {
        var point=e.GetCurrentPoint(Viewport);
        if(!point.Properties.IsLeftButtonPressed || !Photo.CapturePointer(e.Pointer)) return;
        dragStart=point.Position; dragX=Viewport.HorizontalOffset; dragY=Viewport.VerticalOffset;
    }
    private void Drag(object sender,PointerRoutedEventArgs e)
    {
        if(dragStart is not Point origin) return;
        var point=e.GetCurrentPoint(Viewport).Position;
        Viewport.ChangeView(dragX+origin.X-point.X,dragY+origin.Y-point.Y,null,true);
    }
    private void EndDrag(object sender,PointerRoutedEventArgs e) { dragStart=null; Photo.ReleasePointerCapture(e.Pointer); }
    private void LostDrag(object sender,PointerRoutedEventArgs e) => dragStart=null;
    private void ToggleFull(object sender,RoutedEventArgs e)
    {
        bool full=AppWindow.Presenter.Kind!=AppWindowPresenterKind.FullScreen;
        AppWindow.SetPresenter(full?AppWindowPresenterKind.FullScreen:AppWindowPresenterKind.Overlapped);
        Full.Content=full?"退出全屏":"全屏";
    }
    private async void Reload(object sender,RoutedEventArgs e) => await LoadImage();
    private void Dismiss(object sender,RoutedEventArgs e) => Close();
}
