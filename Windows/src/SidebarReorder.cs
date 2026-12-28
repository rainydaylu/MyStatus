using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;

namespace MyStatus
{
    internal sealed partial class SettingsWindow
    {
        readonly Dictionary<Kind,Border> sidebarRows=new Dictionary<Kind,Border>();
        readonly Dictionary<Kind,Button> sidebarGrips=new Dictionary<Kind,Button>();
        readonly Dictionary<Kind,Border> previewTargets=new Dictionary<Kind,Border>();
        Canvas marker;
        DragState reorder;

        // Slot positions stay fixed in content coordinates while their visuals slide.
        sealed class DragState
        {
            internal Kind[] Items;
            internal int From,To;
            internal double[] Tops;
            internal double Grab;
            internal Brush Original;
            internal Point Pointer;
            internal CardLayout Preview;
            internal readonly DispatcherTimer Edge=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(28)};
        }

        Button SidebarGrip(Kind item,string title)
        {
            var lines=new StackPanel{Width=16,VerticalAlignment=VerticalAlignment.Center,IsHitTestVisible=false};
            for(int i=0;i<3;i++)
                lines.Children.Add(new Border{Height=1.6,Margin=new Thickness(0,1.6,0,1.6),CornerRadius=new CornerRadius(.8),Background=P.Sub});
            var grip=ActionButton(lines,Lang.T("拖动排序")+" "+title,delegate{},false,false,30);
            grip.Width=38;grip.Padding=new Thickness(0);grip.Cursor=Cursors.SizeNS;
            AutomationProperties.SetAutomationId(grip,"Reorder."+item);
            grip.MouseEnter+=delegate{lines.Opacity=1;};
            grip.MouseLeave+=delegate{lines.Opacity=.77;};
            lines.Opacity=.77;
            grip.PreviewKeyDown+=delegate(object o,KeyEventArgs e){
                if(reorder!=null||(e.Key!=Key.Up&&e.Key!=Key.Down))return;
                e.Handled=true;
                var items=VisibleItems();
                int from=Array.IndexOf(items,item),to=from+(e.Key==Key.Up?-1:1);
                if(from<0||to<0||to>=items.Length)return;
                CommitMove(items,from,to,0);
                sidebarGrips[item].Focus();sidebarGrips[item].BringIntoView();
            };
            return grip;
        }

        void RegisterSidebarRow(Kind item,Border row,Button title,Button grip)
        {
            sidebarRows[item]=row;sidebarGrips[item]=grip;
            foreach(var b in new[]{title,grip}){
                Point origin=new Point();
                b.PreviewMouseLeftButtonDown+=delegate(object o,MouseButtonEventArgs e){
                    origin=e.GetPosition(leftScroll);
                };
                b.PreviewMouseMove+=delegate(object o,MouseEventArgs e){
                    if(reorder!=null||!b.IsMouseCaptured||e.LeftButton!=MouseButtonState.Pressed)return;
                    var here=e.GetPosition(leftScroll);
                    if((here-origin).Length<4)return;
                    if(!BeginReorder(item,origin))return;
                    e.Handled=true;TrackReorder(here);
                };
            }
        }

        FrameworkElement SidebarViewport()
        {
            // Share the StackPanel's coordinates and draw the guide under the lifted row.
            marker=new Canvas{Height=0,IsHitTestVisible=false,Visibility=Visibility.Collapsed};
            Panel.SetZIndex(marker,1);
            var line=new Border{Height=2,Background=P.Blue,CornerRadius=new CornerRadius(1)};
            Canvas.SetTop(line,2.5);Canvas.SetLeft(line,3);
            marker.Children.Add(line);
            marker.Children.Add(new Border{Width=7,Height=7,CornerRadius=new CornerRadius(4),Background=P.Blue});
            sidebar.Children.Insert(0,marker);
            leftScroll.PreviewMouseMove+=delegate(object o,MouseEventArgs e){
                if(reorder==null)return;
                if(e.LeftButton==MouseButtonState.Released){EndReorder(false);return;}
                TrackReorder(e.GetPosition(leftScroll));e.Handled=true;
            };
            leftScroll.PreviewMouseLeftButtonUp+=delegate(object o,MouseButtonEventArgs e){
                if(reorder==null)return;
                e.Handled=true;TrackReorder(e.GetPosition(leftScroll));EndReorder(true);
            };
            leftScroll.LostMouseCapture+=delegate(object o,MouseEventArgs e){
                if(e.OriginalSource==leftScroll)EndReorder(false);
            };
            leftScroll.ScrollChanged+=delegate(object o,ScrollChangedEventArgs e){
                if(reorder!=null&&e.VerticalChange!=0)TrackReorder(reorder.Pointer);
            };
            return leftScroll;
        }

