using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;
using Forms=System.Windows.Forms;

namespace MyStatus
{
    internal sealed class FloatingBall : Window
    {
        readonly Host host;
        readonly Grid face=new Grid{Width=62,Height=62,RenderTransformOrigin=new Point(.5,.5)};
        readonly ScaleTransform zoom=new ScaleTransform();
        readonly TextBlock value=Glass.Label("",Brushes.White,18,true);
        readonly TextBlock unit=Glass.Label("",Brushes.White,10,true);
        readonly Gauge gauge=new Gauge();
        readonly StackPanel text=new StackPanel{VerticalAlignment=VerticalAlignment.Center,IsHitTestVisible=false};
        readonly DispatcherTimer hover=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(230)};
        readonly DispatcherTimer leave=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(270)};
        readonly DispatcherTimer feedback=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(1100)};
        internal BallReadings Popup;
        internal Kind? Primary;
        Point start,offset;
        bool moved;
        int volume=-1;
        internal FloatingBall(Host owner)
        {
            host=owner;Title="MyStatus · 悬浮球";
            Width=Height=82;ShowActivated=false;ShowInTaskbar=false;Topmost=true;
            WindowStyle=WindowStyle.None;ResizeMode=ResizeMode.NoResize;
            WindowStartupLocation=WindowStartupLocation.Manual;
            AllowsTransparency=true;Background=Brushes.Transparent;
            FontFamily=Glass.UI;UseLayoutRounding=true;Content=face;
            face.RenderTransform=zoom;face.Cursor=Cursors.Hand;
            value.HorizontalAlignment=unit.HorizontalAlignment=HorizontalAlignment.Center;
            hover.Tick+=delegate{hover.Stop();if(face.IsMouseOver&&!face.IsMouseCaptured)Expand();};
            leave.Tick+=delegate{leave.Stop();if(!face.IsMouseOver&&Popup!=null&&!Popup.IsMouseOver)Collapse();};
            feedback.Tick+=delegate{feedback.Stop();volume=-1;UpdateReadings();};
            face.MouseEnter+=delegate{
                leave.Stop();
                if(!face.IsMouseCaptured){ScaleTo(1.055);hover.Start();}
            };
            face.MouseLeave+=delegate{hover.Stop();if(!face.IsMouseCaptured)ScaleTo(1);ScheduleClose();};
            face.MouseLeftButtonDown+=delegate(object o,MouseButtonEventArgs e){
                Collapse();start=CursorDip();offset=new Point(Left,Top);moved=false;
                if(face.CaptureMouse())ScaleTo(.94);e.Handled=true;
            };
            face.MouseMove+=delegate{
                if(!face.IsMouseCaptured||Mouse.LeftButton!=MouseButtonState.Pressed)return;
                var delta=CursorDip()-start;
                if(!moved&&delta.Length<4)return;
                moved=true;
                Place(offset.X+delta.X,offset.Y+delta.Y,host.WorkAreaAt(Forms.Cursor.Position));
            };
            face.LostMouseCapture+=delegate{ScaleTo(face.IsMouseOver?1.055:1);};
            face.MouseLeftButtonUp+=delegate(object o,MouseButtonEventArgs e){
                if(!face.IsMouseCaptured)return;
                face.ReleaseMouseCapture();e.Handled=true;
                if(moved){
                    host.Pref.Set("orbX",(int)Math.Round(Left));host.Pref.Set("orbY",(int)Math.Round(Top));host.Save();
                }else host.ShowPanel();
            };
            face.MouseRightButtonUp+=delegate(object o,MouseButtonEventArgs e){
                e.Handled=true;hover.Stop();if(Popup==null)Expand();else Collapse();
            };
            face.MouseWheel+=delegate(object o,MouseWheelEventArgs e){
                e.Handled=true;bool muted;double current=Audio.Level(false,out muted);
                if(double.IsNaN(current))return;
                double actual=Audio.Level(false,out muted,Math.Max(0,Math.Min(100,(int)Math.Round(current)+Math.Sign(e.Delta)*3)));
                if(double.IsNaN(actual))return;
                host.Info.Volume=actual;host.Info.Muted=muted;volume=(int)Math.Round(actual);
                feedback.Stop();feedback.Start();UpdateReadings();
            };
            PreviewKeyDown+=delegate(object o,KeyEventArgs e){if(e.Key==Key.Escape){Collapse();e.Handled=true;}};
            Closed+=delegate{feedback.Stop();Collapse();};
            Restyle();
        }
        Point CursorDip()
        {
            var p=Forms.Cursor.Position;return new Point(p.X*host.DeviceScale,p.Y*host.DeviceScale);
        }
        void ScaleTo(double factor)
        {
            var time=TimeSpan.FromMilliseconds(SystemParameters.ClientAreaAnimation?165:0);
            var a=new DoubleAnimation(factor,time){EasingFunction=new CubicEase{EasingMode=EasingMode.EaseOut}};
            zoom.BeginAnimation(ScaleTransform.ScaleXProperty,a);
            zoom.BeginAnimation(ScaleTransform.ScaleYProperty,a);
        }
        internal void Place(double x,double y,Rect work)
        {
            Left=Math.Max(work.Left,Math.Min(x,work.Right-Width));
            Top=Math.Max(work.Top,Math.Min(y,work.Bottom-Height));
        }
        internal void Locate()
        {
            Collapse();
            var home=host.Work;var p=host.Pref;
            int x=p.Num("orbX",int.MinValue,-100000,100000),y=p.Num("orbY",int.MinValue,-100000,100000);
            if(x!=int.MinValue&&y!=int.MinValue){
                var pixel=new System.Drawing.Point((int)((x+Width/2)/host.DeviceScale),(int)((y+Height/2)/host.DeviceScale));
                if(Forms.Screen.AllScreens.Any(s=>s.Bounds.Contains(pixel))){Place(x,y,host.WorkAreaAt(pixel));return;}
            }
            Place(home.Right-Width-6,home.Top+home.Height*.24,home);
        }
        internal void Restyle()
        {
            Collapse();
            var p=new Palette(host.Pref.Dark);
            var prefs=host.Pref;
            var active=prefs.Order.Where(prefs.Readout).ToArray();
            var pick=(Kind)prefs.Num("orbMetric",(int)Kind.Cpu,0,Preferences.Names.Length-1);
            Primary=active.Length==0?(Kind?)null:active.Contains(pick)?pick:active[0];
            face.Children.Clear();
            var fill=new RadialGradientBrush{
                GradientOrigin=new Point(.28,.05),Center=new Point(.36,.26),RadiusX=.85,RadiusY=.85};
            fill.GradientStops.Add(new GradientStop(Palette.Solid(p.Dark?0x38516D:0xFFFFFF).Color,0));
            fill.GradientStops.Add(new GradientStop(Palette.Solid(p.Dark?0x14243C:0xE5F2FF,246).Color,.78));
            fill.GradientStops.Add(new GradientStop(Palette.Solid(p.Dark?0x213756:0xCDE2FC).Color,1));
            var disc=new Ellipse{Fill=fill,Stroke=Palette.Solid(0xFFFFFF,p.Dark?72:242),StrokeThickness=1,
                Effect=new DropShadowEffect{BlurRadius=10,ShadowDepth=2,Opacity=.26,Color=Color.FromRgb(10,28,57)}};
            face.Children.Add(disc);face.Children.Add(gauge);
            value.Foreground=p.Ink;unit.Foreground=p.Dark?Palette.Solid(0xA5D8FF):Palette.Solid(0x24577E);
            if(text.Children.Count==0){text.Children.Add(value);text.Children.Add(unit);}
            face.Children.Add(text);
            gauge.SetTheme(p);UpdateReadings();
        }
        internal void Pick(Kind k)
        {
            if(!host.Pref.Readout(k))return;
            host.Pref.Set("orbMetric",(int)k);host.Save();Primary=k;
            volume=-1;feedback.Stop();Collapse();UpdateReadings();
            if(SystemParameters.ClientAreaAnimation)
                value.BeginAnimation(OpacityProperty,new DoubleAnimation(.1,1,TimeSpan.FromMilliseconds(185)){FillBehavior=FillBehavior.Stop});
        }
        void ScheduleClose(){if(Popup!=null){leave.Stop();leave.Start();}}
        internal void Collapse()
        {
            hover.Stop();leave.Stop();
            if(Popup!=null){var old=Popup;Popup=null;old.Close();}
        }
        internal void Expand()
        {
            if(Popup!=null||!IsVisible||face.IsMouseCaptured)return;
            hover.Stop();leave.Stop();
            var pixel=new System.Drawing.Point((int)((Left+Width/2)/host.DeviceScale),(int)((Top+Height/2)/host.DeviceScale));
            var work=host.WorkAreaAt(pixel);
            var panel=new BallReadings(this,host);
            Popup=panel;panel.Owner=this;
            panel.MouseEnter+=delegate{leave.Stop();};
            panel.MouseLeave+=delegate{ScheduleClose();};
            panel.Closed+=delegate{if(Popup==panel)Popup=null;};
            panel.Present(new Rect(Left,Top,Width,Height),work);
        }
        internal void UpdateReadings()
        {
            var s=host.Data.Last;
            Kind? k=volume>=0?Kind.Sound:Primary;
            double percent=double.NaN;
            string amount="",caption="";
            switch(k){
                case Kind.Cpu:percent=s.Cpu;caption="CPU";break;
                case Kind.Ram:percent=s.Memory;caption="RAM";break;
                case Kind.Power:percent=s.Battery;caption=Lang.T("电池");break;
                case Kind.Sound:percent=volume>=0?volume:host.Info.Volume;caption=host.Info.Muted?"静音":Lang.T("音量");break;
                case Kind.Display:
                    if(host.Info.Screens.Count>0&&host.Info.Screens[0].Light>=0)percent=host.Info.Screens[0].Light;
                    caption=Lang.T("亮度");break;
                case Kind.Network:case Kind.Disk:
                    bool net=k==Kind.Network;double n=net?s.Down:s.ReadBps;
                    var parts=Display.Speed(n).Split(' ');amount=parts[0];
                    caption=(net?"↓ ":"读 ")+(parts.Length>1?parts[1]:"");
                    double peak=host.Data.Peak(k.Value,false);
                    if(peak>0)percent=n/peak*100;
                    break;
                case null:amount="M";caption="Status";break;
                default:
                    amount=Preferences.Icons[(int)k.Value];caption=Lang.T(Preferences.Names[(int)k.Value]);break;
            }
            if(amount=="")amount=Display.Percent(percent);
            bool symbol=amount.Length==1&&amount[0]>=0xE000;
            value.FontFamily=symbol?Glass.Symbols:Glass.UI;
            value.FontSize=amount.Length<=3?18:amount.Length==4?16:13;value.Text=amount;
            unit.FontSize=caption.Length>5?9:10;unit.MaxWidth=46;unit.Text=caption;
            gauge.MoveTo(percent);
            System.Windows.Automation.AutomationProperties.SetName(face,caption+" "+amount);
            if(Popup!=null)Popup.RefreshValues();
        }
    }

    internal sealed class Gauge:FrameworkElement
    {
        static readonly DependencyProperty ProgressProperty=DependencyProperty.Register("Progress",typeof(double),typeof(Gauge),
            new FrameworkPropertyMetadata(0.0,FrameworkPropertyMetadataOptions.AffectsRender));
        Pen track,active;
        double last=-1;
        internal void SetTheme(Palette palette)
        {
            track=new Pen(Palette.Solid(palette.Dark?0xFFFFFF:0x1A6DCF,palette.Dark?38:30),3.1);
            var gradient=new LinearGradientBrush(palette.Dark?Color.FromRgb(99,228,255):Color.FromRgb(0,176,220),
                palette.Dark?Color.FromRgb(108,142,255):Color.FromRgb(34,95,232),55);
            active=new Pen(gradient,3.2){StartLineCap=PenLineCap.Round,EndLineCap=PenLineCap.Round};
            active.Freeze();track.Freeze();InvalidateVisual();
        }
        internal void MoveTo(double percent)
        {
            double n=double.IsNaN(percent)?0:Math.Max(0,Math.Min(1,percent/100));
            if(Math.Abs(last-n)<.001)return;
            var from=(double)GetValue(ProgressProperty);
            SetValue(ProgressProperty,n);
            if(last>=0&&SystemParameters.ClientAreaAnimation)
                BeginAnimation(ProgressProperty,new DoubleAnimation(from,n,TimeSpan.FromMilliseconds(330)){
                    FillBehavior=FillBehavior.Stop,EasingFunction=new CubicEase{EasingMode=EasingMode.EaseOut}});
            last=n;
        }
        protected override void OnRender(DrawingContext g)
        {
            double n=(double)GetValue(ProgressProperty);
            g.DrawEllipse(null,track,new Point(31,31),26.5,26.5);
            if(n<=0)return;
            double t=Math.Min(n,.99999)*Math.PI*2;
            var path=new StreamGeometry();
            using(var c=path.Open()){
                c.BeginFigure(new Point(31,4.5),false,false);
                c.ArcTo(new Point(31+26.5*Math.Sin(t),31-26.5*Math.Cos(t)),new Size(26.5,26.5),0,n>.5,SweepDirection.Clockwise,true,true);
            }
            path.Freeze();g.DrawGeometry(null,active,path);
        }
    }
}

