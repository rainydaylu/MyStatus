using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;

namespace MyStatus
{
    internal sealed partial class SettingsWindow
    {
        sealed class CardEdit
        {
            internal Kind Key;
            internal bool Resize,Started,Inside;
            internal Point Origin,Pointer;
            internal Vector Grab;
            internal CardLayout Original,Result;
            internal int Size;
            internal Kind? Sidebar;
            internal readonly DispatcherTimer Timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(28)};
        }

        CardEdit editing;
        CardLayout shown;
        Border outline;
        ContentControl currentSize;
        readonly Dictionary<Kind,Grid> tileLayers=new Dictionary<Kind,Grid>();

        FrameworkElement BuildPreview()
        {
            var root=new DockPanel{Margin=new Thickness(12,12,12,10),Width=336};
            var selected=Page>=0?(Kind)Page:p.Order.First(p.Enabled);
            var pack=ActionButton("自动排列",null,delegate{p.Pack();LayoutChanged();},false,true,30);
            pack.HorizontalAlignment=HorizontalAlignment.Left;
            currentSize=new ContentControl{Content=SizePicker(selected)};
            var head=Pair(pack,currentSize);
            head.Margin=new Thickness(3,4,4,12);DockPanel.SetDock(head,Dock.Top);root.Children.Add(head);
            shown=p.Board();
            preview=new Canvas{Margin=new Thickness(4,4,5,5),Background=Brushes.Transparent,Height=shown.Bottom};
            outline=new Border{BorderBrush=P.Blue,BorderThickness=new Thickness(1.5),Background=P.Active,
                CornerRadius=new CornerRadius(14),IsHitTestVisible=false,Visibility=Visibility.Collapsed};
            preview.Children.Add(outline);
            foreach(var k in shown.ReadingOrder){
                var box=CardPreview(k);box.Cursor=Cursors.SizeAll;
                var layer=new Grid();layer.Children.Add(box);
                box.MouseLeftButtonDown+=delegate(object sender,MouseButtonEventArgs e){
                    e.Handled=true;BeginEdit(k,false,e.GetPosition(previewScroll));
                };
                if(k==selected){
                    box.BorderBrush=P.Blue;
                    var handle=ResizeCorner();
                    handle.MouseLeftButtonDown+=delegate(object sender,MouseButtonEventArgs e){
                        e.Handled=true;BeginEdit(k,true,e.GetPosition(previewScroll));
                    };
                    layer.Children.Add(handle);
                }
                previewTargets.Add(k,box);tileLayers.Add(k,layer);preview.Children.Add(layer);
            }
            preview.SizeChanged+=delegate(object o,SizeChangedEventArgs e){
                if(o==preview&&e.WidthChanged){
                    if(editing!=null)EndEdit(false);
                    else DrawBoard(shown,false);
                }
            };
            previewScroll=new ScrollViewer{Content=preview,VerticalScrollBarVisibility=ScrollBarVisibility.Visible,
                HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,PanningMode=PanningMode.None};
            previewScroll.PreviewMouseMove+=delegate(object sender,MouseEventArgs e){
                if(editing==null)return;
                if(e.LeftButton!=MouseButtonState.Pressed)EndEdit(false);
                else TrackEdit(e.GetPosition(previewScroll));
                e.Handled=true;
            };
            previewScroll.PreviewMouseLeftButtonUp+=delegate(object sender,MouseButtonEventArgs e){
                if(editing==null)return;
                e.Handled=true;TrackEdit(e.GetPosition(previewScroll));EndEdit(true);
            };
            previewScroll.LostMouseCapture+=delegate(object sender,MouseEventArgs e){
                if(e.OriginalSource==previewScroll)EndEdit(false);
            };
            previewScroll.ScrollChanged+=delegate(object sender,ScrollChangedEventArgs e){
                if(editing!=null&&e.VerticalChange!=0)TrackEdit(editing.Pointer);
            };
            root.Children.Add(previewScroll);
            return root;
        }

