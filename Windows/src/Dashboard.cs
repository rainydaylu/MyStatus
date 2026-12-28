using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using System.Windows.Interop;
using System.Windows.Input;
using System.Windows.Media;

namespace MyStatus
{
    internal sealed partial class Dashboard : Glass
    {
        readonly Host host;
        readonly Preferences prefs;
        readonly List<Instrument> faces=new List<Instrument>();
        readonly DispatcherTimer hover=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(245)};
        readonly DispatcherTimer leave=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(330)};
        internal Detail Flyout;
        Border target,focus;
        System.Drawing.Point lastPointer;
        bool sticky, fixedOpen=true;
        internal DateTime AutoHidden;
        internal bool Dark {get {return P.Dark;}}
        internal int Page;
        ScrollViewer body;
        internal Dashboard(Host owner) : base(new Palette(owner.Pref.Dark,owner.Pref.Num("cards",40,0,100)),owner.Pref.Tint,376)
        {
            host=owner; prefs=host.Pref;Depth=prefs.Num("depth",15,0,100);Material=prefs.Num("blur",2,0,2);
            hover.Tick+=delegate {
                hover.Stop();
                if (target!=null && target.IsMouseOver && Page==0) Expand(target,false);
            };
            leave.Tick+=delegate {
                leave.Stop();
                if (!sticky && Flyout!=null && !Flyout.IsMouseOver && (focus==null || !focus.IsMouseOver)) HideDetail();
            };
            SizeChanged+=delegate {Reposition();};
            Deactivated+=delegate { CheckFocus(); };
            PreviewKeyDown+=delegate(object sender,KeyEventArgs e){
                if(e.Key==Key.Escape) { e.Handled=true; Dismiss(); }
            };
            Closing+=delegate(object sender,System.ComponentModel.CancelEventArgs e){
                if (host.Disposed) return;
                e.Cancel=true;
                Dispatcher.BeginInvoke(new Action(Dismiss));
            };
        }
        internal void Reposition()
        {
            if (host.Work.Width<1) return;
            Width=Math.Min(376*prefs.Scale,host.Work.Width-20);
            MaxHeight=host.Work.Height-24;
            Left=host.Work.Right-Width-12; Top=Math.Max(host.Work.Top+12,host.Work.Bottom-ActualHeight-12);
        }
        internal void CheckFocus()
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Background,new Action(delegate{
                if ((clipWindow!=null&&clipWindow.IsActive)||host.Disposed || fixedOpen || !IsVisible || IsActive || (Flyout!=null && Flyout.IsActive) ||
                    (host.Ball!=null && host.Ball.IsActive) || host.InMenu) return;
                AutoHidden=DateTime.UtcNow; Dismiss();
            }));
        }
        internal void Dismiss()
        {
            HideDetail();
            Hide();
            if(Page!=0) {Page=0; Refresh();}
            host.Speed();
        }
        internal void Restyle()
        {
            Depth=prefs.Num("depth",15,0,100);Material=prefs.Num("blur",2,0,2);
            SetGlass(new Palette(prefs.Dark,prefs.Num("cards",40,0,100)),prefs.Tint); Reposition(); host.SyncMini(true); Refresh();
        }
        internal void Navigate(int page) {if(page==1){host.OpenSettings(-1);return;} Page=page; Refresh();}
        internal void Refresh()
        {
            lastPointer=System.Windows.Forms.Cursor.Position; HideDetail(); faces.Clear();
            list=null; filter=null; clipInfo=null; matches=new Clip[0]; ClosePreview();
            var root=new DockPanel{Margin=new Thickness(13,10,13,13)};
            var header=Header();
            header.Margin=new Thickness(3,1,1,10);
            DockPanel.SetDock(header,Dock.Top); root.Children.Add(header);
            if(Page==0)
            {
                var bottom=Footer(); DockPanel.SetDock(bottom,Dock.Bottom); root.Children.Add(bottom);
            }
            var stack=new StackPanel();
            body=new ScrollViewer {HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,
                VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
                PanningMode=PanningMode.VerticalOnly, Content=stack};
            body.ScrollChanged+=delegate(object sender,ScrollChangedEventArgs e){
                if (e.VerticalChange!=0 && Flyout!=null) HideDetail();
            };
            if(Page==0){
                PopulateCards(stack);
                foreach(var item in host.Extensions)if(item.Plugin!=null)
                try{
                    var view=item.Plugin.CreateCard();
                    if(view!=null){var card=Surface(view,14,13);card.Margin=new Thickness(0,8,0,0);stack.Children.Add(card);}
                }catch(Exception e){item.Error=e.Message;}
            }

            if(Page==2) ClipboardView(stack);
            root.Children.Add(body);
            root.LayoutTransform=new ScaleTransform(prefs.Scale,prefs.Scale);Content=root;
        }
        DockPanel Header()
        {
            FrameworkElement left;
            if(Page==0)
            {
                var image=new Image {Width=26,Height=26,Source=Imaging.CreateBitmapSourceFromHIcon(
                    host.Logo.Handle,Int32Rect.Empty, System.Windows.Media.Imaging.BitmapSizeOptions.FromEmptyOptions()),
                    Margin=new Thickness(0,0,9,0)};
                left=Across(image,Label("MyStatus",P.Ink,18,true));
            }
            else left=Across(Glyph("\uE72B","返回",delegate{Navigate(0);}),Label(Page==1?"编辑控制":"剪贴板",P.Ink,16,true));
            var tools=Across(
                Glyph("\uEA3A","悬浮球",host.ToggleMini,prefs.Mini),
                Glyph("\uE718",fixedOpen?"取消固定":"固定面板",delegate{fixedOpen=!fixedOpen;Refresh();},fixedOpen),
                Glyph("\uE711","收起面板  Esc",Dismiss));
            return Pair(left,tools);
        }
        FrameworkElement Footer()
        {
            var clip=ActionButton(Across(RowGlyph("\uE77F"),Label(Lang.T("剪贴板"),P.Ink,13,true)), "打开剪贴板",delegate{Navigate(2);},false,true,37);
            var edit=ActionButton(Across(RowGlyph("\uE713"),Label(Lang.T("编辑控制"),P.Ink,13,true)), "自定义面板",delegate{Navigate(1);},false,true,37);
            var row=new UniformGrid{Rows=1,Columns=2,Margin=new Thickness(0,11,0,0)};
            clip.Margin=new Thickness(0,0,5,0); edit.Margin=new Thickness(5,0,0,0);
            row.Children.Add(clip); row.Children.Add(edit); return row;
        }
        TextBlock RowGlyph(string text)
        {
            var glyph=Label(text,P.Ink,15); glyph.FontFamily=Symbols; glyph.Margin=new Thickness(0,0,7,0);
            return glyph;
        }
        internal void Redraw()
        {
            foreach(var f in faces) f.InvalidateVisual();
            if(Flyout!=null) Flyout.Redraw();
        }
        void PopulateCards(StackPanel panel)
        {
            var cards=new DashboardCards(prefs.Board());
            foreach(var k in cards.Layout.ReadingOrder)cards.Children.Add(CreateCard(k,prefs.Small(k)));
            panel.Children.Add(cards);
        }
        Border CreateCard(Kind k,bool small)
        {
            var face=new Instrument(k,host.Data,P,small,false,prefs.Size[(int)k]==3);
            var box=Surface(face,16,0);
            box.Padding=new Thickness(15,13,15,12);
            box.Height=face.Height; face.Height=double.NaN;
            if(k==Kind.Sound||k==Kind.Display){
                var layer=new Grid();box.Child=layer;layer.Children.Add(face);
                var rail=new Border{Background=Brushes.Transparent,VerticalAlignment=VerticalAlignment.Bottom,Height=20,Cursor=Cursors.SizeWE};
                int pending=0;var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(60)};
                timer.Tick+=delegate{
                    timer.Stop();
                    if(k==Kind.Sound){bool m;host.Info.Volume=Audio.Level(false,out m,pending);}
                    else if(host.Info.Screens.Count>0&&host.Info.Screens[0].Light>=0)host.Brightness(host.Info.Screens[0],pending,false);
                    face.InvalidateVisual();
                };
                Func<bool> active=delegate{return k==Kind.Sound?!double.IsNaN(host.Info.Volume):host.Info.Screens.Count>0&&host.Info.Screens[0].Light>=0;};
                Action<double> move=delegate(double x){
                    pending=(int)Math.Round(Math.Max(0,Math.Min(100,x*100/Math.Max(1,rail.ActualWidth))));
                    if(k==Kind.Sound)host.Info.Volume=pending;
                    face.InvalidateVisual();if(!timer.IsEnabled)timer.Start();
                };
                rail.MouseLeftButtonDown+=delegate(object o,MouseButtonEventArgs e){
                    if(!active())return;hover.Stop();leave.Stop();rail.CaptureMouse();move(e.GetPosition(rail).X);e.Handled=true;};
                rail.MouseMove+=delegate(object o,MouseEventArgs e){
                    if(rail.IsMouseCaptured){move(e.GetPosition(rail).X);e.Handled=true;}
                };
                rail.MouseLeftButtonUp+=delegate(object o,MouseButtonEventArgs e){
                    if(!rail.IsMouseCaptured)return;move(e.GetPosition(rail).X);rail.ReleaseMouseCapture();e.Handled=true;};
                layer.Children.Add(rail);
            }
            box.MouseRightButtonUp+=delegate{host.OpenSettings((int)k);};
            int shine=prefs.Num("glow",20,0,100);
            if(shine>0)box.MouseMove+=delegate(object sender,MouseEventArgs e){
                if(focus==box)return;
                var pos=e.GetPosition(box);
                var brush=new RadialGradientBrush(Color.FromArgb((byte)(shine*1.6),255,255,255),P.Over.Color);
                brush.Center=brush.GradientOrigin=new Point(pos.X/box.ActualWidth,pos.Y/box.ActualHeight);
                box.Background=brush;
            };
            box.Tag=k; box.Focusable=true; box.Cursor=Cursors.Hand;
            System.Windows.Automation.AutomationProperties.SetName(box,Preferences.Names[(int)k]+"详情");
            faces.Add(face);
            box.MouseEnter+=delegate { if(focus==box)leave.Stop(); };
            box.MouseMove+=delegate {
                var point=System.Windows.Forms.Cursor.Position;
                if (point==lastPointer) return;
                lastPointer=point;leave.Stop();
                if (focus==box||target==box) return;
                box.Background=P.Over;
                hover.Stop();target=box;hover.Start();
            };
            box.MouseLeave+=delegate {
                if (target==box) { hover.Stop(); target=null; }
                if (focus!=box) box.Background=P.Card;
                else if(!sticky) leave.Start();
            };
            box.MouseLeftButtonUp+=delegate(object sender,MouseButtonEventArgs e){
                e.Handled=true; box.Focus(); Expand(box,true);
            };
            box.GotKeyboardFocus+=delegate {box.BorderBrush=P.Blue;};
            box.LostKeyboardFocus+=delegate {if(focus!=box) box.BorderBrush=P.Line;};
            box.KeyDown+=delegate(object sender,KeyEventArgs e){
                if(e.Key==Key.Enter||e.Key==Key.Space) {e.Handled=true;Expand(box,true);}
            };
            return box;
        }
        internal void HideDetail()
        {
            hover.Stop(); leave.Stop(); target=null; sticky=false;
            if(focus!=null)
            {
                focus.Background=focus.IsMouseOver?P.Over:P.Card;
                focus.BorderBrush=focus.IsKeyboardFocused?P.Blue:P.Line;
                focus=null;
            }
            if(Flyout!=null) {var old=Flyout; Flyout=null; old.Close();}
        }
        internal void OpenDetail(Kind k)
        {
            UpdateLayout();
            if(body==null)return;
            foreach(DashboardCards row in System.Linq.Enumerable.OfType<DashboardCards>(((StackPanel)body.Content).Children))
                foreach(Border card in row.Children)if((Kind)card.Tag==k){card.BringIntoView();UpdateLayout();Expand(card,true);return;}
            // Settings can request a detail even for a card hidden on the dashboard.
            HideDetail();sticky=true;
            ShowDetail(k,Top);
        }
        internal void Expand(Border box,bool click)
        {
            lastPointer=System.Windows.Forms.Cursor.Position;hover.Stop(); leave.Stop();
            if (focus==box)
            {
                if (click && sticky) HideDetail();
                else if (click) sticky=true;
                return;
            }
            HideDetail(); focus=box; sticky=click;
            box.Background=P.Active; box.BorderBrush=P.Blue;
            ShowDetail((Kind)box.Tag,box.TranslatePoint(new Point(),this).Y+Top);
        }
        void ShowDetail(Kind key,double y)
        {
            Flyout=new Detail(host,P,key);
            Flyout.MouseEnter+=delegate {leave.Stop();};
            Flyout.MouseLeave+=delegate {if(!sticky)leave.Start();};
            Flyout.Left=Math.Max(host.Work.Left+8,Left-Flyout.Width-10);
            Flyout.Top=Math.Min(y,host.Work.Bottom-338);
            Flyout.Show();
            Flyout.Top=Math.Max(host.Work.Top+10,Math.Min(y,host.Work.Bottom-Flyout.ActualHeight-12));
        }
    }
}
