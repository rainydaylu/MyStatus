using System;
using System.Linq;
using System.Globalization;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Management;
using System.Diagnostics;
using Windows.Devices.Radios;
using Windows.Devices.Enumeration;
using Windows.Devices.Bluetooth;
using Windows.Networking.Connectivity;
using Windows.Foundation;
using Forms=System.Windows.Forms;

namespace MyStatus
{
    internal static class DeviceAccess
    {
        internal static void Open(string uri)
        {
            try{Process.Start(new ProcessStartInfo(uri){UseShellExecute=true});}
            catch(Exception){System.Windows.MessageBox.Show("请在 Windows 设置中打开此项。","MyStatus");}
        }
        internal static async Task<T> Done<T>(IAsyncOperation<T> op)
        {
            for(int i=0;i<300 && op.Status==AsyncStatus.Started;i++)await Task.Delay(60);
            if(op.Status==AsyncStatus.Started){op.Cancel();throw new TimeoutException();}
            try{return op.GetResults();}finally{op.Close();}
        }
        internal static async Task<string> GetRadio(RadioKind kind,bool toggle)
        {
            try
            {
                var radios=await Done(Radio.GetRadiosAsync());var radio=radios.FirstOrDefault(r=>r.Kind==kind);
                if(radio==null)return "未检测到设备";
                if(toggle)
                {
                    if(await Done(Radio.RequestAccessAsync())!=RadioAccessStatus.Allowed)return "未获系统授权";
                    var next=radio.State==RadioState.On?RadioState.Off:RadioState.On;
                    if(await Done(radio.SetStateAsync(next))!=RadioAccessStatus.Allowed)return "无法更改开关";
                }
                return radio.State==RadioState.On?"已开启":radio.State==RadioState.Off?"已关闭":"不可用";
            }catch(Exception){return "系统未提供状态";}
        }
        internal static string WifiInfo(){int bars;return WifiInfo(out bars);}
        internal static string WifiInfo(out int bars)
        {
            bars=0;
            try {
                var p=NetworkInformation.GetConnectionProfiles().FirstOrDefault(q=>q.IsWlanConnectionProfile &&
                    q.GetNetworkConnectivityLevel()!=NetworkConnectivityLevel.None);
                if(p!=null){
                    var signal=p.GetSignalBars();
                    bars=signal.HasValue?Math.Max(1,Math.Min(3,(int)Math.Ceiling(signal.Value*3.0/5))):3;
                    return p.ProfileName+"   ·   "+(signal.HasValue?signal.Value+"/5 格":"—")+
                        "\n"+p.NetworkSecuritySettings.NetworkAuthenticationType+"   ·   "+Math.Round(p.NetworkAdapter.InboundMaxBitsPerSecond/1e6)+" Mbps";
                }
            }catch(Exception){}
            return "未连接无线网络";
        }
        internal static async Task<List<string>> Paired()
        {
            var list=new List<string>();
            try {
                const string charge="System.Devices.Aep.Bluetooth.Le.BatteryLevel";
                const string connected="System.Devices.Aep.IsConnected";
                foreach(var sel in new[]{BluetoothDevice.GetDeviceSelectorFromPairingState(true), BluetoothLEDevice.GetDeviceSelectorFromPairingState(true)})
                {
                    var dev=await Done(DeviceInformation.FindAllAsync(sel,new[]{charge,connected},DeviceInformationKind.AssociationEndpoint));
                    foreach(var item in dev){
                        object v,b;
                        var state=item.Properties.TryGetValue(connected,out v) && v is bool && (bool)v?"已连接":"已配对";
                        if(item.Properties.TryGetValue(charge,out b)&&b!=null)state+="  "+b+"%";
                        if(!string.IsNullOrWhiteSpace(item.Name))list.Add(item.Name+"   ·   "+state);
                    }
                }
            }catch(Exception){}
            return list.Distinct().ToList();
        }
        [DllImport("user32.dll")]static extern int GetKeyboardLayoutList(int n,[Out] IntPtr[] list);
        [DllImport("user32.dll")]static extern IntPtr GetKeyboardLayout(uint tid);
        [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(IntPtr hwnd,out uint pid);
        [DllImport("user32.dll")]static extern bool PostMessage(IntPtr hwnd,uint message,IntPtr wp,IntPtr lp);
        [DllImport("user32.dll")]static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")]static extern bool IsWindow(IntPtr h);
        [DllImport("user32.dll")]static extern bool SetForegroundWindow(IntPtr h);
        static IntPtr previous;
        static readonly uint self=(uint)Process.GetCurrentProcess().Id;
        internal static void RememberApp()
        {
            IntPtr h=GetForegroundWindow();uint pid;
            if(h!=IntPtr.Zero && GetWindowThreadProcessId(h,out pid)!=0 && pid!=self)previous=h;
        }
        internal static List<IntPtr> Layouts()
        {
            var arr=new IntPtr[GetKeyboardLayoutList(0,null)];int n=GetKeyboardLayoutList(arr.Length,arr);
            return arr.Take(n).ToList();
        }
        internal static string Language(IntPtr id)
        {
            try{return CultureInfo.GetCultureInfo((int)(id.ToInt64()&65535)).DisplayName;}
            catch(Exception){return "键盘 "+id.ToInt64().ToString("X");}
        }
        internal static IntPtr Layout()
        {
            uint pid;return GetKeyboardLayout(GetWindowThreadProcessId(previous,out pid));
        }
        internal static bool Switch(IntPtr id)
        {
            if(!IsWindow(previous))return false;
            SetForegroundWindow(previous);
            return PostMessage(previous,0x50,IntPtr.Zero,id);
        }
        internal static List<Dictionary<string,string>> Query(string scope,string cls,params string[] fields)
        {
            var rows=new List<Dictionary<string,string>>();
            try{
                using(var search=new ManagementObjectSearcher(scope,"SELECT * FROM "+cls))
                {
                    search.Options.Timeout=TimeSpan.FromSeconds(2);
                    using(var data=search.Get())foreach(ManagementBaseObject item in data)using(item)
                    {
                        var row=new Dictionary<string,string>();
                        foreach(var key in fields) {try{row[key]=Convert.ToString(item[key],CultureInfo.InvariantCulture);}catch{row[key]="";}}
                        rows.Add(row);if(rows.Count==64)break;
                    }
                }
            }catch(Exception){}
            return rows;
        }
    }

