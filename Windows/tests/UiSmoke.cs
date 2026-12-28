using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using System.IO;
using System.Collections.Generic;
using System.Diagnostics;
using MyStatus;

internal static partial class UiSmoke
{
    static IEnumerable<DependencyObject> All(DependencyObject root)
    {
        yield return root;
        for (int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)
            foreach(var el in All(VisualTreeHelper.GetChild(root,i))) yield return el;
    }
    static void Click(FrameworkElement parent,string name)
    {
        parent.UpdateLayout();
        Console.WriteLine("Click "+name);
        var button=All(parent).OfType<Button>().First(b=> b.IsEnabled && ((b.ToolTip as string)==name || (b.Content as string)==name || System.Windows.Automation.AutomationProperties.GetName(b)==name));
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }
    static void Require(bool test,string description)
    {
        if(!test) throw new InvalidOperationException("Failed: "+description);
        Console.WriteLine("PASS "+description);
    }
    static void TestPlugin(Host host)
    {
        string path=host.PluginFolder;
        Directory.CreateDirectory(path);
        string target=Path.Combine(path,"ClockPlugin.dll");
        try{
            File.Copy("ClockPlugin.dll",target);
            host.DiscoverPlugins();
            var module=host.Extensions.Single();
            Require(module.Plugin==null,"untrusted plugin disabled");
            Require(module.Start()&&module.Plugin.CreateCard()!=null,"load trusted clock example");
            module.Stop();Require(module.Plugin==null,"stop extension");
        }finally{File.Delete(target);Directory.Delete(path);host.DiscoverPlugins();}
        Require(host.Extensions.Count==0,"removed extension directory refreshed");
    }
    static void TestLogic(string dir)
    {
        var p=new Preferences(Path.Combine(dir,"absent"));
        p.Load(new[]{"3,1,2,0,4","1,1,0,2,2","2","33","0"});
        Require(p.Order.Count==12&&p.Order.Where(k=>(int)k<5).First()==Kind.Disk&&p.Enabled(Kind.Sound)&&p.Theme==2&&p.Tint==33&&p.Size[2]==0,"legacy migration");
        p.Load(new[]{"5,6,7,0,2,1,3,4,8,9,10,11","2,1,1,2,2,2,1,1,0,0,0,0","0","36","0","light=1","lampKeys=1","mode=2","scale=84","mos=1","smooth=1","reverse=1","step=14"});
        Require(!p.On("light")&&!p.On("lampKeys")&&p.Scale==.84&&p.Size[0]==2,"0.2 migration preserves layout and drops obsolete options");
        foreach(Kind k in p.Order.Where(k=>k!=Kind.Cpu))p.Resize(k,0);
        Require(!p.ToggleCard(Kind.Cpu)&&p.Enabled(Kind.Cpu),"cannot disable last card");
        Require(!p.Resize(Kind.Sound,3),"invalid card size rejected");
        Require(!p.On("mos")&&!p.On("smooth")&&!p.On("reverse")&&p.Get("step","")=="","obsolete wheel settings removed");
        CheckBoard(dir);
        var clip=new Clip{Text="Month\tDays\nJan\t31"};Require(clip.Type=="表格","table type");
        clip.Text="#4066F1";Require(clip.Type=="颜色","color type");
        var energy=new Energy(dir);var t=DateTime.UtcNow.AddHours(-2);
        for(int i=0;i<=60;i++){
            var sample=new Energy.Record{Time=t.AddMinutes(i),Percent=90-i*.15,Ac=false};
            sample.Shares["SampleApp"]=7;energy.Add(sample,false);
        }
        energy.Fit();Require(energy.Windows==4&&energy.Factors>0&&Math.Abs(energy.Global-1)<.01,"minute fitting");
        var e=new Energy(dir);
        for(int i=0;i<=60;i++)e.Add(new Energy.Record{Time=t.AddMinutes(i),Ac=true,Percent=100},false);
        e.Fit();Require(e.Windows==0,"AC excluded");
    }
    static Instrument Cpu(FrameworkElement parent)
    {
        parent.UpdateLayout();
        return All(parent).OfType<Instrument>().Single(t=>t.Kind==Kind.Cpu);
    }
    static void TestLayout(Host host)
    {
        var w=host.Settings;var p=host.Pref;var v=host.Main;
        w.UpdateLayout();
        var names=All(w).OfType<Button>().Select(b=>b.ToolTip as string).ToList();
        Require(!names.Contains("标志灯光")&&!names.Contains("Ctrl + Alt + B   状态灯"),"removed tray effect");
        foreach(var name in Preferences.Names)
            Require(names.Contains("拖动排序 "+name)&&!names.Contains("上移 "+name)&&!names.Contains("下移 "+name)
                &&(names.Contains("启用 "+name)||names.Contains("停用 "+name)),"sidebar controls "+name);
        var input=All(w).OfType<TextBox>().First();
        input.Text="CPU";w.UpdateLayout();
        Require(All(w).OfType<Button>().Any(b=>b.IsVisible&&(string)b.ToolTip=="停用 CPU 与 GPU")&&
            !All(w).OfType<Button>().Any(b=>b.IsVisible&&(string)b.ToolTip=="停用 内存"),"sidebar search keeps controls");
        input.Clear();
        Click(w,"CPU 与 GPU");
        Require(w.Page==0,"select CPU from sidebar");
        var paired=Cpu(w);
        Require(paired.ActualWidth>=110&&paired.ActualWidth<170,"initial half width preview");
        Click(w,"停用 内存");
        int original=p.Order.IndexOf(Kind.Cpu);
        var before=p.Order.ToArray();var earlier=before[original-3];
        Require(w.ProbeDrag(Kind.Cpu,earlier,false)&&p.Order.SequenceEqual(before),"escape cancels the drag and leaves settings open");
        Require(w.ProbeDrag(Kind.Cpu,Kind.Disk,true,true)&&p.Order.SequenceEqual(before),"outside drop cancels");
        Require(w.ProbeDrag(Kind.Cpu,earlier,true),"lift, insert marker and release");
        Require(p.Order.IndexOf(Kind.Cpu)==original-3&&new Preferences(prefsFile(p.Folder)).Order[original-3]==Kind.Cpu,"upward move persists on disk");
        Require(w.ProbeDrag(Kind.Cpu,before[original-1],true)&&p.Order.SequenceEqual(before),"move down and restore original order");
        Require(w.ProbeDrag(Kind.Cpu,Kind.Cpu,true)&&p.Order.SequenceEqual(before),"same-slot drop is a no-op");
        w.UpdateLayout();
        var query=All(w).OfType<TextBox>().First();query.Text="电";
        Require(w.ProbeDrag(Kind.Power,Kind.Uptime,true)&&p.Order[0]==Kind.Power&&p.Order.Last()==Kind.Uptime
            &&before.Skip(1).Take(10).SequenceEqual(p.Order.Skip(1).Take(10)),"filtered drag keeps hidden slots stable");
        Require(w.ProbeDrag(Kind.Power,Kind.Uptime,true)&&p.Order.SequenceEqual(before),"filtered drag back");
        w.Select(0);
        Click(w,"大");Click(w,"停用 CPU 与 GPU");
        Require(!new Preferences(prefsFile(p.Folder)).Enabled(Kind.Cpu),"disable persisted");
        Click(w,"启用 CPU 与 GPU");
        Require(p.Size[0]==3&&Cpu(w).ActualHeight>130,"restore previous size");
        p.Set("scale",84);
        var actual=new List<Size>();var previews=new List<Size>();
        foreach(string size in new[]{"小","中","大"}){
            Click(w,size);
            var preview=Cpu(w);previews.Add(preview.RenderSize);
            host.ShowPanel();
            var real=Cpu(v);actual.Add(real.RenderSize);
            Console.WriteLine("CPU "+size+" preview "+preview.RenderSize+" dashboard "+real.RenderSize);
            Require(!All(v).OfType<Instrument>().Any(t=>t.Kind==Kind.Ram)&&Math.Abs(v.Width-376*.84)<1,"hidden RAM and scaled dashboard "+size);
            v.Dismiss();
        }
        foreach(var sizes in new[]{previews,actual}){
            Require(sizes[0].Width>=110&&sizes[1].Width>1.9*sizes[0].Width,"single small remains half width");
            Require(sizes[1].Width==sizes[2].Width&&sizes[2].Height>sizes[1].Height+20&&sizes[1].Height>sizes[0].Height,"three distinct rendered sizes");
        }
        Click(w,"启用 内存");
        Click(w,"小");
        p.Set("scale",100);
        host.ShowPanel();var face=Cpu(v);
        var ram=All(v).OfType<Instrument>().Single(t=>t.Kind==Kind.Ram);
        Require(Math.Abs(ram.TranslatePoint(new Point(),v).Y-face.TranslatePoint(new Point(),v).Y)<1&&
            ram.TranslatePoint(new Point(),v).X>face.TranslatePoint(new Point(),v).X+face.ActualWidth,"two small cards share row");
        v.Dismiss();
        w.Raise();
    }
    [STAThread]
    static int Main(string[] args)
    {
        string dir=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N"));
        var prefs=new Preferences(Path.Combine(dir,"test.txt"));
        var clock=new DispatcherTimer();
        var ui=new Application { ShutdownMode=ShutdownMode.OnExplicitShutdown };
        int code=0;
        using (var host=new Host(prefs))
        {
            var v=host.Main;
            ui.MainWindow=v;
            v.IsVisibleChanged+=delegate {Console.WriteLine("panel visible "+v.IsVisible);};
            v.Deactivated+=delegate {Console.WriteLine("Deactivated");};
            Action<string> capture=delegate(string name) {
                Console.WriteLine("{0} {1} x {2} at {3},{4} acrylic={5}",name,v.ActualWidth,v.ActualHeight,v.Left,v.Top,v.Acrylic);
                if(args.Length>0)
                {
                    var proc=Process.Start(new ProcessStartInfo("Inspect.exe", Process.GetCurrentProcess().Id+" \""+Path.Combine(args[0],name)+"\"") {UseShellExecute=false,CreateNoWindow=true});
                    // PrintWindow must be serviced by the UI thread. Never block here.
                    proc.Dispose();
                }
            };
            int i=0;
            clock.Interval=TimeSpan.FromSeconds(.9);
            clock.Tick+=delegate {
                try
                {
                    Console.WriteLine("STEP "+i);
                    switch(i++)
                    {
                        case 0:
                            Require(v.IsVisible && v.ActualHeight>300 && v.Top>=host.Work.Top && v.Left+v.ActualWidth<=host.Work.Right+1,"anchored");
                            Require(!host.Clipboard.Enabled&&host.Clipboard.Items.Count==0,"clipboard off");
                            Require(All(v).OfType<Instrument>().Count()>=8,"controls and monitors");break;
                        case 1:
                            Require(!double.IsNaN(host.Data.Last.Cpu)&& !double.IsNaN(host.Data.Last.Memory),"live CPU and memory");
                            Console.WriteLine("Sound devices "+Audio.List().Count+" volume "+host.Info.Volume+" screens "+host.Info.Screens.Count+" cores "+host.Info.Load.Length);
                            capture("v3panel");break;
                        case 2:
                            v.OpenDetail(Kind.Cpu);Require(v.Flyout!=null && v.Flyout.IsVisible,"display detail"); break;
                        case 3:
                            capture("v3cpu");break;
                        case 4:
                            Click(v,"自定义面板");Require(host.Settings!=null&&host.Settings.ShowInTaskbar&&host.Settings.IsVisible&&!v.IsVisible,"independent settings");break;
                        case 5:
                            capture("v3settings"); break;
                        case 6:
                            TestLayout(host);
                            Click(host.Settings,"排序");Require(host.Settings.Editor,"arrange");
                            host.Settings.Select((int)Kind.Cpu);break;
                        case 7:
                            capture("v3order");break;
                        case 8:
                            CheckGrip(host.Settings,prefs);
                            Click(host.Settings,"大");Require(prefs.Size[(int)Kind.Cpu]==3,"large card");
                            Require(Cpu(host.Settings).ActualHeight>130,"editor large CPU preview");
                            Click(host.Settings,"上移");Click(host.Settings,"排序");
                            for(int index=-10;index<Preferences.Names.Length;index++){
                                if(index==-8||index==-6)continue;
                                host.Settings.Select(index);host.Settings.UpdateLayout();
                                Require(host.Settings.IsVisible,"settings page "+index);
                            }
                            host.Settings.Select(-1);Click(host.Settings,"深色");break;
                        case 9:
                            capture("v3darksettings");break;
                        case 10:
                            host.Settings.Close();Require(host.Settings==null,"close independent window");
                            host.ShowPanel();host.ToggleMini();Require(host.Ball.IsVisible&&v.Dark,"theme and ball");
                            var saved=new Preferences(Path.Combine(dir,"test.txt"));
                            Require(saved.Theme==2&&saved.Mini&&saved.Size[(int)Kind.Cpu]==3,"persist");
                            break;
                        case 11:
                            capture("v3dark");
                            break;
                        case 12:
                            host.ToggleMini();
                            v.OpenDetail(Kind.Sound);break;
                        case 13:
                            capture("v3audio");break;
                        case 14:
                            v.OpenDetail(Kind.Display);break;
                        case 15:
                            capture("v3display");break;
                        case 16:
                            v.HideDetail();
                            Click(v,"打开剪贴板");Require(v.Page==2,"clipboard view");
                            v.Dismiss();host.ShowPanel();Require(v.Page==0,"reopen");
                            CheckDevices(host);CheckTrio(args);TestLogic(dir);TestPlugin(host);TestClips(host);CheckShortcuts(dir);TestAllCardSizes(host);
                            foreach(var item in Enum.GetValues(typeof(Kind)).Cast<Kind>()){
                                prefs.Size[(int)item]=2;v.Refresh();v.OpenDetail(item);
                                Require(v.Flyout!=null&&v.Flyout.Key==item,"detail "+item);v.HideDetail();
                                prefs.Size[(int)item]=0;
                            }
                            prefs.Reset();host.Apply();TestFanStart(host);break;
                        case 17: TestFanFinish(host);host.OpenSettings(-4);break;
                        case 18: CheckControls(host);TestIsland(host);host.Settings.Select(0);Click(host.Settings,"大");break;
                        case 19: capture("v3size");break;
                        case 20:
                            host.Settings.Select(-1);host.Settings.UpdateLayout();
                            var locales=All(host.Settings).OfType<ComboBox>().First();locales.SelectedIndex=3;
                            host.Settings.UpdateLayout();
                            Require(All(host.Settings).OfType<TextBlock>().Any(t=>t.Text=="Preferences"),"English sidebar");break;
                        case 21:
                            host.Settings.Close();
                            Lang.Index=1;prefs.Theme=1;host.Apply();host.ShowPanel();v.Dismiss();
                            host.RightClickTray();break;
                        case 22:
                            CheckMenu(host);SaveFlyout(args,"tray-light",host.Menu);
                            Click(host.Menu,"悬浮球");Require(host.Ball!=null&&!host.InMenu,"menu enables ball and closes");break;
                        case 23:CheckBall(host);break;
                        case 24:
                            SaveFlyout(args,"ball-light",host.Ball,host.Ball.Popup);
                            Click(host.Ball.Popup,"悬浮球设置");
                            Require(host.Settings!=null&&host.Settings.Page==-2&&host.Ball.Popup==null,"ball opens reading preferences");
                            host.Settings.Close();prefs.Theme=2;host.Apply();host.Ball.Expand();break;
                        case 25:
                            SaveFlyout(args,"ball-dark",host.Ball,host.Ball.Popup);
                            host.OpenTrayMenu(host.Work.BottomRight,host.Work);break;
                        case 26:
                            CheckMenu(host);var menu=host.Menu;
                            Require(menu.Left+menu.ActualWidth<=host.Work.Right&&menu.Top+menu.ActualHeight<=host.Work.Bottom,"tray clamped to work area");
                            SaveFlyout(args,"tray-dark",menu);
                            Click(menu,"剪贴板");Require(v.Page==2&&v.IsVisible&&!host.InMenu,"menu opens clipboard");
                            v.Dismiss();host.RightClickTray();Click(host.Menu,"设置");
                            Require(host.Settings!=null&&host.Settings.Page==-1&&!host.InMenu,"menu opens settings");
                            host.Settings.Close();host.RightClickTray();Click(host.Menu,"打开 MyStatus");
                            Require(v.IsVisible&&v.Page==0&&!host.InMenu,"menu opens main panel");
                            v.Dismiss();host.RightClickTray();Click(host.Menu,"悬浮球");
                            Require(!prefs.Mini&&host.Ball==null&&!host.InMenu,"tray disables ball");
                            prefs.Set("trio",false);host.Apply();
                            host.RightClickTray();clock.Stop();Click(host.Menu,"退出 MyStatus");
                            Require(host.Disposed,"tray exits");break;
                    }
                }
                catch(Exception ex) {code=1;Console.WriteLine(ex);clock.Stop();host.Exit();}
            };
            clock.Start(); host.ShowPanel();ui.Run();
        }
        if(File.Exists(prefsFile(dir)))File.Delete(prefsFile(dir));
        if(Directory.Exists(dir))Directory.Delete(dir);
        return code;
    }
    static string prefsFile(string dir){return Path.Combine(dir,"test.txt");}
}