        Border ResizeCorner()
        {
            var strokes=new System.Windows.Shapes.Path{
                Data=Geometry.Parse("M4,12 L12,4 M9,13 L13,9"),Stroke=P.Blue,
                StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,StrokeThickness=2,
                Width=17,Height=17,IsHitTestVisible=false};
            var corner=new Border{CornerRadius=new CornerRadius(9,3,10,3),Background=P.Shade,Child=strokes,Width=20,Height=20};
            var handle=new Border{Width=28,Height=28,HorizontalAlignment=HorizontalAlignment.Right,
                VerticalAlignment=VerticalAlignment.Bottom,Cursor=Cursors.SizeNWSE,Background=Brushes.Transparent,
                ToolTip=Lang.T("拖动调整大小"),Child=corner};
            handle.MouseEnter+=delegate{corner.Background=P.Blue;strokes.Stroke=P.Dark?Brushes.Black:Brushes.White;};
            handle.MouseLeave+=delegate{corner.Background=P.Shade;strokes.Stroke=P.Blue;};
            return handle;
        }

        static void PositionTile(FrameworkElement el,Rect rect,bool animate)
        {
            var oldY=Canvas.GetTop(el);
            if(oldY==rect.Y&&Canvas.GetLeft(el)==rect.X&&rect.Width==el.Width&&rect.Height==el.Height)return;
            el.Width=rect.Width;el.Height=rect.Height;
            Canvas.SetLeft(el,rect.X);Canvas.SetTop(el,rect.Y);
            double diff=oldY-rect.Y+el.RenderTransform.Value.OffsetY;
            if(!animate||!SystemParameters.ClientAreaAnimation||double.IsNaN(diff)||Math.Abs(diff)<.5){
                el.RenderTransform=Transform.Identity;return;
            }
            var offset=new TranslateTransform();el.RenderTransform=offset;
            offset.BeginAnimation(TranslateTransform.YProperty,new DoubleAnimation(diff,0,TimeSpan.FromMilliseconds(130)){
                EasingFunction=new CubicEase{EasingMode=EasingMode.EaseOut},FillBehavior=FillBehavior.Stop});
        }

        void DrawBoard(CardLayout board,bool animate)
        {
            foreach(var pair in tileLayers)
                PositionTile(pair.Value,board.At(pair.Key,preview.ActualWidth),animate&&(editing==null||pair.Key!=editing.Key));
        }

        void BeginEdit(Kind k,bool resize,Point start)
        {
            if(editing!=null||reorder!=null||preview.ActualWidth<1||!previewScroll.CaptureMouse())return;
            var rect=shown.At(k,preview.ActualWidth);
            var drag=new CardEdit{Key=k,Resize=resize,Original=shown,Result=shown,Size=p.Size[(int)k],
                Origin=start,Grab=previewScroll.TranslatePoint(start,preview)-rect.TopLeft};
            editing=drag;
            previewScroll.ForceCursor=true;
            previewScroll.Cursor=resize?Cursors.SizeNWSE:Cursors.SizeAll;
            drag.Timer.Tick+=delegate{
                if(editing!=drag)return;
                int sign=drag.Pointer.Y<30?-1:1;
                previewScroll.ScrollToVerticalOffset(previewScroll.VerticalOffset+sign*9);
            };
        }

        // Keep horizontal and vertical thresholds independent. A returning pointer
        // restores the original size without accumulating deltas from earlier frames.
        internal static int SizeAt(int start,bool large,Vector delta)
        {
            if(start==1&&delta.X<32)return 1;
            if(start>1&&delta.X<=-32)return 1;
            if(!large)return 2;
            if(start==3)return delta.Y<=-20?2:3;
            return delta.Y>=(start==1?38:20)?3:2;
        }

        void PreviewResize(CardEdit drag,int size)
        {
            if(size==drag.Size)return;
            drag.Size=size;
            var key=drag.Key;
            var box=previewTargets[key];
            miniatures.Remove((Instrument)box.Child);
            var face=new Instrument(key,h.Data,P,size==1,false,size==3){Height=double.NaN};
            box.Child=face;miniatures.Add(face);
            drag.Result=size==p.Size[(int)key]?drag.Original:p.Board(key,size);
            box.Height=drag.Result.Cards[key].Height;
            currentSize.Content=Choice(p.Large(key)?new[]{"小","中","大"}:new[]{"小","中"},size-1,delegate{});
            preview.Height=Math.Max(drag.Result.Bottom,drag.Original.Bottom);
            DrawBoard(drag.Result,true);
        }

        Kind? OverSidebar(Point point)
        {
            var pos=previewScroll.TranslatePoint(point,leftScroll);
            if(!new Rect(leftScroll.RenderSize).Contains(pos))return null;
            foreach(var pair in sidebarRows){
                var row=pair.Value;
                if(row.IsVisible&&new Rect(row.RenderSize).Contains(leftScroll.TranslatePoint(pos,row)))return pair.Key;
            }
            return null;
        }

