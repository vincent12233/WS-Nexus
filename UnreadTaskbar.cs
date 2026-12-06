using System;
using System.IO;
using System.Runtime.InteropServices;

namespace WSNexus;

// The native desktop build has no package identity. Its taskbar button belongs to the window HWND.
internal sealed class UnreadTaskbar : IDisposable
{
    [ComImport, Guid("EA1AFB91-9E28-4B86-90E9-9E9F8A5EEFAF"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ITaskbarList3
    {
        void HrInit();
        void AddTab(IntPtr hwnd); void DeleteTab(IntPtr hwnd); void ActivateTab(IntPtr hwnd); void SetActiveAlt(IntPtr hwnd);
        void MarkFullscreenWindow(IntPtr hwnd,int fullscreen);
        void SetProgressValue(IntPtr hwnd,ulong value,ulong maximum); void SetProgressState(IntPtr hwnd,int state);
        void RegisterTab(IntPtr tab,IntPtr owner); void UnregisterTab(IntPtr tab);
        void SetTabOrder(IntPtr tab,IntPtr before); void SetTabActive(IntPtr tab,IntPtr owner,uint reserved);
        void ThumbBarAddButtons(IntPtr hwnd,uint count,IntPtr buttons); void ThumbBarUpdateButtons(IntPtr hwnd,uint count,IntPtr buttons);
        void ThumbBarSetImageList(IntPtr hwnd,IntPtr images);
        void SetOverlayIcon(IntPtr hwnd,IntPtr icon,[MarshalAs(UnmanagedType.LPWStr)]string description);
    }
    [DllImport("user32.dll",SetLastError=true)]
    private static extern IntPtr CreateIconFromResourceEx(byte[] bytes,uint size,int icon,uint version,int width,int height,uint flags);
    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr icon);
    private ITaskbarList3? taskbar;
    private int last=-1;

    internal void Show(int total){
        if(last==total)return;
        IntPtr icon=IntPtr.Zero;
        try{
            if(taskbar==null){
                var type=Type.GetTypeFromCLSID(new Guid("56FDF344-FD6D-11D0-958A-006097C9A090"),true)!;
                taskbar=(ITaskbarList3)Activator.CreateInstance(type)!;taskbar.HrInit();
            }
            if(total>0){
                var bytes=BadgeBitmap(total);
                icon=CreateIconFromResourceEx(bytes,(uint)bytes.Length,1,0x30000,16,16,0);
                if(icon==IntPtr.Zero)return;
            }
            taskbar.SetOverlayIcon(App.WindowHandle,icon,total+" 条未读消息");
            last=total;
        }catch(Exception error) when(error is COMException or InvalidCastException or TypeLoadException){/* Explorer can be restarting. Retry on the next count update. */}
        finally{if(icon!=IntPtr.Zero)DestroyIcon(icon);}
    }

    // A 3×5 pixel alphabet keeps two digits legible in the 16-pixel Explorer overlay.
    private static readonly string[] digits=["111101101101111","010110010010111","111001111100111","111001111001111",
        "101101111001001","111100111001111","111100111101111","111001010010010","111101111101111","111101111001111","000010111010000"];
    private static byte[] BadgeBitmap(int total){
        string label=total>99?"99+":total.ToString(System.Globalization.CultureInfo.InvariantCulture);
        const int size=16;
        using var buffer=new MemoryStream();
        using var writer=new BinaryWriter(buffer);
        writer.Write(40);writer.Write(size);writer.Write(size*2);writer.Write((short)1);writer.Write((short)32);
        writer.Write(0);writer.Write(size*size*4);writer.Write(new byte[16]);
        int scale=label.Length==1?2:1;
        int left=(size-(label.Length*4-1)*scale)/2,top=(size-5*scale)/2;
        for(int y=size-1;y>=0;y--)for(int x=0;x<size;x++){
            int dx=x-left,dy=y-top;
            bool ink=false;
            if(dx>=0 && dy>=0 && dy<5*scale){
                int col=dx/scale,index=col/4;
                if(index<label.Length && col%4<3)ink=digits[label[index]=='+'?10:label[index]-'0'][dy/scale*3+col%4]=='1';
            }
            bool inside=(x-7.5)*(x-7.5)+(y-7.5)*(y-7.5)<=64;
            writer.Write(!inside?0u:ink?0xFFFFFFFFu:0xFFC53345u);
        }
        writer.Write(new byte[size*4]);return buffer.ToArray();
    }
    public void Dispose(){if(taskbar!=null){Marshal.ReleaseComObject(taskbar);taskbar=null;}}
}
