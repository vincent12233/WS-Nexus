using System;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;

namespace WSNexus;

// A shell notification-area icon owned by the workspace window on its UI thread.
internal sealed class WorkspaceTray : IDisposable
{
    private const uint Callback=0x8000+612;
    private const int OpenCommand=0x56A1, ExitCommand=0x56A2;
    private readonly Window window;
    private readonly IntPtr hwnd,icon;
    private readonly SubclassProc callback;
    private readonly uint explorerStarted=RegisterWindowMessage("TaskbarCreated");
    private bool installed,exiting,modern;
    internal void AllowExit()=>exiting=true;
    private TrayData data;

    internal WorkspaceTray(Window window)
    {
        this.window=window;
        hwnd=WinRT.Interop.WindowNative.GetWindowHandle(window);
        icon=LoadImage(IntPtr.Zero,Path.Combine(AppContext.BaseDirectory,"Assets","WSNexus.ico"),1,0,0,0x10|0x40);
        data=new TrayData{Size=(uint)Marshal.SizeOf<TrayData>(),Window=hwnd,Id=1,Flags=1|2|4|128,
            Message=Callback,Icon=icon,Tip="WS Nexus · 点击打开，右键退出"};
        callback=Handle;
        if(icon==IntPtr.Zero || !SetWindowSubclass(hwnd,callback,1,0))return;
        AddIcon();
        window.AppWindow.Closing+=Closing;
        window.Closed+=(_,_)=>Dispose();
    }

    private void AddIcon(){
        installed=Shell_NotifyIcon(0,ref data);
        if(installed){data.Version=4;modern=Shell_NotifyIcon(4,ref data);}
    }
    private void Closing(AppWindow sender,AppWindowClosingEventArgs args){
        if(!installed || exiting)return;
        args.Cancel=true;
        sender.Hide();
    }
    internal static void Show(Window window){
        window.AppWindow.Show();
        if(window.AppWindow.Presenter is OverlappedPresenter {State:OverlappedPresenterState.Minimized} presenter)presenter.Restore();
        window.Activate();
        SetForegroundWindow(WinRT.Interop.WindowNative.GetWindowHandle(window));
    }
    private IntPtr Handle(IntPtr h,uint message,nuint w, nint l,nuint id,nuint reference){
        if(message==explorerStarted)AddIcon();
        if(message==0x11)exiting=true; // WM_QUERYENDSESSION
        if(message==0x16 && w==0)exiting=false;
        if(message==0x111 && l==0 && (w==OpenCommand || w==ExitCommand)){
            if(w==OpenCommand)Show(window);
            else window.DispatcherQueue.TryEnqueue(()=>{
                exiting=true;
                if(window.Content is AppShell shell)shell.SaveInboxBeforeExit();
                window.Close();
                Application.Current.Exit();
            });
            return IntPtr.Zero;
        }
        if(message==Callback){
            switch((int)(l & 0xffff)){
                case 0x400: case 0x401: case 0x202 when !modern: Show(window); break;
                case 0x7b: case 0x205 when !modern: ShowMenu(); break;
            }
            return IntPtr.Zero;
        }
        return DefSubclassProc(h,message,w,l);
    }
    private void ShowMenu(){
        var menu=CreatePopupMenu();
        if(menu==IntPtr.Zero)return;
        try{
            AppendMenu(menu,0,OpenCommand,"打开 WS Nexus");
            AppendMenu(menu,0,ExitCommand,"完全退出");
            GetCursorPos(out var pos);
            SetForegroundWindow(hwnd);
            TrackPopupMenu(menu,2,pos.X,pos.Y,0,hwnd,IntPtr.Zero);
            PostMessage(hwnd,0,0,0);
        }finally{DestroyMenu(menu);}
    }
    public void Dispose(){
        // Closed can run after AppWindow has torn down its native window.

        if(installed)Shell_NotifyIcon(2,ref data);
        installed=false;
        RemoveWindowSubclass(hwnd,callback,1);
        if(icon!=IntPtr.Zero)DestroyIcon(icon);
    }

    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    private struct TrayData{
        public uint Size;
        public IntPtr Window;
        public uint Id,Flags,Message;
        public IntPtr Icon;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)]public string Tip;
        public uint State,StateMask;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=256)]public string Info;
        public uint Version;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=64)]public string InfoTitle;
        public uint InfoFlags;
        public Guid Guid;
        public IntPtr BalloonIcon;
    }
    [StructLayout(LayoutKind.Sequential)]private struct Point{public int X,Y;}
    private delegate IntPtr SubclassProc(IntPtr hwnd,uint msg,nuint w,nint l,nuint id,nuint reference);
    [DllImport("comctl32.dll")]private static extern bool SetWindowSubclass(IntPtr hwnd,SubclassProc proc,nuint id,nuint reference);
    [DllImport("comctl32.dll")]private static extern bool RemoveWindowSubclass(IntPtr hwnd,SubclassProc proc,nuint id);
    [DllImport("comctl32.dll")]private static extern IntPtr DefSubclassProc(IntPtr hwnd,uint msg,nuint w,nint l);
    [DllImport("shell32.dll",CharSet=CharSet.Unicode)]private static extern bool Shell_NotifyIcon(uint op,ref TrayData data);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]private static extern IntPtr LoadImage(IntPtr instance,string file,uint type,int x,int y,uint flags);
    [DllImport("user32.dll")]private static extern bool DestroyIcon(IntPtr icon);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]private static extern uint RegisterWindowMessage(string name);
    [DllImport("user32.dll")]private static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll")]private static extern IntPtr CreatePopupMenu();
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]private static extern bool AppendMenu(IntPtr menu,uint flags,nuint id,string text);
    [DllImport("user32.dll")]private static extern int TrackPopupMenu(IntPtr menu,uint flags,int x,int y,int reserved,IntPtr hwnd,IntPtr rect);
    [DllImport("user32.dll")]private static extern bool GetCursorPos(out Point point);
    [DllImport("user32.dll")]private static extern bool DestroyMenu(IntPtr menu);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]private static extern bool PostMessage(IntPtr hwnd,uint msg,nuint w,nint l);
}
