using System;
using System.IO;
using System.Diagnostics;
using System.Linq;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Collections.Generic;

namespace MyStatus
{
    internal sealed class AppUsage
    {
        internal string Name;internal double Cpu,Ram;
    }
    internal sealed class Extra : IDisposable
    {
        [DllImport("kernel32.dll")]static extern ulong GetTickCount64();
        internal static DateTime Boot {get{return DateTime.Now-TimeSpan.FromMilliseconds(GetTickCount64());}}
        [StructLayout(LayoutKind.Sequential)]struct Core{internal long Idle,Kernel,User,Dpc,Interrupt;internal uint Count;}
        [DllImport("ntdll.dll")]static extern int NtQuerySystemInformation(int kind,[Out]Core[] cores,int len,out int returned);
        [StructLayout(LayoutKind.Sequential)]struct Power{internal byte Ac,Exists,Charging,Discharging;internal uint Spare,Full,Remaining;internal int Rate;internal uint Time,Low,Alert;}
        [DllImport("powrprof.dll")]static extern uint CallNtPowerInformation(int level,IntPtr nil,int inSize,out Power power,int size);
        Core[] old;
        internal double[] Load=new double[0];
        internal int WifiBars=-1;
        internal double Volume=double.NaN,Watts=double.NaN,Gpu=double.NaN,FullWh=double.NaN,Battery=double.NaN,Commit=double.NaN;
        internal bool Muted;
        internal string CpuName="",GpuName="",BatteryInfo="",TimeLeft="",Wifi="检测中",Bt="检测中",Layout="",Frequency="";
        internal List<ScreenControl> Screens=new List<ScreenControl>();
        internal List<string> Volumes=new List<string>(),Sensors=new List<string>(),Interfaces=new List<string>();
        internal List<AppUsage> Tasks=new List<AppUsage>();
        internal double Received,Sent;
        internal double[] Cores()
        {
            int sz=Marshal.SizeOf(typeof(Core));var rows=new Core[Environment.ProcessorCount];int bytes;
            if(NtQuerySystemInformation(8,rows,sz*rows.Length,out bytes)!=0)return new double[0];
            var result=new double[rows.Length];
            if(old!=null&&old.Length==rows.Length)
                for(int i=0;i<rows.Length;i++)result[i]=Metrics.CpuUsage(rows[i].Idle-old[i].Idle,rows[i].Kernel-old[i].Kernel+rows[i].User-old[i].User);
            old=rows;return result;
        }
        internal void Update(Sample s,bool audio,bool cores)
        {
            if(cores)Load=Cores();else old=null;
            if(audio)Volume=Audio.Level(false,out Muted);
            Power b;Watts=FullWh=Battery=double.NaN;TimeLeft="";
            if(CallNtPowerInformation(5,IntPtr.Zero,0,out b,Marshal.SizeOf(typeof(Power)))==0 && b.Exists!=0)
            {
                bool valid=b.Full>0 && b.Full!=uint.MaxValue && b.Remaining<=b.Full;
                if(valid) Battery=b.Remaining*100.0/b.Full;
                if(valid && b.Full>1000&&b.Full<500000)FullWh=b.Full/1000.0;
                if(!double.IsNaN(FullWh)&&b.Rate!=int.MinValue&&Math.Abs((long)b.Rate)<400000)
                    Watts=(b.Discharging!=0?-Math.Abs(b.Rate):b.Rate)/1000.0;
                if(b.Discharging!=0&&b.Time>0&&b.Time<604800)TimeLeft="剩余约 "+Math.Ceiling(b.Time/60.0)+" 分钟";
                if(valid&&b.Charging!=0&&b.Rate>0&&b.Remaining<b.Full)TimeLeft="约 "+Math.Ceiling((b.Full-b.Remaining)*60.0/b.Rate)+" 分钟充满";
            }
            if(double.IsNaN(Battery))Battery=s.Battery;
            if(!double.IsNaN(s.Down))Received+=s.Down*duration;
            if(!double.IsNaN(s.Up))Sent+=s.Up*duration;
        }
        double duration;DateTime last=DateTime.MinValue;
        internal void Capture(Sample s,bool audio,bool cores)
        {
            duration=Math.Max(0,Math.Min(8,(s.Time-last).TotalSeconds));if(last==DateTime.MinValue)duration=0;
            last=s.Time;try{Update(s,audio,cores);}catch(Exception){}
        }
        Dictionary<int,long> previous=new Dictionary<int,long>();DateTime procTime;
        internal void Processes()
        {
            var list=new List<AppUsage>();var now=DateTime.UtcNow;
            double span=(now-procTime).Ticks*(double)Environment.ProcessorCount;
            var current=new Dictionary<int,long>();
            foreach(var proc in Process.GetProcesses())using(proc)
            {
                try{
                    if(proc.Id<=4)continue;
                    var name=proc.ProcessName;long ticks=proc.TotalProcessorTime.Ticks,prior;current[proc.Id]=ticks;
                    double cpu=span>0&&previous.TryGetValue(proc.Id,out prior)&&ticks>=prior?100*(ticks-prior)/span:0;
                    if(cpu<=100)list.Add(new AppUsage{Name=name,Cpu=cpu,Ram=proc.WorkingSet64/1048576.0});
                }catch(Exception){}
            }
            Tasks=list.GroupBy(t=>t.Name).Select(q=>new AppUsage{Name=q.Key,Cpu=q.Sum(t=>t.Cpu),Ram=q.Sum(t=>t.Ram)}).ToList();
            previous=current;procTime=now;
        }
        static double Number(string value)
        {
            double n;return double.TryParse(value,NumberStyles.Float,CultureInfo.InvariantCulture,out n)?n:double.NaN;
        }
        const string cim=@"root\cimv2", wmi=@"root\wmi";
        static string One(string ns,string type,string field)
        {
            var d=DeviceAccess.Query(ns,type,field).FirstOrDefault();return d==null?"":d[field];
        }
        internal void Hardware()
        {
            CpuName=One(cim,"Win32_Processor","Name");GpuName=One(cim,"Win32_VideoController","Name");
            double design=Number(One(wmi,"BatteryStaticData","DesignedCapacity"));
            double full=Number(One(wmi,"BatteryFullChargedCapacity","FullChargedCapacity"));
            string cycles=One(wmi,"BatteryCycleCount","CycleCount");
            BatteryInfo=(design>0&&full>0&&full<=design*1.25?"健康度 "+Display.Percent(full*100/design):"")+
                (cycles!="" && cycles!="4294967295"?"   循环 "+cycles+" 次":"");
        }
        internal void Inspect(Kind k)
        {
            if(k==Kind.Cpu) {
                double mhz=Number(One(cim,"Win32_Processor","CurrentClockSpeed"));
                Frequency=mhz>0?(mhz/1000).ToString("0.00")+" GHz":"";
                var readings=DeviceAccess.Query(cim,"Win32_PerfFormattedData_GPUPerformanceCounters_GPUEngine","Name","UtilizationPercentage");
                Func<string,string> engine=name=>name.IndexOf("luid_",StringComparison.Ordinal)>=0?name.Substring(name.IndexOf("luid_",StringComparison.Ordinal)):name;
                Gpu=readings.GroupBy(r=>engine(r["Name"])).Select(g=>g.Sum(r=>Number(r["UtilizationPercentage"]))).DefaultIfEmpty(double.NaN).Max();
                if(Gpu>100)Gpu=100;
            }
            if(k==Kind.Ram)Commit=Number(One(cim,"Win32_PerfFormattedData_PerfOS_Memory","PercentCommittedBytesInUse"));
            if(k==Kind.Disk)
            {
                var drives=new List<string>();
                foreach(var d in DriveInfo.GetDrives())try{
                    if((d.DriveType==DriveType.Fixed||d.DriveType==DriveType.Removable)&&d.IsReady)
                        drives.Add(d.Name+"  "+d.VolumeLabel+"   ·   可用 "+Display.Space(d.AvailableFreeSpace/1073741824.0)+" / "+Display.Space(d.TotalSize/1073741824.0));
                }catch(Exception){}Volumes=drives;
            }
            if(k==Kind.Network)
            {
                var cards=new List<string>();
                foreach(var nic in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces())
                if(nic.OperationalStatus==System.Net.NetworkInformation.OperationalStatus.Up&&nic.NetworkInterfaceType!=System.Net.NetworkInformation.NetworkInterfaceType.Loopback)
                    cards.Add(nic.Name+(nic.Speed>0?"   ·   "+nic.Speed/1000000+" Mbps":""));
                Interfaces=cards;
            }
            if(k==Kind.Sensors)
            {
                var sensors=new List<string>();
                foreach(var r in DeviceAccess.Query(wmi,"MSAcpi_ThermalZoneTemperature","CurrentTemperature"))
                {
                    var t=Number(r["CurrentTemperature"])/10-273.15;if(t>0&&t<140)sensors.Add("ACPI 温区 "+(sensors.Count+1)+"   "+t.ToString("0.0")+" °C");
                }
                foreach(var r in DeviceAccess.Query(wmi,"BatteryTemperature","Temperature"))
                {var t=Number(r["Temperature"])/10-273.15;if(t>-30&&t<100)sensors.Add("电池   "+t.ToString("0.0")+" °C");}
                foreach(var ns in new[]{@"root\LibreHardwareMonitor",@"root\OpenHardwareMonitor"})
                foreach(var r in DeviceAccess.Query(ns,"Sensor","Name","SensorType","Value"))
                {
                    string type=r["SensorType"],suffix=type=="Temperature"?" °C":type=="Fan"?" RPM":type=="Power"?" W":"";
                    double val=Number(r["Value"]);
                    if(suffix!=""&&!double.IsNaN(val))sensors.Add(r["Name"]+"   "+val.ToString("0.#")+suffix);
                }
                Sensors=sensors.Distinct().ToList();
            }
        }
        public void Dispose(){previous.Clear();}
    }
}
