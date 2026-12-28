using System.Windows.Controls.Primitives;
using System;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Windows.Devices.Radios;

namespace MyStatus
{
    internal sealed class Detail:Glass
    {
        internal readonly Kind Key;internal readonly Instrument Chart;
        readonly Host h;readonly Extra info;readonly StackPanel content=new StackPanel();readonly StackPanel live=new StackPanel();
        readonly TextBlock subtitle;
        DateTime refreshed;
        internal Detail(Host host,Palette palette,Kind k):base(palette,host.Pref.Tint,340*host.Pref.Scale)
        {
            Key=k;h=host;info=h.Info;Depth=h.Pref.Num("depth",15,0,100);Material=h.Pref.Num("blur",2,0,2);
            Title="MyStatus · "+Preferences.Names[(int)k];ShowActivated=false;Owner=host.Main;MaxHeight=host.Work.Height-26;
            var root=new DockPanel{Margin=new Thickness(15,12,15,14)};
            var title=Label(Lang.T(Preferences.Names[(int)k]),P.Ink,15,true);
            var header=Pair(title,Across(Glyph("\uE713","栏目设置",delegate{host.OpenSettings((int)k);}),Glyph("\uE711","关闭详情",host.Main.HideDetail)));
            DockPanel.SetDock(header,Dock.Top);root.Children.Add(header);
            if(k<=Kind.Power){
                Chart=new Instrument(k,host.Data,palette,false,true);
                subtitle=Small("最近 "+Chart.Caption);content.Children.Add(subtitle);content.Children.Add(Chart);
            }
            h.InspectNow(k);
            if(k==Kind.Sound)AudioControls();
            if(k==Kind.Display)DisplayControls();
            if(k==Kind.Wifi||k==Kind.Bluetooth)RadioControls();
            if(k==Kind.Input)Layouts();
            if(k==Kind.Sensors){
                foreach(var ext in h.Extensions)if(ext.Plugin is IFanController)
                    try{Fan(ext,(IFanController)ext.Plugin);}catch(Exception){TitleLine("风扇控制器未就绪");}
            }
            if(k==Kind.Power){
                var supply=Pair(Label(h.Data.Last.OnAC?"外接电源":"电池供电",P.Ink,12,true),
                    Label(double.IsNaN(info.Watts)?Display.Percent(info.Battery):Math.Abs(info.Watts).ToString("0.0")+" W",P.Mint,14,true));
                var powerBox=Surface(supply,10,12);powerBox.Margin=new Thickness(0,6,0,4);
                content.Children.Add(powerBox);
                TextLine("电量记录",delegate{host.OpenSettings((int)Kind.Power);});
                TextLine("节电模式与电源设置",delegate{DeviceAccess.Open("ms-settings:powersleep");});
            }
            if(k==Kind.Cpu||k==Kind.Ram)TextLine("打开任务管理器",delegate{DeviceAccess.Open("taskmgr.exe");});
            if(k==Kind.Network)TextLine("网络设置",delegate{DeviceAccess.Open("ms-settings:network-status");});
            if(k==Kind.Disk)TextLine("存储设置",delegate{DeviceAccess.Open("ms-settings:storagesense");});
            content.Children.Add(live);Redraw();
            root.Children.Add(new ScrollViewer{VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,Content=content});
            root.LayoutTransform=new ScaleTransform(h.Pref.Scale,h.Pref.Scale);Content=root;
            PreviewKeyDown+=delegate(object sender,KeyEventArgs e){if(e.Key==System.Windows.Input.Key.Escape)host.Main.Dismiss();};
            Deactivated+=delegate{host.Main.CheckFocus();};
        }
        void TextLine(string s,Action action,bool selected=false)
        {
            var t=Label(Lang.T(s),selected?P.Blue:P.Ink,12,true);t.MaxWidth=250;
            var b=ActionButton(t,s,action,selected,true,33);b.Margin=new Thickness(0,6,0,0);content.Children.Add(b);
        }
        void Line(string text,bool bold=false)
        {
            var b=Small(text);if(bold){b.FontWeight=FontWeights.SemiBold;b.Foreground=P.Ink;}
            b.Margin=new Thickness(1,bold?12:6,0,0);live.Children.Add(b);
        }
        void TitleLine(string t)
        {
            var b=Label(Lang.T(t),P.Ink,13,true);b.Margin=new Thickness(0,11,0,6);content.Children.Add(b);
        }
        void Adjust(string label,int value,Action<int> write)
        {
            var text=Label(value+"%",P.Sub,12);text.Width=40;text.TextAlignment=TextAlignment.Right;
            var bar=Bar(value,0,100,148,delegate(int n){text.Text=n+"%";});
            var delay=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(90)};
            delay.Tick+=delegate{delay.Stop();write((int)Math.Round(bar.Value));};
            bar.ValueChanged+=delegate{delay.Stop();delay.Start();};
            var line=Pair(Label(Lang.T(label),P.Ink,12),Across(bar,text));line.Margin=new Thickness(0,5,0,5);content.Children.Add(line);
        }
        void Fan(PluginFile ext,IFanController fan)
        {
            int min=fan.MinimumRpm,max=fan.MaximumRpm;
            if(min<1||max<=min||max>60000)return;
            var label=Label(fan.Name+"   "+fan.CurrentRpm+" RPM",P.Ink,12,true);
            var auto=ActionButton("恢复自动",null,delegate{},true);
            var mode=Label("系统自动",P.Sub,12);
            Action refresh=delegate{auto.Visibility=ext.Manual?Visibility.Visible:Visibility.Collapsed;mode.Visibility=ext.Manual?Visibility.Collapsed:Visibility.Visible;};
            var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(160)};
            int pending=0;
            var slider=Bar(Math.Max(min,Math.Min(max,fan.CurrentRpm)),min,max,265,delegate(int n){
                pending=n;label.Text=fan.Name+"   "+n+" RPM";ext.Manual=true;refresh();timer.Stop();timer.Start();});
            timer.Tick+=delegate{timer.Stop();if(ext.Plugin==null||!ext.Manual)return;
                try{fan.SetTarget(pending);}catch(Exception){h.Notify("风扇未接受目标转速，请恢复自动。");}};
            auto.Click+=delegate{timer.Stop();try{fan.RestoreAutomatic();ext.Manual=false;refresh();label.Text=fan.Name+"   "+fan.CurrentRpm+" RPM";}
                catch(Exception){h.Notify("控制器未确认恢复自动，请使用厂商工具检查。");}};
            refresh();content.Children.Add(Pair(label,Across(auto,mode)));content.Children.Add(slider);
        }
        void AudioControls()
        {
            foreach(bool input in new[]{false,true})
            {
                bool m;var val=Audio.Level(input,out m);bool mic=input;
                TitleLine(input?"输入设备":"输出设备");
                if(!double.IsNaN(val)){
                    Adjust(input?"输入音量":"音量",(int)Math.Round(val),delegate(int n){bool muted;Audio.Level(mic,out muted,n);});
                    var btn=ActionButton(m?"取消静音":"静音",null,delegate{},false,true);
                    btn.Click+=delegate{bool muted;Audio.Level(mic,out muted,-1,true);btn.Content=muted?"取消静音":"静音";};
                    content.Children.Add(btn);
                }
                foreach(var e in Audio.List().Where(u=>u.Input==input))
                {
                    var device=e;
                    TextLine((device.Selected?"✓   ":"")+device.Name,delegate{
                        if(!Audio.Choose(device.Id))DeviceAccess.Open("ms-settings:sound");
                        else{content.Children.Clear();AudioControls();}
                    },device.Selected);
                }
            }
            foreach(var display in info.Screens.Where(x=>x.Speaker>=0))
            {
                var target=display;TitleLine(display.Name+"   ·   DDC/CI");
                Adjust("扬声器",target.Speaker,async delegate(int n){if(!await System.Threading.Tasks.Task.Run(()=>target.SetSpeaker(n)))h.Notify("显示器不接受音量调节。");});
            }
            TextLine("系统音量合成器",delegate{DeviceAccess.Open("ms-settings:apps-volume");});
        }
        void DisplayControls()
        {
            if(info.Screens.Count==0)TitleLine("正在检查显示器，请稍后刷新");
            foreach(var screen in info.Screens){
                var s=screen;var r=s.Screen.Bounds;
                TitleLine(s.Name+"   ·   "+r.Width+" × "+r.Height);
                if(s.Light>=0)Adjust(s.Internal?"内置亮度":"DDC 亮度",s.Light,n=>h.Brightness(s,n,false));
                else if(h.Pref.On("dimmer"))Adjust("软件亮度",h.ShadeLevel(s),n=>h.Brightness(s,n,false));
                else content.Children.Add(Small("未检测到亮度控制，可在栏目设置中开启软件调暗。"));
                if(s.Contrast>=0)Adjust("对比度",s.Contrast,n=>h.Brightness(s,n,true));
            }
            TextLine("重新检测",async delegate{h.ScanScreens();await System.Threading.Tasks.Task.Delay(1100);
                if(IsVisible){content.Children.Clear();DisplayControls();}});
            TextLine("显示设置",delegate{DeviceAccess.Open("ms-settings:display");});
        }
        async void RadioControls()
        {
            bool wifi=Key==Kind.Wifi;var kind=wifi?RadioKind.WiFi:RadioKind.Bluetooth;
            var line=Small("检测中");content.Children.Add(line);
            TextLine(wifi?"无线网络设置":"配对与管理设备",delegate{DeviceAccess.Open(wifi?"ms-settings:network-wifi":"ms-settings:bluetooth");});
            var state=await DeviceAccess.GetRadio(kind,false);
            line.Text=state;
            if(state=="已开启"||state=="已关闭")
            {
                TextLine(state=="已开启"?"关闭":"开启",async delegate{
                    var result=await DeviceAccess.GetRadio(kind,true);h.Radios();
                    if(!IsVisible)return;
                    if(result.StartsWith("已")){content.Children.Clear();RadioControls();}else line.Text=result;
                });
                if(wifi)TitleLine(DeviceAccess.WifiInfo());
                else foreach(string name in await DeviceAccess.Paired())TitleLine(name);
            }
        }
        void Layouts()
        {
            foreach(var k in DeviceAccess.Layouts()){
                var id=k;TextLine(DeviceAccess.Language(k),delegate{
                    h.Main.Dismiss();if(!DeviceAccess.Switch(id))DeviceAccess.Open("ms-settings:typing");
                },DeviceAccess.Layout()==k);
            }
            TextLine("输入法与语言设置",delegate{DeviceAccess.Open("ms-settings:regionlanguage");});
        }
        internal void Redraw()
        {
            if(Chart!=null)Chart.InvalidateVisual();
            if((DateTime.UtcNow-refreshed).TotalSeconds<2)return;refreshed=DateTime.UtcNow;
            live.Children.Clear();
            if(Key==Kind.Uptime) {Line("开机时间   "+Extra.Boot.ToString("yyyy-MM-dd HH:mm"));Line("已运行   "+Display.Uptime());}
            if(Key==Kind.Cpu){
                Line(info.CpuName+"  "+info.Frequency,true);
                var cores=new UniformGrid{Columns=4,Margin=new Thickness(0,5,0,3)};
                int index=0;
                foreach(double n in info.Load){
                    var t=Label((++index)+"   "+Display.Percent(n),P.Ink,11);t.HorizontalAlignment=HorizontalAlignment.Center;
                    var box=Surface(t,6,5);box.Margin=new Thickness(1.5);box.Background=P.Active;cores.Children.Add(box);}
                live.Children.Add(cores);
                Line("GPU  "+(double.IsNaN(info.Gpu)?"":Display.Percent(info.Gpu)+"   ")+info.GpuName);
            }
            if(Key==Kind.Ram&&!double.IsNaN(info.Commit))Line("已提交内存占上限的 "+Display.Percent(info.Commit));
            if((Key==Kind.Ram||Key==Kind.Cpu)&&h.Pref.On("apps"+Key,true)){
                Line("占用最高的应用",true);
                foreach(var app in info.Tasks.OrderByDescending(t=>Key==Kind.Cpu?t.Cpu:t.Ram).Take(5))
                    Line(app.Name+"    "+(Key==Kind.Cpu?app.Cpu.ToString("0.0")+"%":app.Ram.ToString("0")+" MB"));
            }
            if(Key==Kind.Network){
                Line("本次累计   ↓ "+Bytes(info.Received)+"    ↑ "+Bytes(info.Sent),true);
                foreach(var x in info.Interfaces)Line(x);
            }
            if(Key==Kind.Disk)foreach(var x in info.Volumes)Line(x);
            if(Key==Kind.Sensors)foreach(var x in info.Sensors.DefaultIfEmpty("当前设备未公开温度或风扇读数。"))Line(x);
            if(Key==Kind.Power){
                if(info.BatteryInfo!="")Line(info.BatteryInfo);
                if(info.TimeLeft!="")Line(info.TimeLeft,true);
                if(!double.IsNaN(info.Watts))Line((info.Watts<0?"放电":"充电")+"   "+Math.Abs(info.Watts).ToString("0.0")+" W");
                Line("App 耗电估算   ·   %/h",true);
                if(h.AppRates.Count==0)Line("需要有效的放电功率或已校准的电量记录。");
                foreach(var e in h.AppRates.OrderByDescending(x=>x.Value).Take(5))Line(e.Key+"    "+e.Value.ToString("0.00")+"%/h");
            }
        }
        static string Bytes(double n){return Display.Speed(n).Replace("/s","");}
    }
}
