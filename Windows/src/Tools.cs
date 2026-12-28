using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using Windows.Devices.Radios;
using Forms=System.Windows.Forms;

namespace MyStatus
{
    internal sealed partial class Host
    {
        internal Extra Info {get{return Data.Extra;}}
        internal Energy Learning;
        internal readonly Dictionary<string,double> AppRates=new Dictionary<string,double>();

        DateTime lastRecord=DateTime.MinValue,lastProcess=DateTime.MinValue,lastInfo=DateTime.MinValue,lastRadio=DateTime.MinValue;
        bool processBusy,infoBusy,radioBusy,screenBusy;
        readonly HashSet<int> registered=new HashSet<int>();
        HwndSource source;
        internal string KeyStatus="";
        [DllImport("user32.dll")]static extern bool RegisterHotKey(IntPtr h,int id,uint mods,uint key);
        [DllImport("user32.dll")]static extern bool UnregisterHotKey(IntPtr h,int id);
        internal void Notify(string msg){if(!disposed)tray.ShowBalloonTip(3500,"MyStatus",msg,Forms.ToolTipIcon.Info);}
        void ConnectTools()
        {
            Data.Options=Pref;DiscoverPlugins();
            Learning=new Energy(Pref.Folder);
            source=HwndSource.FromHwnd(new WindowInteropHelper(Main).Handle);source.AddHook(KeyMessage); WatchLid();
            Task.Run((Action)Info.Hardware);
            if(Pref.Enabled(Kind.Display)||Pref.Enabled(Kind.Sound))ScanScreens();
            if(Pref.On("history"))Clipboard.SetEnabled(true);
            UpdateTools();
        }
        internal async void ScanScreens()
        {
            if(screenBusy)return;screenBusy=true;
            try{Info.Screens=await Task.Run(()=>ScreenControl.Scan());}
            catch(Exception){}finally{screenBusy=false;}
        }
        internal async void Radios()
        {
            if(radioBusy)return;radioBusy=true;
            try{
                Info.Wifi=await DeviceAccess.GetRadio(RadioKind.WiFi,false);
                if(disposed)return;
                Info.WifiBars=-1;
                if(Info.Wifi=="已开启")Info.Wifi=DeviceAccess.WifiInfo(out Info.WifiBars).Split('\n')[0];
                if(Pref.Trio)UpdateIcon();
                if(Pref.Enabled(Kind.Bluetooth)||(Pref.Mini&&Pref.Readout(Kind.Bluetooth)))
                    Info.Bt=await DeviceAccess.GetRadio(RadioKind.Bluetooth,false);
            }finally{radioBusy=false;}
        }
        async void Inspect(Kind k)
        {
            if(infoBusy)return;infoBusy=true;
            try{await Task.Run(()=>Info.Inspect(k));}catch(Exception){}finally{infoBusy=false;}
        }
        internal void InspectNow(Kind k){Inspect(k);if(k==Kind.Cpu||k==Kind.Ram)SampleTasks();}
        async void SampleTasks()
        {
            if(processBusy)return;processBusy=true;
            try{await Task.Run((Action)Info.Processes);lastProcess=DateTime.UtcNow;}
            catch(Exception){}finally{processBusy=false;}
        }
        void UpdateExtras(Sample result)
        {
            if(Settings!=null)Settings.Tick();
            var now=DateTime.UtcNow;var detail=Main.Flyout;
            if(!Main.IsVisible && Pref.Enabled(Kind.Input)) DeviceAccess.RememberApp();
            if(Pref.Enabled(Kind.Input)||Pref.Mini)Info.Layout=DeviceAccess.Language(DeviceAccess.Layout());
            if((now-lastRadio).TotalSeconds>20 && (Pref.Enabled(Kind.Wifi)||Pref.Enabled(Kind.Bluetooth)||Pref.Mini||Pref.Trio))
            {lastRadio=now; Radios();}
            if((now-lastInfo).TotalSeconds>6&&(detail!=null||Pref.Enabled(Kind.Sensors)))
            {lastInfo=now; Inspect(detail!=null?detail.Key:Kind.Sensors);}
            bool list=detail!=null&&(detail.Key==Kind.Cpu||detail.Key==Kind.Ram);
            bool power=Pref.On("learning")||(detail!=null&&detail.Key==Kind.Power);
            if((list||power)&&(now-lastProcess).TotalSeconds>(list?3:55))SampleTasks();
            if(power&&!processBusy&&(now-lastRecord).TotalSeconds>=60)
            {
                var row=new Energy.Record{Ac=result.OnAC,Time=now,Percent=Info.Battery};
                foreach(var t in Info.Tasks.Where(q=>q.Cpu>.001).OrderByDescending(q=>q.Cpu).Take(32))row.Shares[t.Name]=t.Cpu;
                if(Pref.On("learning"))Learning.Add(row,true);
                double scale=Info.FullWh>0 && Info.Watts<0 ? -Info.Watts*100/Info.FullWh/(2+row.Shares.Values.Sum()):double.NaN;
                AppRates.Clear();
                foreach(var entry in row.Shares)
                {
                    double coefficient=Pref.On("learning")&&Learning.Windows>=3?Learning.Factor(entry.Key,Pref.On("precise")):scale;
                    if(!double.IsNaN(coefficient))AppRates[entry.Key]=entry.Value*coefficient;
                }
                lastRecord=now;
            }
            if(Pref.Trio)UpdateIcon();
            UpdateIsland();
        }
        void Bind(int id,uint modifiers,uint key,string name)
        {
            if(RegisterHotKey(source.Handle,id,modifiers|0x4000,key))registered.Add(id);
            else KeyStatus+=" "+name;
        }
        internal static void Shortcuts(Preferences options,Action<int,uint,uint,string> bind)
        {
            if(options.On("clipKeys"))bind(1,6,0x56,"Ctrl+Shift+V");
            if(options.On("fn")){bind(2,0,112,"F1");bind(3,0,113,"F2");}
            if(options.On("audioKeys")){bind(4,0,121,"F10");bind(5,0,122,"F11");bind(6,0,123,"F12");}
            if(options.On("extraKeys")){bind(7,3,40,"Ctrl+Alt+↓");bind(8,3,38,"Ctrl+Alt+↑");}
        }
        internal void UpdateTools()
        {
            if(source==null)return;
            foreach(int key in registered)UnregisterHotKey(source.Handle,key);
            registered.Clear();KeyStatus="";
            Shortcuts(Pref,Bind);
            if((Pref.Enabled(Kind.Display)||Pref.On("fn")||Pref.On("extraKeys"))&&Info.Screens.Count==0)ScanScreens();
            UpdateIcon();
            ApplyPlugins();
        }
        IntPtr KeyMessage(IntPtr hwnd,int msg,IntPtr wp,IntPtr lp,ref bool handled)
        {
            if(msg==0x218 && wp.ToInt64()==0x8013 && lp!=IntPtr.Zero)PowerEvent(lp);
            if(msg!=0x312||!registered.Contains(wp.ToInt32()))return IntPtr.Zero;
            int id=wp.ToInt32();handled=true;
            if(id==1){if(Main.IsVisible&&Main.Page==2)Main.Dismiss();else {ShowPanel();Main.Navigate(2);}}
            if(id==2||id==3||id==7||id==8)
            {
                var at=Forms.Screen.FromPoint(Forms.Cursor.Position);
                var s=Info.Screens.FirstOrDefault(x=>x.Screen.DeviceName==at.DeviceName);
                if(Pref.On("external"))s=Info.Screens.FirstOrDefault(x=>!x.Internal&&x.Light>=0)??s;
                if(s!=null)Brightness(s,(s.Light<0?ShadeLevel(s):s.Light)+(id==2||id==7?-5:5),false);
                else{ScanScreens();Notify("正在检查显示器，请稍后再试。");}
            }
            if(id>=4&&id<=6){
                bool mute;double n=Audio.Level(false,out mute);
                if(!double.IsNaN(n))n=Audio.Level(false,out mute,id==4?-1:Math.Max(0,(int)Math.Round(n)+(id==5?-5:5)),id==4);
                Info.Volume=n;Info.Muted=mute;
            }
            return IntPtr.Zero;
        }
        readonly Dictionary<string,GlassShade> shades=new Dictionary<string,GlassShade>();
        internal int ShadeLevel(ScreenControl s)
        {GlassShade w;return shades.TryGetValue(s.Screen.DeviceName,out w)?w.Level:100;}
        internal void RemoveShades(){foreach(var w in shades.Values)w.Close();shades.Clear();}
        internal async void Brightness(ScreenControl s,int n,bool contrast)
        {
            if(!contrast&&s.Light<0)
            {
                if(!Pref.On("dimmer")){Notify("显示器没有提供亮度控制，可在显示器设置里开启软件调暗。");return;}
                GlassShade shade;
                if(!shades.TryGetValue(s.Screen.DeviceName,out shade)){
                    shade=new GlassShade();shades.Add(s.Screen.DeviceName,shade);}
                shade.Apply(s.Screen,n);return;
            }
            if(!await Task.Run(()=>s.Set(n,contrast)))Notify("显示器未接受此调节，已请求重新检测。");
        }
        void StopTools()
        {
            EndLid();
            if(source!=null&&!source.IsDisposed){
                foreach(int key in registered)UnregisterHotKey(source.Handle,key);
                source.RemoveHook(KeyMessage);
            }
            foreach(var module in Extensions)module.Stop();RemoveShades();StopPlugins();Info.Dispose();
            if(dynamicIcon!=null){tray.Icon=Logo;dynamicIcon.Dispose();}
        }
    }

