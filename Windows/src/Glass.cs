using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Input;

namespace MyStatus
{
    internal sealed class Palette
    {
        internal readonly bool Dark;
        internal readonly SolidColorBrush Ink, Sub, Blue, Pink, Mint, Violet, Card, Line, Over, Active, Track, Shade;
        internal readonly SolidColorBrush[] Hues;
        internal Palette(bool dark,int transparency=40)
        {
            Dark = dark;
            Ink = Solid(dark ? 0xF5F8FF : 0x142136);
            Sub = Solid(dark ? 0xBAC7D9 : 0x51627A);
            Blue = Solid(dark ? 0x65B7FF : 0x096AE5);
            Pink = Solid(dark ? 0xFF83B0 : 0xDC3377);
            Mint = Solid(dark ? 0x4DD8BE : 0x008875);
            Violet = Solid(dark ? 0xB59BFF : 0x755ADC);
            Card = dark ? Solid(0xB3D8FF,12+(100-transparency)/4) : Solid(0xFFFFFF,55+165*(100-transparency)/100);
            Line = dark ? Solid(0xE4EFFF,34) : Solid(0xFFFFFF,205);
            Over = dark ? Solid(0xA7D1FF,48) : Solid(0xFFFFFF,221);
            Track = dark ? Solid(0xB4D2FF,37) : Solid(0x274875,24);
            Active = Solid(dark ? 0x4199FC : 0x2283F8, dark ? 60 : 32);
            Shade = Solid(dark ? 0x152035 : 0xE1EFFF);
            Hues = new[] { Blue, Violet, Blue, Blue, Mint, Blue, Blue, Violet, Blue, Blue, Mint, Pink };
        }
        internal static SolidColorBrush Solid(int rgb, int alpha=255)
        {
            var b = new SolidColorBrush(Color.FromArgb((byte)alpha,(byte)(rgb>>16),(byte)(rgb>>8),(byte)rgb));
            b.Freeze(); return b;
        }
    }

