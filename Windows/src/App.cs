using System;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using System.Windows.Media;
using Forms=System.Windows.Forms;
using Drawing=System.Drawing;

[assembly: AssemblyTitle("MyStatus")]
[assembly: AssemblyProduct("MyStatus for Windows")]
[assembly: AssemblyVersion("0.2.4.0")]
[assembly: AssemblyInformationalVersion("0.2.4-preview")]

namespace MyStatus
{
    internal static class App
    {
        [STAThread]
        static void Main(string[] args)
        {
            bool first;
            using (var mutex = new Mutex(true, @"Local\MyStatus.WindowsPreview.01", out first))
            using (var request = new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\MyStatus.ShowPreview.01"))
            {
                if (!first) { request.Set(); return; }
                try
                {
                    var app=new Application {ShutdownMode=ShutdownMode.OnExplicitShutdown};
                    using (var host=new Host(new Preferences(Path.Combine(Preferences.DirectoryPath,"appearance.txt"))))
                    {
                        var signal=ThreadPool.RegisterWaitForSingleObject(request,delegate(object state,bool expired)
                        { app.Dispatcher.BeginInvoke(new Action(host.ShowPanel)); },null,-1,false);
                        app.MainWindow=host.Main;
                        app.SessionEnding+=delegate { host.Dispose(); };
                        host.ShowPanel();
                        if(Array.IndexOf(args,"--tray")>=0)host.Main.Dismiss();
                        if(Array.IndexOf(args,"--settings")>=0)host.OpenSettings(-1);
                        try { app.Run(); } finally { signal.Unregister(null); }
                    }
                }
                catch (Exception e)
                {
                    MessageBox.Show("MyStatus 无法继续运行。\n"+e.Message,"MyStatus",MessageBoxButton.OK,MessageBoxImage.Warning);
                }
            }
        }
    }