namespace MyStatus
{
    internal sealed class BallReadings:Glass
    {
        readonly Host host;
        readonly Dictionary<Kind,TextBlock> values=new Dictionary<Kind,TextBlock>();
        readonly Border body;
        internal BallReadings(FloatingBall ball,Host h):base(new Palette(h.Pref.Dark),0,264)
        {
            host=h;Title="MyStatus · 悬浮球读数";ShowActivated=false;
            var layout=new DockPanel();
            var header=Label(Lang.T("实时读数"),P.Ink,13,true);header.Margin=new Thickness(9,0,0,0);
            var settings=Glyph("\uE713","悬浮球设置",delegate{ball.Collapse();h.OpenSettings(-2);});
            var close=Glyph("\uE711","关闭悬浮球",h.ToggleMini);
            settings.FontSize=14;close.FontSize=12;
            var head=Pair(header,Across(settings,close));head.Margin=new Thickness(0,0,0,4);
            DockPanel.SetDock(head,Dock.Top);layout.Children.Add(head);
            var items=new StackPanel();
            foreach(var k in h.Pref.Order.Where(h.Pref.Readout)){
                var key=k;
                bool selected=key==ball.Primary;
                var result=Label("",P.Ink,12,true);result.TextAlignment=TextAlignment.Right;
                var glyph=Label(Preferences.Icons[(int)k],selected?P.Blue:P.Sub,15);glyph.FontFamily=Symbols;glyph.Width=23;
                string name=k==Kind.Cpu?"CPU":Lang.T(Preferences.Names[(int)k]);
                var caption=Label(name,selected?P.Blue:P.Sub,12,selected);
                var left=Across(glyph,caption);left.Margin=new Thickness(0,0,6,0);
                var row=new DockPanel();row.Children.Add(left);row.Children.Add(result);
                var b=ActionButton(row,name,delegate{ball.Pick(key);},selected,false,36);
                var factory=new FrameworkElementFactory(typeof(Border));
                factory.SetValue(Border.CornerRadiusProperty,new CornerRadius(6));
                factory.SetValue(Border.BackgroundProperty,new TemplateBindingExtension(Control.BackgroundProperty));
                factory.SetValue(Border.PaddingProperty,new Thickness(9,0,9,0));
                var presenter=new FrameworkElementFactory(typeof(ContentPresenter));
                presenter.SetValue(FrameworkElement.VerticalAlignmentProperty,VerticalAlignment.Center);
                factory.AppendChild(presenter);b.Template=new ControlTemplate(typeof(Button)){VisualTree=factory};
                values.Add(key,result);items.Children.Add(b);
            }
            if(values.Count==0)items.Children.Add(ActionButton("选择读数",null,delegate{ball.Collapse();h.OpenSettings(-2);},true));
            layout.Children.Add(new ScrollViewer{Content=items,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,PanningMode=PanningMode.VerticalOnly});
            body=new Border{Padding=new Thickness(6),Child=layout};Content=body;
            SourceInitialized+=delegate{FlyoutSurface(body);};
            PreviewKeyDown+=delegate(object o,KeyEventArgs e){if(e.Key==Key.Escape){ball.Collapse();e.Handled=true;}};
            RefreshValues();
        }
        internal void RefreshValues()
        {
            var s=host.Data.Last;
            foreach(var kv in values){
                var l=kv.Value;
                switch(kv.Key){
                    case Kind.Cpu:l.Text=Display.Percent(s.Cpu);break;
                    case Kind.Ram:l.Text=Display.Percent(s.Memory);break;
                    case Kind.Network:l.Text="↓ "+Display.Speed(s.Down)+"   ↑ "+Display.Speed(s.Up);break;
                    case Kind.Disk:l.Text="读 "+Display.Speed(s.ReadBps)+"  写 "+Display.Speed(s.WriteBps);break;
                    case Kind.Power:l.Text=Display.Percent(s.Battery);break;
                    default:l.Text=Instrument.Status(kv.Key,host.Info);break;
                }
            }
        }
        internal void Present(Rect ball,Rect work)
        {
            var leftSide=ball.Left-work.Left>=Width+8;
            MaxHeight=Math.Max(100,work.Height-20);
            Left=Math.Max(work.Left+6,Math.Min(work.Right-Width-6,leftSide?ball.Left-Width:ball.Right));
            body.Measure(new Size(Width,MaxHeight));
            Top=Math.Max(work.Top+6,Math.Min(work.Bottom-body.DesiredSize.Height-6,ball.Top+(ball.Height-body.DesiredSize.Height)/2));
            Show();
            if(SystemParameters.ClientAreaAnimation){
                var transform=new TranslateTransform();body.RenderTransform=transform;
                var time=TimeSpan.FromMilliseconds(160);
                transform.BeginAnimation(TranslateTransform.XProperty,new DoubleAnimation(leftSide?10:-10,0,time){
                    EasingFunction=new CubicEase{EasingMode=EasingMode.EaseOut},FillBehavior=FillBehavior.Stop});
                body.BeginAnimation(OpacityProperty,new DoubleAnimation(0,1,time){FillBehavior=FillBehavior.Stop});
            }
        }
    }
}