        Kind[] VisibleItems(){return p.Order.Where(k=>sidebarRows[k].Visibility==Visibility.Visible).ToArray();}

        bool BeginReorder(Kind item,Point origin)
        {
            var keys=VisibleItems();int index=Array.IndexOf(keys,item);
            if(editing!=null||reorder!=null||index<0||(keys.Length<2&&!Editor)||!leftScroll.CaptureMouse())return false;
            var row=sidebarRows[item];
            var drag=new DragState{Items=keys,From=index,To=index,Original=row.Background,
                Tops=keys.Select(k=>VisualTreeHelper.GetOffset(sidebarRows[k]).Y).ToArray()};
            reorder=drag;
            drag.Grab=origin.Y-sidebar.TranslatePoint(new Point(),leftScroll).Y-drag.Tops[index];
            drag.Edge.Tick+=delegate{
                if(reorder!=drag)return;
                int direction=EdgeDirection(drag);
                if(direction==0){drag.Edge.Stop();return;}
                leftScroll.ScrollToVerticalOffset(leftScroll.VerticalOffset+direction*10);
            };
            leftScroll.Cursor=Cursors.SizeNS;leftScroll.ForceCursor=true;
            Panel.SetZIndex(row,2);
            row.Background=Palette.Solid(P.Dark?0x30425A:0xFFFFFF,255);
            row.Effect=new DropShadowEffect{Color=Color.FromRgb(16,47,96),ShadowDepth=3,BlurRadius=11,Opacity=.29};
            row.RenderTransform=new TranslateTransform(6,0);
            row.IsHitTestVisible=false;
            ((Border)marker.Children[0]).Width=Math.Max(0,row.ActualWidth-6);
            return true;
        }

        int EdgeDirection(DragState drag)
        {
            double y=drag.Pointer.Y;
            double origin=sidebar.TranslatePoint(new Point(),leftScroll).Y;
            if(y<28&&origin+drag.Tops[0]<0&&leftScroll.VerticalOffset>0)return -1;
            if(y>leftScroll.ActualHeight-28&&origin+drag.Tops.Last()+sidebarRows[drag.Items.Last()].ActualHeight>leftScroll.ActualHeight
                &&leftScroll.VerticalOffset<leftScroll.ScrollableHeight)return 1;
            return 0;
        }

        static void Slide(Border row,double y)
        {
            var t=row.RenderTransform as TranslateTransform;
            if(t==null){if(y==0)return;t=new TranslateTransform();row.RenderTransform=t;}
            double from=t.Y;t.Y=y;
            if(!SystemParameters.ClientAreaAnimation||Math.Abs(y-from)<.2){
                t.BeginAnimation(TranslateTransform.YProperty,null);return;
            }
            t.BeginAnimation(TranslateTransform.YProperty,new DoubleAnimation(from,y,TimeSpan.FromMilliseconds(145)){
                EasingFunction=new CubicEase{EasingMode=EasingMode.EaseOut},FillBehavior=FillBehavior.Stop});
        }

        void PreviewFromSidebar(DragState drag,Point point,bool outside)
        {
            var key=drag.Items[drag.From];
            if(outside&&Editor&&previewScroll!=null&&preview.ActualWidth>0){
                var at=leftScroll.TranslatePoint(point,previewScroll);
                if(new Rect(0,0,previewScroll.ViewportWidth,previewScroll.ActualHeight).Contains(at)){
                    var pos=leftScroll.TranslatePoint(point,preview);
                    int size=p.Enabled(key)?p.Size[(int)key]:p.Num("lastSize"+key,1,1,p.Large(key)?3:2);
                    pos.X=pos.X*CardLayout.Width/preview.ActualWidth-CardLayout.Half/2;
                    pos.Y=Math.Min(shown.Bottom+96,pos.Y-CardLayout.HeightFor(key,size)/2);
                    drag.Preview=shown.Place(key,size,pos,true);
                    DrawBoard(drag.Preview,true);
                    if(tileLayers.ContainsKey(key))tileLayers[key].Opacity=.55;
                    outline.Visibility=Visibility.Visible;
                    PositionTile(outline,drag.Preview.At(key,preview.ActualWidth),false);
                    preview.Height=Math.Max(shown.Bottom,drag.Preview.Bottom);
                    return;
                }
            }
            if(drag.Preview!=null){
                if(tileLayers.ContainsKey(key))tileLayers[key].Opacity=1;
                outline.Visibility=Visibility.Collapsed;preview.Height=shown.Bottom;
                DrawBoard(shown,true);drag.Preview=null;
            }
        }