    internal sealed partial class Host : IDisposable
    {
        internal readonly Preferences Pref;
        internal readonly History Data = new History();
        internal readonly Dashboard Main;
        internal readonly Drawing.Icon Logo;
        internal Clips Clipboard;
        internal FloatingBall Ball;
        internal Rect Work;
        readonly Forms.NotifyIcon tray;
        internal TrayFlyout Menu;
        readonly DispatcherTimer clock=new DispatcherTimer(DispatcherPriority.Background);
        readonly Metrics reader=new Metrics();
        readonly object readGate=new object();
        bool busy;
        volatile bool disposed;
        internal bool Disposed {get {return disposed;}}
        internal bool InMenu { get {return Menu!=null&&Menu.IsVisible;} }
        internal Host(Preferences preferences)
        {
            Pref=preferences;Lang.Index=Pref.Num("lang",1,0,7);
            Logo=Drawing.Icon.ExtractAssociatedIcon(Assembly.GetExecutingAssembly().Location);
            Main=new Dashboard(this);
            Main.SourceInitialized+=delegate {
                Clipboard=new Clips(Main);
                Clipboard.Changed+=Main.ClipboardChanged;
                ConnectTools();
            };
            tray=new Forms.NotifyIcon{Text="MyStatus"};
            tray.MouseUp+=TrayMouseUp;
            ReadTrayTheme();UpdateIcon();tray.Visible=true;
            tray.MouseClick+=delegate(object sender,Forms.MouseEventArgs e){
                if (e.Button==Forms.MouseButtons.Left)
                {
                    if (Main.IsVisible || (DateTime.UtcNow-Main.AutoHidden).TotalMilliseconds<250) Main.Dismiss();
                    else ShowPanel();
                }
            };
            clock.Tick+=delegate { Poll(); };
            clock.Interval=TimeSpan.FromSeconds(1);
            clock.Start();
            Microsoft.Win32.SystemEvents.DisplaySettingsChanged+=DisplayChanged;
            Microsoft.Win32.SystemEvents.UserPreferenceChanged+=ThemeChanged;
        }
        void ThemeChanged(object sender, Microsoft.Win32.UserPreferenceChangedEventArgs e)
        {
            Main.Dispatcher.BeginInvoke(new Action(delegate {
                if(disposed)return;
                ReadTrayTheme();UpdateIcon();
                if (Pref.Theme==0 && Main.Dark!=Pref.Dark) {Main.Restyle(); if(Settings!=null)Settings.Render();}
            }));
        }
        void DisplayChanged(object sender,EventArgs e)
        {
            Main.Dispatcher.BeginInvoke(new Action(delegate{
                if(disposed) return;
                if(Menu!=null)Menu.Close();
                RemoveShades();ScanScreens(); RouteLidAudio(); UpdateWork(); Main.HideDetail(); Main.Reposition();
                if (Ball!=null) Ball.Locate();
            }));
        }
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern uint GetDpiForWindow(IntPtr h);
        void UpdateWork()
        {
            Work=WorkAreaAt(Forms.Cursor.Position);
        }
        internal double DeviceScale
        {
            get{
                double dpi=GetDpiForWindow(new WindowInteropHelper(Main).Handle);
                return dpi>0?96.0/dpi:1;
            }
        }
        internal Rect WorkAreaAt(Drawing.Point pixel)
        {
            var screen=Forms.Screen.FromPoint(pixel).WorkingArea;
            // A handle already exists here, but the visual tree may not be connected yet.
            // Screen.WorkingArea is in pixels; WPF window coordinates use device-independent units.
            double scale=DeviceScale;
            return new Rect(screen.X*scale,screen.Y*scale,screen.Width*scale,screen.Height*scale);
        }
        internal void ShowPanel()
        {
            if(disposed) return;
            new WindowInteropHelper(Main).EnsureHandle();
            UpdateWork();
            if(Ball!=null)Ball.Collapse();
            DeviceAccess.RememberApp(); Main.Reposition(); Main.Refresh(); Main.Raise(); Main.Reposition();
            SyncMini(false); Speed(); Poll();
        }
        internal void Speed()
        {
            clock.Interval=TimeSpan.FromSeconds(Main.IsVisible ? Pref.Period : Pref.Mini ? Math.Max(2,Pref.Period) : 5);
        }
        internal void ToggleMini()
        {
            Pref.Mini=!Pref.Mini; Save(); SyncMini(false); Speed(); Main.Refresh();
            if(Settings!=null)Settings.Render();
        }
        internal void Save()
        {
            if(!Pref.Save()) tray.ShowBalloonTip(3000,"MyStatus","设置暂时只能用于本次运行。",Forms.ToolTipIcon.Warning);
        }
        internal void SyncMini(bool restyle)
        {
            if(Ball!=null && !Pref.Mini) {Ball.Close(); Ball=null;}
            if(Pref.Mini && Ball==null)
            {
                Ball=new FloatingBall(this);
                Ball.Locate(); Ball.Show();
            }
            if(Ball!=null)
            {
                if(restyle) Ball.Restyle();
                Ball.UpdateReadings();
            }
        }
        void Poll()
        {
            if(busy || disposed) return;
            busy=true;
            bool audio=((Main.IsVisible||Settings!=null)&&Pref.Enabled(Kind.Sound))||(Pref.Mini&&Pref.Readout(Kind.Sound))||Pref.Trio;
            bool cores=Main.IsVisible||Settings!=null;
            ThreadPool.QueueUserWorkItem(delegate {
                Sample result;
                lock(readGate)
                {
                    if(disposed) return;
                    try {result=reader.Read();Info.Capture(result,audio,cores);}
                    catch (Exception) {result=new Sample();}
                }
                if(disposed) return;
                Main.Dispatcher.BeginInvoke(new Action(delegate {
                    if(disposed) return;
                    busy=false; Data.Add(result); UpdateExtras(result);
                    if(Main.IsVisible) Main.Redraw();
                    if(Ball!=null) Ball.UpdateReadings();
                    string tooltip="MyStatus   CPU "+Display.Percent(result.Cpu)+"   内存 "+Display.Percent(result.Memory)
                        +"\n↓ "+Display.Speed(result.Down)+"    ↑ "+Display.Speed(result.Up);
                    tray.Text=tooltip.Substring(0,Math.Min(63,tooltip.Length));
                }));
            });
        }
        internal void Exit()
        {
            Dispose();
            Application.Current.Shutdown();
        }
        public void Dispose()
        {
            if(disposed) return;
            disposed=true;
            Microsoft.Win32.SystemEvents.DisplaySettingsChanged-=DisplayChanged;
            Microsoft.Win32.SystemEvents.UserPreferenceChanged-=ThemeChanged;
            clock.Stop(); StopTools();
            if(Clipboard!=null) Clipboard.Dispose();
            tray.Visible=false; tray.Dispose(); if(Menu!=null)Menu.Close(); if(Ball!=null)Ball.Close(); Logo.Dispose();
            lock(readGate) reader.Dispose();
        }
    }
}