    internal sealed class GlassShade:Window
    {
        [DllImport("user32.dll")]static extern int GetWindowLong(IntPtr h,int key);
        [DllImport("user32.dll")]static extern int SetWindowLong(IntPtr h,int key,int value);
        internal int Level=100;
        internal GlassShade()
        {
            Title="MyStatus 调暗";WindowStyle=WindowStyle.None;AllowsTransparency=true;
            ShowActivated=false;ShowInTaskbar=false;Topmost=true;Background=Brushes.Black;IsHitTestVisible=false;
            ResizeMode=ResizeMode.NoResize;
            SourceInitialized+=delegate{
                var h=new WindowInteropHelper(this).Handle;
                SetWindowLong(h,-20,GetWindowLong(h,-20)|0x20|0x80|0x08000000);
            };
        }
        internal void Apply(Forms.Screen screen,int value)
        {
            Level=Math.Min(100,Math.Max(15,value));if(Level==100){Hide();return;}
            var r=screen.Bounds;new WindowInteropHelper(this).EnsureHandle();
            var scale=HwndSource.FromHwnd(new WindowInteropHelper(this).Handle).CompositionTarget.TransformFromDevice.M11;
            Left=r.X*scale;Top=r.Y*scale;Width=r.Width*scale;Height=r.Height*scale;
            Opacity=1-Level/100.0;Show();
        }
    }
}