        void TrackEdit(Point at)
        {
            var drag=editing;if(drag==null)return;
            drag.Pointer=at;
            var delta=at-drag.Origin;
            var key=drag.Key;
            var layer=tileLayers[key];
            if(!drag.Started){
                if(delta.Length<5)return;
                drag.Started=true;
                Panel.SetZIndex(layer,4);
                layer.Effect=new DropShadowEffect{Color=Color.FromRgb(11,36,81),Opacity=.26,ShadowDepth=4,BlurRadius=13};
                previewTargets[key].Background=Palette.Solid(P.Dark?0x293951:0xFAFCFF,246);
                previewTargets[key].BorderBrush=P.Blue;
                if(!drag.Resize)preview.Height=drag.Original.Bottom+drag.Original.Cards[key].Height+110;
            }
            if(drag.Resize){
                PreviewResize(drag,SizeAt(p.Size[(int)key],p.Large(key),delta));
                return;
            }
            double width=preview.ActualWidth;
            var pos=previewScroll.TranslatePoint(at,preview)-drag.Grab;
            drag.Inside=at.X>=0&&at.X<=previewScroll.ViewportWidth&&at.Y>=0&&at.Y<=previewScroll.ActualHeight;
            var over=drag.Inside?null:OverSidebar(at);
            if(over!=drag.Sidebar){
                if(drag.Sidebar.HasValue)sidebarRows[drag.Sidebar.Value].Opacity=1;
                if(over.HasValue)sidebarRows[over.Value].Opacity=.52;
                drag.Sidebar=over;
            }
            if(!drag.Inside){
                drag.Timer.Stop();outline.Visibility=Visibility.Collapsed;
                previewScroll.Cursor=over.HasValue?Cursors.SizeAll:Cursors.No;
                layer.Opacity=.62;DrawBoard(drag.Original,true);return;
            }
            layer.Opacity=1;previewScroll.Cursor=Cursors.SizeAll;
            double limit=Math.Min(4096,drag.Original.Bottom+96);
            var point=new Point(pos.X*CardLayout.Width/width,Math.Min(pos.Y,limit));
            var target=drag.Original.Place(key,drag.Size,point,true);
            if(target.Cards[key]!=drag.Result.Cards[key]||outline.Visibility!=Visibility.Visible){
                drag.Result=target;
                foreach(var pair in tileLayers)if(pair.Key!=key)
                    PositionTile(pair.Value,target.At(pair.Key,width),true);
                outline.Visibility=Visibility.Visible;
                PositionTile(outline,target.At(key,width),false);
            }
            var floating=target.At(key,width);
            floating.X=Math.Max(0,Math.Min(width-floating.Width,pos.X));
            floating.Y=Math.Max(0,Math.Min(limit,pos.Y));
            PositionTile(layer,floating,false);
            if((at.Y<30&&previewScroll.VerticalOffset>0)||
               (at.Y>previewScroll.ActualHeight-30&&previewScroll.VerticalOffset<previewScroll.ScrollableHeight))
                drag.Timer.Start();
            else drag.Timer.Stop();
        }

        void EndEdit(bool drop,bool redraw=true)
        {
            var drag=editing;if(drag==null)return;
            editing=null;drag.Timer.Stop();
            if(previewScroll.IsMouseCaptured)previewScroll.ReleaseMouseCapture();
            previewScroll.ForceCursor=false;previewScroll.Cursor=null;
            if(drag.Sidebar.HasValue)sidebarRows[drag.Sidebar.Value].Opacity=1;
            var k=drag.Key;
            if(!drag.Started){
                if(drop&&!drag.Resize&&Page!=(int)k){Page=(int)k;Render();}
                return;
            }
            if(drop&&drag.Resize&&drag.Size!=p.Size[(int)k])p.Resize(k,drag.Size);
            else if(drop&&drag.Sidebar.HasValue&&drag.Sidebar.Value!=k)p.Move(k,drag.Sidebar.Value);
            else if(drop&&drag.Inside&&drag.Result.Cards[k]!=drag.Original.Cards[k])p.Store(drag.Result);
            else {if(redraw)Render();return;}
            Page=(int)k;LayoutChanged();
        }
    }
}
