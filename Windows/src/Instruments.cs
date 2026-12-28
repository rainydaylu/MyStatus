using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;

namespace MyStatus
{
    internal static class Display
    {
        [DllImport("kernel32.dll")] static extern ulong GetTickCount64();
        internal static string Uptime()
        {
            var t = TimeSpan.FromMilliseconds(GetTickCount64());
            if (t.TotalHours<1) return t.Minutes+" 分钟";
            return (t.Days > 0 ? t.Days+" 天 " : "") + t.Hours+" 小时 "+t.Minutes+" 分";
        }
        internal static string Percent(double n) {return double.IsNaN(n)?"—":n.ToString("0")+"%";}
        internal static string Space(double n) {return double.IsNaN(n)?"—":n.ToString("0.#")+" GB";}
        internal static string Speed(double n)
        {
            if (double.IsNaN(n)) return "—";
            var units=new[]{"B/s","KB/s","MB/s","GB/s"};
            int i=0;
            while (n>=1024 && i<3) { n/=1024; i++; }
            return n.ToString(n<100 && i>0 ? "0.#":"0")+" "+units[i];
        }
    }

    // Retain only measured samples. Missing readings and sleep intervals stay blank.
    internal sealed class History
    {
        internal readonly List<Sample> Points = new List<Sample>();
        internal readonly Extra Extra=new Extra();
        internal Preferences Options;
        internal readonly List<Sample>[] Archive={new List<Sample>(),new List<Sample>(),new List<Sample>()};
        readonly List<Sample>[] inProgress={new List<Sample>(),new List<Sample>(),new List<Sample>()};
        internal static readonly int[] Range={60,300,3600,18000};
        internal static readonly string[] Caption={"1 分钟","5 分钟","1 小时","5 小时"};
        internal Sample Last = new Sample();
        static double Mean(IEnumerable<Sample> samples,Func<Sample,double> selector)
        {return samples.Select(selector).Where(v=>!double.IsNaN(v)).DefaultIfEmpty(double.NaN).Average();}
        internal static Sample Bucket(List<Sample> items)
        {
            return new Sample {Time=items.Last().Time,Cpu=Mean(items,x=>x.Cpu),Memory=Mean(items,x=>x.Memory),
                Up=Mean(items,x=>x.Up),Down=Mean(items,x=>x.Down),ReadBps=Mean(items,x=>x.ReadBps),
                WriteBps=Mean(items,x=>x.WriteBps),Battery=Mean(items,x=>x.Battery)};
        }
        internal void Add(Sample next)
        {
            if (Points.Count > 0 && (next.Time-Last.Time).TotalSeconds>10)
                next.Cpu=next.Down=next.Up=next.ReadBps=next.WriteBps=double.NaN;
            Points.RemoveAll(q => (next.Time-q.Time).TotalSeconds>60 || next.Time<q.Time);
            Points.Add(next); Last=next;
            for(int i=0;i<Archive.Length;i++){
                int step=Range[i+1]/60;var q=inProgress[i];var a=Archive[i];
                if(q.Count>0 && (next.Time-q[0].Time).TotalSeconds>=step){a.Add(Bucket(q));q.Clear();}
                q.Add(next);a.RemoveAll(x=>(next.Time-x.Time).TotalSeconds>Range[i+1]||x.Time>next.Time);
            }
        }
        internal static double Metric(Sample s,Kind k,bool second)
        {
            switch(k)
            {
                case Kind.Cpu: return s.Cpu;
                case Kind.Ram: return s.Memory;
                case Kind.Network: return second?s.Up:s.Down;
                case Kind.Disk: return second?s.WriteBps:s.ReadBps;
                default: return s.Battery;
            }
        }
        internal double Peak(Kind k, bool second)
        {
            return Points.Select(q=>Metric(q,k,second)).Where(n=>!double.IsNaN(n)).DefaultIfEmpty(double.NaN).Max();
        }
    }

    internal sealed class Instrument : FrameworkElement
    {
        internal readonly Kind Kind;
        readonly History data;
        readonly Palette p;
        readonly bool compact, detail, large;
        readonly int period;
        internal string Caption{get{return History.Caption[period];}}
        readonly Brush color;
        DrawingContext g;
        double w;