    internal sealed class ScreenControl
    {
        [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
        struct Physical {internal IntPtr Handle;[MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)]internal string Label;}
        [StructLayout(LayoutKind.Sequential)]struct Point {internal int X,Y;}
        [DllImport("user32.dll")]static extern IntPtr MonitorFromPoint(Point pt,uint flags);
        [DllImport("dxva2.dll")]static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(IntPtr h,out uint n);
        [DllImport("dxva2.dll")]static extern bool GetPhysicalMonitorsFromHMONITOR(IntPtr h,uint count,[Out] Physical[] m);
        [DllImport("dxva2.dll")]static extern bool DestroyPhysicalMonitors(uint count,Physical[] m);
        [DllImport("dxva2.dll")]static extern bool GetMonitorBrightness(IntPtr h,out uint min,out uint value,out uint max);
        [DllImport("dxva2.dll")]static extern bool SetMonitorBrightness(IntPtr h,uint value);
        [DllImport("dxva2.dll")]static extern bool GetMonitorContrast(IntPtr h,out uint min,out uint value,out uint max);
        [DllImport("dxva2.dll")]static extern bool SetMonitorContrast(IntPtr h,uint value);
        internal Forms.Screen Screen;
        internal string Name;
        internal bool Internal;
        internal int Light=-1,Contrast=-1,Speaker=-1;
        [DllImport("dxva2.dll")]static extern bool GetVCPFeatureAndVCPFeatureReply(IntPtr h,byte code,out uint type,out uint current,out uint max);
        [DllImport("dxva2.dll")]static extern bool SetVCPFeature(IntPtr h,byte code,uint value);
        internal bool SetSpeaker(int desired)
        {
            lock(gate)try{
                return Speaker>=0&&Forms.Screen.AllScreens.Any(x=>x.DeviceName==Screen.DeviceName&&x.Bounds==Screen.Bounds)
                    &&Ddc(Math.Min(100,Math.Max(0,desired)),false,true);
            }catch(Exception){return false;}
        }
        static readonly object gate=new object();
        // Resolve a fresh physical handle after every display change. Never write on detection.
        bool Ddc(int desired,bool contrast,bool speaker=false)
        {
            var b=Screen.Bounds; uint n;
            var mon=MonitorFromPoint(new Point{X=b.Left+b.Width/2,Y=b.Top+b.Height/2},0);
            if(mon==IntPtr.Zero||!GetNumberOfPhysicalMonitorsFromHMONITOR(mon,out n)||n!=1)return false;
            var items=new Physical[n];
            if(!GetPhysicalMonitorsFromHMONITOR(mon,n,items))return false;
            try {
                var h=items[0].Handle;uint lo,current,hi;
                if(speaker){
                    uint type;
                    if(!GetVCPFeatureAndVCPFeatureReply(h,0x62,out type,out current,out hi)||type!=1||hi==0||hi>65535||current>hi)return false;
                    if(desired>=0){
                        current=(uint)Math.Round(hi*desired/100.0);
                        if(!SetVCPFeature(h,0x62,current))return false;
                    }
                    Speaker=(int)Math.Round(100.0*current/hi);return true;
                }
                bool ok=contrast?GetMonitorContrast(h,out lo,out current,out hi):GetMonitorBrightness(h,out lo,out current,out hi);
                if(!ok||hi<=lo||current<lo||current>hi)return false;
                if(desired>=0){
                    current=lo+(uint)Math.Round((hi-lo)*desired/100.0);
                    if(!(contrast?SetMonitorContrast(h,current):SetMonitorBrightness(h,current)))return false;
                }
                int val=(int)Math.Round(100.0*(current-lo)/(hi-lo));
                if(contrast)Contrast=val;else Light=val;
                if(!string.IsNullOrWhiteSpace(items[0].Label))Name=items[0].Label;
                return true;
            }finally{DestroyPhysicalMonitors(n,items);}
        }
        bool Builtin(int desired)
        {
            if(Forms.Screen.AllScreens.Length!=1)return false;
            if(desired<0)
            {
                var data=DeviceAccess.Query(@"root\wmi","WmiMonitorBrightness","Active","CurrentBrightness").FirstOrDefault(x=>x["Active"]=="True");int v;
                if(data==null||!int.TryParse(data["CurrentBrightness"],out v))return false;
                Light=v;Name="内置显示器";Internal=true;return true;
            }
            using(var search=new ManagementObjectSearcher(@"root\wmi","SELECT * FROM WmiMonitorBrightnessMethods WHERE Active=TRUE"))
            using(var values=search.Get())foreach(ManagementObject m in values)using(m){
                if(Convert.ToInt32(m.InvokeMethod("WmiSetBrightness",new object[]{(uint)0,(byte)desired}))!=0)return false;
                Light=desired;return true;
            }
            return false;
        }
        internal bool Set(int value,bool contrast)
        {
            lock(gate)try{
                if(!Forms.Screen.AllScreens.Any(x=>x.DeviceName==Screen.DeviceName&&x.Bounds==Screen.Bounds))return false;
                value=Math.Max(0,Math.Min(100,value));
                return !contrast&&Internal?Builtin(value):Ddc(value,contrast);
            }catch(Exception){return false;}
        }
        internal static List<ScreenControl> Scan()
        {
            lock(gate){
                var list=new List<ScreenControl>();
                foreach(var s in Forms.Screen.AllScreens)
                {
                    var d=new ScreenControl{Screen=s,Name="显示器 "+(list.Count+1)};
                    try{if(!d.Ddc(-1,false))d.Builtin(-1);d.Ddc(-1,true);d.Ddc(-1,false,true);}catch(Exception){}
                    list.Add(d);
                }
                return list;
            }
        }
    }
}
