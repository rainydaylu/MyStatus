using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Forms=System.Windows.Forms;

namespace MyStatus
{
    internal sealed partial class Host
    {
        void TrayMouseUp(object sender,Forms.MouseEventArgs e)
        {
            if(e.Button!=Forms.MouseButtons.Right||disposed)return;
            var pos=Forms.Cursor.Position;
            var scale=DeviceScale;
            OpenTrayMenu(new Point(pos.X*scale,pos.Y*scale),WorkAreaAt(pos));
        }
        internal void OpenTrayMenu(Point pointer,Rect work)
        {
            if(Menu!=null)Menu.Close();
            if(Ball!=null)Ball.Collapse();
            var popup=new TrayFlyout(this);
            Menu=popup;
            popup.Closed+=delegate{
                if(Menu==popup)Menu=null;
                if(!disposed)Main.CheckFocus();
            };
            popup.Present(pointer,work);
        }
    }

    internal partial class Glass
    {
        // Neutral Windows flyout surface, independent of the dashboard tint slider.
        protected void FlyoutSurface(Border frame)
        {
            bool contrast=SystemParameters.HighContrast;
            frame.Background=contrast?SystemColors.WindowBrush:Palette.Solid(P.Dark?0x292929:0xF9F9F9,Acrylic?221:255);
            frame.BorderBrush=contrast?SystemColors.WindowTextBrush:Palette.Solid(P.Dark?0xFFFFFF:0,30);
            frame.BorderThickness=new Thickness(1);
            frame.CornerRadius=new CornerRadius(8);
            Background=Brushes.Transparent;
        }
    }

    internal sealed class TrayFlyout:Glass
    {
        readonly StackPanel list=new StackPanel();
        readonly List<Button> rows=new List<Button>();
        bool closing;
        internal TrayFlyout(Host host):base(new Palette(host.Pref.Dark),0,216)
        {
            Title="MyStatus · 托盘菜单";
            var frame=new Border{Padding=new Thickness(4),Child=list};
            Content=frame;
            SourceInitialized+=delegate{FlyoutSurface(frame);};
            AddItem("\uE80F","打开 MyStatus",host.ShowPanel);
            AddItem("\uEA3A","悬浮球",host.ToggleMini,host.Pref.Mini);
            AddItem("\uE77F","剪贴板",delegate{host.ShowPanel();host.Main.Navigate(2);});
            AddItem("\uE713","设置",delegate{host.OpenSettings(-1);});
            list.Children.Add(new Border{Height=1,Margin=new Thickness(8,4,8,4),Background=P.Track});
            AddItem("\uE7E8","退出 MyStatus",host.Exit);
            PreviewKeyDown+=OnKey;
            Deactivated+=delegate{if(!closing)Close();};
            Closing+=delegate{closing=true;};
        }
        void AddItem(string glyph,string title,Action action,bool check=false)
        {
            title=Lang.T(title);
            Brush ink=SystemParameters.HighContrast?SystemColors.WindowTextBrush:Palette.Solid(P.Dark?0xF6F6F6:0x202020);
            var icon=Label(glyph,ink,16);icon.FontFamily=Symbols;icon.Width=30;
            var line=new DockPanel{Margin=new Thickness(12,0,12,0)};
            line.Children.Add(icon);
            if(check){
                var mark=Label("\uE73E",P.Blue,14);mark.FontFamily=Symbols;
                DockPanel.SetDock(mark,Dock.Right);line.Children.Add(mark);
            }
            line.Children.Add(Label(title,ink,14));
            var b=new Button{Content=line,Height=36,Padding=new Thickness(0),Background=Brushes.Transparent,
                BorderThickness=new Thickness(0),HorizontalContentAlignment=HorizontalAlignment.Stretch};
            System.Windows.Automation.AutomationProperties.SetName(b,title);
            if(check)System.Windows.Automation.AutomationProperties.SetItemStatus(b,"On");
            var factory=new FrameworkElementFactory(typeof(Border));
            factory.SetValue(Border.CornerRadiusProperty,new CornerRadius(5));
            factory.SetValue(Border.BackgroundProperty,new TemplateBindingExtension(Control.BackgroundProperty));
            factory.AppendChild(new FrameworkElementFactory(typeof(ContentPresenter)));
            b.Template=new ControlTemplate(typeof(Button)){VisualTree=factory};
            var hover=SystemParameters.HighContrast?SystemColors.HighlightBrush:Palette.Solid(P.Dark?0xFFFFFF:0,P.Dark?19:11);
            Action paint=delegate{b.Background=b.IsMouseOver||b.IsKeyboardFocused?hover:Brushes.Transparent;};
            b.MouseEnter+=delegate{paint();};b.MouseLeave+=delegate{paint();};
            b.GotKeyboardFocus+=delegate{paint();};b.LostKeyboardFocus+=delegate{paint();};
            b.Click+=delegate{if(closing)return;Close();action();};
            list.Children.Add(b);rows.Add(b);
        }
        void OnKey(object sender,KeyEventArgs e)
        {
            if(e.Key==Key.Escape){e.Handled=true;Close();return;}
            int index=rows.FindIndex(b=>b.IsKeyboardFocused);
            switch(e.Key){
                case Key.Home:index=0;break;
                case Key.End:index=rows.Count-1;break;
                case Key.Up:index=index<1?rows.Count-1:index-1;break;
                case Key.Down:index=(index+1)%rows.Count;break;
                default:return;
            }
            e.Handled=true;rows[index].Focus();
        }
        internal void Present(Point at,Rect work)
        {
            ContentElementSize();
            Left=Math.Max(work.Left+6,Math.Min(at.X-18,work.Right-Width-6));
            double y=at.Y-Height-6;
            Top=Math.Max(work.Top+6,Math.Min(y>work.Top?y:at.Y+6,work.Bottom-Height-6));
            Raise();
            if(SystemParameters.ClientAreaAnimation)
                list.BeginAnimation(OpacityProperty,new DoubleAnimation(.35,1,TimeSpan.FromMilliseconds(105)){FillBehavior=FillBehavior.Stop});
        }
        void ContentElementSize()
        {
            SizeToContent=SizeToContent.Manual;
            var frame=(Border)Content;
            frame.Measure(new Size(Width,double.PositiveInfinity));
            Height=frame.DesiredSize.Height+2;
        }
    }
}