        internal Instrument(Kind kind,History history,Palette palette,bool small,bool expanded,bool bigger=false)
        {
            Kind=kind; data=history; p=palette; compact=small; detail=expanded;
            color=p.Hues[(int)Kind];large=bigger;
            period=expanded&&data.Options!=null?data.Options.Num("range"+kind,0,0,3):0;
            Height=detail?(Kind==Kind.Network||Kind==Kind.Disk?258:218):
                CardLayout.HeightFor(kind,large?3:small?1:2);
            IsHitTestVisible=false;
        }
        double Text(string str,double x,double y,double size,Brush brush,bool bold=false,bool right=false,double limit=0,
            bool symbol=false)
        {
            var type=new Typeface(symbol?Glass.Symbols:Glass.UI,FontStyles.Normal,
              bold ? FontWeights.SemiBold:FontWeights.Normal,FontStretches.Normal);
            var f=new FormattedText(str??"",CultureInfo.CurrentUICulture,FlowDirection.LeftToRight,
                type,size,brush,VisualTreeHelper.GetDpi(this).PixelsPerDip);
            if (limit>0) { f.MaxTextWidth=limit; f.MaxLineCount=1; f.Trimming=TextTrimming.CharacterEllipsis; }
            g.DrawText(f,new Point(right?x-f.Width:x,y+(size-f.Height)*.5));
            return f.Width;
        }
        void Track(double x,double y,double width,double height,double ratio,Brush fill)
        {
            // During a scale change the old visual can be measured at the new window width.
            if(!(width>0&&height>0))return;
            var rect=new Rect(x,y,width,height);
            g.DrawRoundedRectangle(p.Track,null,rect,height/2,height/2);
            if (double.IsNaN(ratio)||ratio<=0) return;
            rect.Width=Math.Min(width,Math.Max(height,ratio*width));
            g.DrawRoundedRectangle(fill,null,rect,height/2,height/2);
        }
        void Ring(double x,double y,double radius,double percent)
        {
            double stroke=radius/5;
            g.DrawEllipse(null,new Pen(p.Track,stroke),new Point(x,y),radius,radius);
            if (!(percent>0)) return;
            double angle=Math.Min(99.999,percent)*Math.PI/50;
            var path=new StreamGeometry();
            using (var c=path.Open())
            {
                c.BeginFigure(new Point(x,y-radius),false,false);
                c.ArcTo(new Point(x+Math.Sin(angle)*radius,y-Math.Cos(angle)*radius),
                    new Size(radius,radius),0,angle>Math.PI,SweepDirection.Clockwise,true,false);
            }
            path.Freeze();
            g.DrawGeometry(null,new Pen(color,stroke){StartLineCap=PenLineCap.Round,EndLineCap=PenLineCap.Round},path);
        }
        void Bars(double x,double y,double width,double height,bool second,bool inverted,bool axis)
        {
            bool transfer=Kind==Kind.Network || Kind==Kind.Disk;
            var series=period==0?data.Points:data.Archive[period-1].Concat(new[]{data.Last}).ToList();
            double max=transfer?series.Select(q=>History.Metric(q,Kind,second)).Where(v=>!double.IsNaN(v)).DefaultIfEmpty(double.NaN).Max():100;
            var brush=second?p.Pink:color;
            if (axis)
            {
                Text(transfer?Display.Speed(max):"100%",x,y,11,p.Sub);
                Text("0",x,y+height-10,11,p.Sub);
                x+=76; width-=76;
            }
            double step=width/60.0;
            var bottom=inverted?y:y+height;
            g.DrawLine(new Pen(p.Track,1),new Point(x,bottom),new Point(x+width,bottom));
            if (axis)
            {
                foreach(double factor in new[]{0.0,.5})
                    g.DrawLine(new Pen(p.Track,.8),new Point(x,y+factor*height),new Point(x+width,y+factor*height));
            }
            if (!(max>0)) return;
            int last=-1;
            for(int i=series.Count-1;i>=0;i--)
            {
                var s=series[i];
                int pos=(int)Math.Round((data.Last.Time-s.Time).TotalSeconds*60/History.Range[period]);
                if(pos>=60||pos<0||pos==last) continue;
                double n=History.Metric(s,Kind,second);
                if (!(n>0)) continue;
                double h=Math.Max(1.3,height*Math.Min(n/max,1));
                // A delta measured over five seconds occupies those five seconds.
                // Never draw through a missing interval (standby, interrupted sampling).
                int span=1;
                if (i>0&&period==0)
                {
                    double dt=(s.Time-data.Points[i-1].Time).TotalSeconds;
                    if(dt<=6.5) span=Math.Min(60-pos,Math.Max(1,(int)Math.Round(dt)));
                }
                double gap=step>3?1.4:.65;
                g.DrawRoundedRectangle(brush,null,new Rect(x+width-(pos+span)*step+gap*.5,
                       inverted?bottom:bottom-h,Math.Max(.8,span*step-gap),h),step*.18,step*.18);
                last=pos;
            }
        }
        void Header()
        {
            Text(Preferences.Icons[(int)Kind],0,3,16,color,false,false,0,true);
            Text(Kind==Kind.Cpu?"CPU":Lang.T(Preferences.Names[(int)Kind]),23,4,14,p.Ink,true);
            if (compact) return;
            var s=data.Last;
            string hint="";
            switch(Kind) {
                case Kind.Cpu: hint=Environment.ProcessorCount+" 个逻辑处理器"; break;
                case Kind.Ram: hint=Display.Space(s.MemoryUsedGB)+" / "+Display.Space(s.MemoryTotalGB); break;
                case Kind.Network: hint=s.Adapter.Length>0?s.Adapter:"未连接"; break;
                case Kind.Disk: hint=s.Drive+"   可用 "+Display.Space(s.FreeGB); break;
                case Kind.Power: hint=data.Extra.TimeLeft; break;
            }
            Text(hint,w,5,12,p.Sub,false,true,w-86);
        }
        void Detail()
        {
            var s=data.Last;
            bool transfer=Kind==Kind.Network || Kind==Kind.Disk;
            if (transfer)
            {
                for (int i=0;i<2;i++)
                {
                    bool second=i==1;
                    double y=12+i*116;
                    string label=Kind==Kind.Network?(second?"↑  上传":"↓  下载"):(second?"写入":"读取");
                    Text(Lang.T(label),0,y,14,second?p.Pink:color,true);
                    Text(Display.Speed(History.Metric(s,Kind,second)),w,y-2,17,p.Ink,true,true);
                    Bars(0,y+28,w,62,second,false,true);
                }
                Text(Caption+"前",76,241,11,p.Sub); Text(Lang.T("现在"),w,241,11,p.Sub,false,true);
            }
            else
            {
                var n=History.Metric(s,Kind,false);
                string msg=Kind==Kind.Cpu ? Environment.ProcessorCount+" 个逻辑处理器":
                 Kind==Kind.Ram ? "可用 "+Display.Space(s.MemoryTotalGB-s.MemoryUsedGB) :
                 s.OnAC?"已接通电源":"使用电池";
                Text(Display.Percent(n),0,12,29,color,true); Text(msg,w,23,13,p.Sub,false,true);
                if (Kind==Kind.Power && double.IsNaN(n))
                {
                    Text("系统没有提供电池电量",0,98,14,p.Sub);
                }
                else
                {
                    Bars(0,62,w,89,false,false,true);
                    Text(Caption+"前",76,161,11,p.Sub); Text(Lang.T("现在"),w,161,11,p.Sub,false,true);
                }
                string bottom=Kind==Kind.Cpu ? "峰值  "+Display.Percent(data.Peak(Kind,false)):
                   Kind==Kind.Ram?"已用 "+Display.Space(s.MemoryUsedGB)+"   /   总计 "+Display.Space(s.MemoryTotalGB):
                   "本次运行  "+Display.Uptime();
                Text(bottom,0,196,13,p.Sub);
            }
        }
        internal static string Status(Kind k,Extra ex)
        {
            switch(k){
                case Kind.Sound:return ex.Muted?"静音":Display.Percent(ex.Volume);
                case Kind.Display:return ex.Screens.Count==0?"正在检测":ex.Screens[0].Light<0?"显示设置":ex.Screens[0].Light+"%";
                case Kind.Wifi:return ex.Wifi;
                case Kind.Bluetooth:return ex.Bt;
                case Kind.Input:return ex.Layout;
                case Kind.Sensors:return ex.Sensors.FirstOrDefault()??"系统未提供读数";
                case Kind.Uptime:return Display.Uptime();
                default:return "";
            }
        }
        protected override void OnRender(DrawingContext dc)
        {
            base.OnRender(dc);
            if (ActualWidth<110) return;
            g=dc; w=ActualWidth;
            var s=data.Last;
            if (detail) { Detail(); g=null; return; }
            if(Kind>=Kind.Uptime)
            {
                var ex=data.Extra;
                Text(Preferences.Icons[(int)Kind],0,3,16,color,false,false,0,true);
                Text(Lang.T(Preferences.Names[(int)Kind]),23,4,14,p.Ink,true);
                if(Kind==Kind.Uptime){
                    if(compact)Text(Display.Uptime(),0,29,12,p.Sub,false,false,w);
                    else Text(Display.Uptime(),w,4,13,p.Sub,false,true);
                    g=null;return;
                }
                string status=Lang.T(Status(Kind,ex));
                if(Kind==Kind.Sound||Kind==Kind.Display){
                    double n=Kind==Kind.Sound?ex.Volume:ex.Screens.Count>0?ex.Screens[0].Light:-1;
                    if(n>=0){
                        Text(status,w,4,12,p.Sub,false,true,w-67);
                        Track(0,33,w,5,n/100,color);
                        g.DrawEllipse(Brushes.White,new Pen(p.Track,1),new Point(Math.Min(w-4,Math.Max(4,n*w/100)),35.5),5,5);
                    }else Text(status,0,29,12,p.Sub,false,false,w);
                }
                else if(Kind==Kind.Sensors&&large){
                    int y=34;foreach(string item in ex.Sensors.DefaultIfEmpty("系统未提供传感器读数").Take(5)){Text(item,0,y,12,p.Sub,false,false,w);y+=21;}
                }else Text(status,0,29,12,p.Sub,false,false,w);
                g=null;return;
            }
            Header();
            double value=History.Metric(s,Kind,false);
            if (Kind==Kind.Cpu||Kind==Kind.Ram)
            {
                string num=double.IsNaN(value)?"—":value.ToString("0");
                double end=Text(num,0,compact?28:35,compact?26:30,p.Ink,true);
                if(!double.IsNaN(value)) Text("%",end+2,compact?38:46,compact?14:16,p.Sub,true);
                Ring(w-18,compact?41:49,15,value);
                if(large){
                    Bars(0,72,w,34,false,false,false);
                    if(Kind==Kind.Cpu){
                        var cores=data.Extra.Load;
                        if(cores.Length==0)Text("峰值  "+Display.Percent(data.Peak(Kind,false)),0,120,13,p.Sub);
                        else {
                            double pitch=w/cores.Length;
                            for(int i=0;i<cores.Length;i++)
                                if(pitch>=14)Ring(pitch*(i+.5),124,Math.Min(9,pitch*.35),cores[i]);
                                else {
                                    double bw=pitch*.72;
                                    double fill=double.IsNaN(cores[i])?0:Math.Max(0,Math.Min(20,cores[i]/5));
                                    g.DrawRectangle(p.Track,null,new Rect(i*pitch,115,bw,20));
                                    g.DrawRectangle(color,null,new Rect(i*pitch,135-fill,bw,fill));
                                }
                        }
                    }else Text("可用  "+Display.Space(s.MemoryTotalGB-s.MemoryUsedGB),0,120,13,p.Sub);
                }else if (!compact) Bars(0,73,w,30,false,false,false);
                else Bars(0,61,w,20,false,false,false);
            }
            else if (Kind==Kind.Network||Kind==Kind.Disk)
            {
                bool net=Kind==Kind.Network;
                var a=net?"↓":"读"; var b=net?"↑":"写";
                var av=Display.Speed(value); var bv=Display.Speed(History.Metric(s,Kind,true));
                if (compact)
                {
                    Text(a,0,27,14,p.Blue,true); Text(av,21,27,14,p.Ink,true);
                    Text(b,0,47,14,p.Pink,true); Text(bv,21,47,14,p.Ink,true);
                    Bars(0,65,w,8,false,false,false); Bars(0,75,w,8,true,true,false);
                }
                else
                {
                    if(!net) Track(0,32,w,6,1-s.FreeGB/s.DiskGB,color);
                    double y=net?33:52;
                    Text(a,0,y,15,p.Blue,true); Text(av,21,y,15,p.Ink,true);
                    double end=Text(bv,w,y,15,p.Ink,true,true);
                    Text(b,w-end-8,y,15,p.Pink,true,true);
                    if(!net && large){Bars(0,88,w,22,false,false,false);Bars(0,112,w,22,true,true,false);}
                    if (net)
                    {
                        Bars(0,59,w,large?37:12,false,false,false);
                        Bars(0,large?98:73,w,large?37:12,true,true,false);
                    }
                }
            }
            else
            {
                string status = s.OnAC ? "已接通电源" : double.IsNaN(s.Battery) ? "未检测到电池" : "使用电池";
                if (compact)
                {
                    Text(Display.Percent(s.Battery),0,27,24,p.Ink,true);
                    Text(status,0,56,12,p.Sub,false,false,w);
                    Track(0,76,w,5,s.Battery/100,color);
                }
                else
                {
                    Text(Lang.T(status),0,31,12,p.Sub,false,false,w-52);
                    if(!double.IsNaN(s.Battery))
                    {
                        if(w>=174)Track(108,34,w-162,6,s.Battery/100,color);
                        Text(Display.Percent(s.Battery),w,29,14,p.Ink,true,true);
                    }
                }
            }
            g=null;
        }
    }
}
