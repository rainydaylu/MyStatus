using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
class Inspect {
    [StructLayout(LayoutKind.Sequential)] struct RECT {public int l,t,r,b;}
    delegate bool Callback(IntPtr hwnd,IntPtr data);
    [DllImport("user32.dll")] static extern bool EnumWindows(Callback cb, IntPtr data);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint id);
    [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr h, IntPtr ctx, int flag);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr h,StringBuilder text,int count);
    [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
    static void Main(string[] args) {
        SetProcessDPIAware();
        int given=int.Parse(args[0]),counter=0;
        var p=Process.GetProcessById(given);
        if(p.ProcessName!="MyStatus" && p.ProcessName!="UiTest") return;
        Console.WriteLine(p.ProcessName+" pid "+given+" running. Working set MB "+p.WorkingSet64/1048576);
        EnumWindows(delegate(IntPtr h,IntPtr ignore){
            uint pid; GetWindowThreadProcessId(h,out pid);
            if(pid!=given)return true;
            var title=new StringBuilder(100); GetWindowText(h,title,100);
            if(!IsWindowVisible(h)) {if(title.ToString().StartsWith("MyStatus"))Console.WriteLine("hidden "+title);return true;}
            RECT r;GetWindowRect(h,out r);
            int width=r.r-r.l,height=r.b-r.t;
            Console.WriteLine("visible "+title+" "+r.l+","+r.t+" "+width+"x"+height);
            if(width>100 && width<5200 && height>50 && height<3000 && title.ToString().StartsWith("MyStatus"))
            using(var bitmap = new Bitmap(width,height,PixelFormat.Format24bppRgb)) {
                using(var g=Graphics.FromImage(bitmap)){
                    var dc=g.GetHdc(); var ok=PrintWindow(h,dc,2);g.ReleaseHdc(dc);
                    if(!ok) return true;
                }
                bitmap.Save(args[1]+(++counter)+".png",ImageFormat.Png);
            }
            return true;
        },IntPtr.Zero);
    }
}
