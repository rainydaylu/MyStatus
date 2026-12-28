using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Win32;

namespace MyStatus
{
    // Persisted identifiers are append-only. The first five also identify v0.1 cards.
    internal enum Kind { Cpu, Ram, Network, Disk, Power, Uptime, Sound, Display, Wifi, Bluetooth, Input, Sensors }
    internal sealed partial class Preferences
    {
        internal static readonly string[] Names = { "CPU 与 GPU","内存","网络","磁盘","电池","电脑开启时间","声音","显示器","Wi-Fi","蓝牙","输入法","传感器" };
        internal static readonly string[] Icons = { "\uE950","\uE964","\uE968","\uEDA2","\uE83E","\uE823","\uE767","\uE7F4","\uE701","\uE702","\uE765","\uE9D9" };
        internal List<Kind> Order;
        internal int[] Size;
        internal int Theme, Tint;
        internal bool Mini;
        internal static readonly string DirectoryPath=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"MyStatusPreview");
        readonly string path;
        internal string Folder {get{return Path.GetDirectoryName(path);}}
        Dictionary<string,string> props=new Dictionary<string,string>();
        internal string Get(string key,string fallback) {string s;return props.TryGetValue(key,out s)?s:fallback;}
        internal int Num(string key,int fallback,int min,int max)
        {
            int n;return int.TryParse(Get(key,""),out n)?Math.Max(min,Math.Min(max,n)):fallback;
        }
        internal bool On(string key,bool fallback=false) {return Get(key,fallback?"1":"0")=="1";}
        internal void Set(string key,object value)
        {
            props[key]=value is bool?((bool)value?"1":"0"):value.ToString().Replace("\n"," ").Replace("\r"," ");
        }
        internal double Scale {get{return Num("scale",100,50,125)/100.0;}}
        internal int Period {get{return Num("period",1,1,5);}}
        internal bool Trio {get{return On("trio",true);}}
        internal bool Enabled(Kind k){return Size[(int)k]>0;}
        internal bool Small(Kind k){return Size[(int)k]==1;}
        internal bool Resize(Kind k,int size)
        {
            int i=(int)k;
            if(size<0||size>(Large(k)?3:2))return false;
            if(size==0&&Enabled(k)){
                if(Size.Count(n=>n!=0)==1)return false;
                Set("lastSize"+k,Size[i]);
            }
            if(size>0&&size!=Size[i]&&On("freeLayout")&&Enabled(k)){
                var layout=Board();var pos=layout.Cards[k].TopLeft;
                Store(layout.Place(k,size,pos,false));
            }
            Size[i]=size;return true;
        }
        internal bool ToggleCard(Kind k)
        {
            return Resize(k,Enabled(k)?0:Num("lastSize"+k,1,1,Large(k)?3:2));
        }
        internal bool Large(Kind k) {return k==Kind.Cpu||k==Kind.Ram||k==Kind.Disk||k==Kind.Network||k==Kind.Sensors;}
        internal bool Readout(Kind k){return On("meter"+k,k==Kind.Network||k==Kind.Cpu);}
        internal Preferences(string filename)
        {
            path=filename;Reset();
            try { if(File.Exists(path))Load(File.ReadAllLines(path)); }
            catch(IOException){}catch(UnauthorizedAccessException){}
        }
        internal void Reset()
        {
            Order=new List<Kind>{Kind.Uptime,Kind.Sound,Kind.Display,Kind.Wifi,Kind.Bluetooth,Kind.Input,Kind.Cpu,Kind.Ram,Kind.Network,Kind.Disk,Kind.Sensors,Kind.Power};
            Size=new[]{1,1,2,2,2,2,1,1,0,0,0,0};
            Theme=0;Tint=28;Mini=false;Pack();
            foreach(string k in new[]{"depth","glow","blur","scale","density","cards"})props.Remove(k);
        }
        internal void Load(string[] lines)
        {
            if(lines.Length<5)return;
            var a=lines[0].Split(',');var b=lines[1].Split(',');
            if(a.Length<5||a.Length>Names.Length||b.Length!=a.Length)return;
            int theme,tint;
            if(!int.TryParse(lines[2],out theme)||theme<0||theme>2||!int.TryParse(lines[3],out tint)||tint<0||tint>100)return;
            var order=new List<Kind>();var sizes=new int[Names.Length];
            for(int i=0;i<a.Length;i++)
            {
                int n,z;
                if(!int.TryParse(a[i],out n)||n<0||n>=a.Length||order.Contains((Kind)n)||!int.TryParse(b[i],out z)||z<0||z>3)return;
                order.Add((Kind)n);sizes[i]=z;
            }
            if(sizes.Sum()==0)return;
            for(int j=a.Length;j<Names.Length;j++)order.Add((Kind)j);
            if(a.Length==5)
            {
                foreach(var k in new[]{Kind.Display,Kind.Sound,Kind.Uptime}){
                    order.Remove(k);order.Insert(0,k);sizes[(int)k]=k==Kind.Uptime?2:1;
                }
            }
            Order=order;Size=sizes;Theme=theme;Tint=tint;Mini=lines[4]=="1";
            foreach(var line in lines.Skip(5)) {int pos=line.IndexOf('=');if(pos>0)Set(line.Substring(0,pos),line.Substring(pos+1));}
            // Retire old tray and wheel preferences on the next save.
            foreach(string key in new[]{"light","lampKeys","mode","morse","lightLevel","breath","sensitivity","mos","smooth","reverse","horizontal","step","gain","duration"})props.Remove(key);
        }
        internal bool Save()
        {
            try
            {
                Directory.CreateDirectory(Folder);
                File.WriteAllLines(path+".tmp",new[]{string.Join(",",Order.Select(k=>(int)k)),string.Join(",",Size),
                    Theme.ToString(),Tint.ToString(),Mini?"1":"0"}.Concat(props.Select(x=>x.Key+"="+x.Value)));
                if(File.Exists(path))File.Replace(path+".tmp",path,null);else File.Move(path+".tmp",path);
                return true;
            }
            catch(IOException){return false;}catch(UnauthorizedAccessException){return false;}
        }
        internal bool Dark
        {
            get
            {
                if(Theme!=0)return Theme==2;
                try{return Convert.ToInt32(Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize","AppsUseLightTheme",1))==0;}
                catch(Exception){return false;}
            }
        }
        internal void Move(Kind source,Kind target)
        {
            int index=Order.IndexOf(target);if(index<0||source==target||!Order.Remove(source))return;Order.Insert(index,source);Pack();
        }
    }
}