        void TrackReorder(Point point)
        {
            var drag=reorder;if(drag==null)return;
            drag.Pointer=point;
            var row=sidebarRows[drag.Items[drag.From]];
            var top=sidebar.TranslatePoint(new Point(),leftScroll).Y;
            double y=point.Y-top-drag.Grab;
            bool inside=new Rect(leftScroll.RenderSize).Contains(point)
                &&y>=drag.Tops.First()-row.ActualHeight&&y<=drag.Tops.Last()+row.ActualHeight;
            PreviewFromSidebar(drag,point,!inside);
            row.Opacity=inside?1:.65;
            leftScroll.Cursor=inside?Cursors.SizeNS:drag.Preview!=null?Cursors.SizeAll:Cursors.No;
            ((TranslateTransform)row.RenderTransform).Y=inside?y-drag.Tops[drag.From]:0;
            int next=drag.From;
            if(inside){
                next=0;
                while(next+1<drag.Items.Length&&y>=(drag.Tops[next]+drag.Tops[next+1])/2)next++;
            }
            if(next!=drag.To){
                for(int i=0;i<drag.Items.Length;i++){
                    if(i==drag.From)continue;
                    int slot=i;
                    if(i>drag.From&&i<=next)slot--;
                    else if(i<drag.From&&i>=next)slot++;
                    Slide(sidebarRows[drag.Items[i]],drag.Tops[slot]-drag.Tops[i]);
                }
                drag.To=next;
            }
            marker.Visibility=inside?Visibility.Visible:Visibility.Collapsed;
            marker.RenderTransform=new TranslateTransform(0,drag.Tops[next]-4.5);
            if(inside&&EdgeDirection(drag)!=0)drag.Edge.Start();else drag.Edge.Stop();
        }

        void EndReorder(bool drop)
        {
            var drag=reorder;if(drag==null)return;
            reorder=null;drag.Edge.Stop();
            marker.Visibility=Visibility.Collapsed;leftScroll.ForceCursor=false;leftScroll.Cursor=null;
            if(leftScroll.IsMouseCaptured)leftScroll.ReleaseMouseCapture();
            var item=drag.Items[drag.From];var row=sidebarRows[item];
            double delta=((TranslateTransform)row.RenderTransform).Y+drag.Tops[drag.From]-drag.Tops[drag.To];
            row.Background=drag.Original;row.Effect=null;row.Opacity=1;row.IsHitTestVisible=true;Panel.SetZIndex(row,0);
            if(!drop)PreviewFromSidebar(drag,new Point(),false);
            foreach(var k in drag.Items)sidebarRows[k].RenderTransform=Transform.Identity;
            if(!drop)return;
            if(drag.Preview!=null){
                if(!p.Enabled(item))p.ToggleCard(item);
                p.Store(drag.Preview);Page=(int)item;LayoutChanged();
            }else if(drag.From!=drag.To)CommitMove(drag.Items,drag.From,drag.To,delta);
        }

        void CommitMove(Kind[] items,int from,int to,double delta)
        {
            // In filtered results only permute matching slots. Keep hidden cards in place.
            var slots=items.Select(k=>p.Order.IndexOf(k)).ToArray();
            var sorted=items.ToList();var item=sorted[from];sorted.RemoveAt(from);sorted.Insert(to,item);
            for(int i=0;i<slots.Length;i++)p.Order[slots[i]]=sorted[i];
            p.Pack();Page=(int)item;LayoutChanged();
            var row=sidebarRows[item];
            if(SystemParameters.ClientAreaAnimation){
                row.RenderTransform=new TranslateTransform(0,delta);Slide(row,0);
                row.BeginAnimation(OpacityProperty,new DoubleAnimation(.72,1,TimeSpan.FromMilliseconds(165)){FillBehavior=FillBehavior.Stop});
            }
        }
    }
}
