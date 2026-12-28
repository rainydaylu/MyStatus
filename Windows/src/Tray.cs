using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using Forms=System.Windows.Forms;

namespace MyStatus
{
    internal sealed partial class Host
    {
        string iconState="";
        Icon dynamicIcon;
        [DllImport("user32.dll")]internal static extern bool DestroyIcon(IntPtr h);
        bool lightTray;
        [DllImport("user32.dll")]static extern int GetSystemMetrics(int index);
        internal void ReadTrayTheme()
        {
            try{
                lightTray=Convert.ToInt32(Microsoft.Win32.Registry.GetValue(
                    @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize","SystemUsesLightTheme",1))!=0;
            }catch(Exception){lightTray=true;}
        }
        internal static int VolumeDots(double level,bool muted)
        {
            return muted||double.IsNaN(level)?0:Math.Min(5,Math.Max(0,(int)Math.Ceiling(level/20)));
        }
        // Same visual coordinates as the Mac menu item, with clockwise angles in GDI+.
        // Draw at the taskbar's small-icon resolution, with transparent corners.
        internal static Icon TrioIcon(int px,bool light,int battery,bool ac,int signal,int dots)
        {
            using(var bitmap=new Bitmap(px,px,System.Drawing.Imaging.PixelFormat.Format32bppArgb))
            {
                using(var g=Graphics.FromImage(bitmap)){
                    g.SmoothingMode=SmoothingMode.AntiAlias;g.PixelOffsetMode=PixelOffsetMode.Half;
                    g.ScaleTransform(px/22f,px/22f);
                    Color ink=light?Color.FromArgb(26,30,37):Color.White;
                    Color faint=Color.FromArgb(light?80:135,ink);
                    Color charge=battery<0?ink:ac?(light?Color.FromArgb(0,145,73):Color.FromArgb(63,219,125)):
                        battery<=20?(light?Color.FromArgb(205,46,52):Color.FromArgb(255,101,95)):ink;
                    using(var line=new Pen(faint,px<=20?2.05f:1.85f)){
                        line.StartCap=line.EndCap=LineCap.Round;
                        g.DrawArc(line,1.5f,1.5f,19,19,145,250);
                        line.Color=charge;
                        if(battery!=0)g.DrawArc(line,1.5f,1.5f,19,19,145,battery<0?250:battery*2.5f);
                        // Radiowaves, then the connection dot. An absent radio is crossed out.
                        line.Width=px<=20?1.8f:1.6f;
                        line.Color=signal>=3||signal<0?ink:faint;
                        g.DrawArc(line,4.4f,7.6f,13.2f,13.2f,224,92);
                        line.Color=signal>=2||signal<0?ink:faint;
                        g.DrawArc(line,7.5f,10.7f,7,7,223,94);
                        using(var dot=new SolidBrush(signal==0?faint:ink)){
                            g.FillEllipse(dot,9.8f,12.7f,2.4f,2.4f);
                            if(signal<0){
                                g.CompositingMode=CompositingMode.SourceCopy;
                                line.Color=Color.Transparent;line.Width=3.2f;
                                g.DrawLine(line,6.25f,6.8f,15.75f,15.2f);
                                g.CompositingMode=CompositingMode.SourceOver;
                                line.Color=ink;line.Width=1.45f;
                                g.DrawLine(line,6.25f,6.8f,15.75f,15.2f);
                            }
                            if(ac&&battery>=0){
                                dot.Color=charge;
                                g.FillPolygon(dot,new[]{new PointF(11.8f,2.8f),new PointF(9.2f,5.3f),new PointF(10.9f,5.3f),
                                    new PointF(10.2f,7),new PointF(12.9f,4.5f),new PointF(11.3f,4.5f)});
                            }
                            for(int i=0;i<5;i++){
                                double angle=(125-i*17.5)*Math.PI/180;
                                dot.Color=i<dots?ink:faint;
                                g.FillEllipse(dot,9.9f+9.5f*(float)Math.Cos(angle),9.9f+9.5f*(float)Math.Sin(angle),2.2f,2.2f);
                            }
                        }
                    }
                }
                var handle=bitmap.GetHicon();
                try{using(var icon=Icon.FromHandle(handle))return (Icon)icon.Clone();}
                finally{DestroyIcon(handle);}
            }
        }
        void UpdateIcon()
        {
            if(!Pref.Trio){
                tray.Icon=Logo;iconState="";
                if(dynamicIcon!=null){dynamicIcon.Dispose();dynamicIcon=null;}
                return;
            }
            var s=Data.Last;
            int px=Math.Max(16,Math.Min(128,GetSystemMetrics(49))); // SM_CXSMICON
            int battery=double.IsNaN(s.Battery)?-1:Math.Min(100,Math.Max(0,(int)Math.Round(s.Battery)));
            int dots=VolumeDots(Info.Volume,Info.Muted);
            string key=px+"/"+lightTray+"/"+battery+"/"+s.OnAC+"/"+Info.WifiBars+"/"+dots;
            if(key==iconState)return;
            var next=TrioIcon(px,lightTray,battery,s.OnAC,Info.WifiBars,dots);
            tray.Icon=next;iconState=key;
            if(dynamicIcon!=null)dynamicIcon.Dispose();
            dynamicIcon=next;
        }
        void ApplyPlugins()
        {
            Clipboard.Configure(Pref);
            if(!Pref.On("dimmer"))RemoveShades();
            SyncIsland();
        }
        void StopPlugins()
        {
            CloseIsland();
        }
    }

}