    internal partial class Glass : Window
    {
        [StructLayout(LayoutKind.Sequential)]
        struct Margins { public int Left, Right, Top, Bottom; }
        [DllImport("dwmapi.dll")] static extern int DwmExtendFrameIntoClientArea(IntPtr hwnd, ref Margins m);
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int key, ref int value, int size);
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hWnd);
        internal static readonly FontFamily UI = new FontFamily("Segoe UI Variable Text, Segoe UI, Microsoft YaHei UI");
        internal static readonly FontFamily Symbols = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");
        protected Palette P;
        internal bool Acrylic { get; private set; }
        int tint;
        internal int Depth=15, Material=2;

        internal Glass(Palette palette, int opacity, double width)
        {
            Title = "MyStatus"; P=palette; tint=opacity;
            WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false; WindowStartupLocation = WindowStartupLocation.Manual;
            Topmost=true; SizeToContent = SizeToContent.Height; Width=width;
            Background=Brushes.Transparent; FontFamily=UI; FontSize=13;
            InstallScrollBars(); UseLayoutRounding=true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
            SourceInitialized += delegate { SetGlass(P,tint); };
        }
        internal void Raise()
        {
            if (!IsVisible) Show();
            SetForegroundWindow(new WindowInteropHelper(this).Handle);
            Activate();
        }
        internal void SetGlass(Palette palette, int opacity)
        {
            P=palette; tint=opacity;
            var h = new WindowInteropHelper(this).Handle;
            if (h == IntPtr.Zero) return;
            var src = HwndSource.FromHwnd(h);
            int dark=P.Dark ? 1 : 0, corners=2, backdrop=Material==2?3:Material==1?2:1; // DWMSBT_TRANSIENTWINDOW (Desktop Acrylic)
            var m=new Margins {Left=-1,Right=-1,Top=-1,Bottom=-1};
            src.CompositionTarget.BackgroundColor=Colors.Transparent;
            DwmSetWindowAttribute(h,20,ref dark,4);
            DwmSetWindowAttribute(h,33,ref corners,4);
            Acrylic = Material>0 && DwmExtendFrameIntoClientArea(h,ref m)==0 && DwmSetWindowAttribute(h,38,ref backdrop,4)==0;
            if(Material==0)DwmSetWindowAttribute(h,38,ref backdrop,4);
            Tint(opacity);
        }
        internal void Tint(int opacity)
        {
            tint=opacity;
            int alpha = Acrylic && !SystemParameters.HighContrast ? 40+opacity*215/100 : 255;
            var c=P.Shade.Color;
            double fade=1-Depth/450.0;
            c=Color.FromRgb((byte)(c.R*fade),(byte)(c.G*fade),(byte)(c.B*fade));
            var brush=new LinearGradientBrush(Color.FromArgb((byte)Math.Min(255,alpha+20),c.R,c.G,c.B),
                Color.FromArgb((byte)alpha, P.Dark ? (byte)20 : (byte)232, P.Dark ? (byte)26 : (byte)236,
                    P.Dark ? (byte)40 : (byte)248), 70);
            brush.Freeze(); Background=brush;
        }
        internal static TextBlock Label(string text, Brush brush, double size=13, bool bold=false)
        {
            return new TextBlock {Text=text, Foreground=brush, FontSize=size, FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal,
                VerticalAlignment=VerticalAlignment.Center, TextTrimming=TextTrimming.CharacterEllipsis};
        }
        protected static StackPanel Across(params UIElement[] children)
        {
            var row=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
            foreach(var el in children) row.Children.Add(el);
            return row;
        }
        protected static DockPanel Pair(UIElement left, UIElement right)
        {
            var pane=new DockPanel();
            DockPanel.SetDock(right,Dock.Right); pane.Children.Add(right); pane.Children.Add(left);
            return pane;
        }
        protected Border Surface(UIElement child, double radius, double padding)
        {
            return new Border {CornerRadius=new CornerRadius(radius), Padding=new Thickness(padding),
                BorderBrush=P.Line, BorderThickness=new Thickness(1), Background=P.Card, Child=child};
        }
        protected Button ActionButton(object content, string hint, Action action, bool selected=false,
            bool surface=false, double height=32)
        {
            if(content is string)content=Lang.T((string)content);
            hint=Lang.T(hint);
            var factory=new FrameworkElementFactory(typeof(Border));
            factory.SetValue(Border.CornerRadiusProperty, new CornerRadius(Math.Min(10,height/2)));
            factory.SetValue(Border.BackgroundProperty,new TemplateBindingExtension(Control.BackgroundProperty));
            factory.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
            var presenter=new FrameworkElementFactory(typeof(ContentPresenter));
            presenter.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            presenter.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            factory.AppendChild(presenter);
            var template=new ControlTemplate(typeof(Button)) {VisualTree=factory};
            var b=new Button {Content=content, Height=height, Padding=new Thickness(9,0,9,0), Cursor=Cursors.Hand,
                FontSize=13, FontWeight=FontWeights.Medium, Foreground=selected?P.Blue:P.Ink, Template=template,
                Background=selected?P.Active:surface?P.Card:Brushes.Transparent};
            var old=b.Background; var hover=P.Over; var active=P.Active;
            b.MouseEnter+=delegate { b.Background=hover; };
            b.MouseLeave+=delegate { b.Background=old; };
            b.GotKeyboardFocus+=delegate { b.Background=active; };
            b.LostKeyboardFocus+=delegate { b.Background=old; };
            b.Click+=delegate { action(); };
            if (!string.IsNullOrEmpty(hint))
            {
                b.ToolTip=hint; System.Windows.Automation.AutomationProperties.SetName(b,hint);
            }
            return b;
        }
        protected Button Glyph(string symbol,string hint,Action run,bool selected=false)
        {
            var item=ActionButton(symbol,hint,run,selected); item.FontFamily=Symbols;
            item.FontSize=15; item.Width=32; item.Padding=new Thickness(0);
            return item;
        }
    }
}
