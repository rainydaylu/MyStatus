using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MyStatus;

// Test assembly only. Detach from WM_CLIPBOARDUPDATE before feeding synthetic data.
// No listener is registered, and no calls to the system clipboard are needed.
namespace MyStatus
{
    internal sealed partial class SettingsWindow
    {
        internal bool ProbeEdit(Kind k,bool resize,double dx,double dy,bool save)
        {
            UpdateLayout();
            var layer=tileLayers[k];
            var origin=layer.TranslatePoint(new Point(resize?layer.ActualWidth-13:24,resize?layer.ActualHeight-13:22),previewScroll);
            BeginEdit(k,resize,origin);
            if(editing==null)throw new InvalidOperationException("no pointer capture");
            var original=p.Board().Cards[k];var size=p.Size[(int)k];
            TrackEdit(origin+new Vector(dx,dy));
            UpdateLayout();
            bool ok=p.Size[(int)k]==size&&p.Board().Cards[k]==original&&
                (!editing.Started||(resize?layer.ActualHeight==editing.Result.Cards[k].Height:
                !editing.Inside||outline.Visibility==Visibility.Visible));
            if(save)EndEdit(true);
            else RaiseEvent(new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,
                PresentationSource.FromVisual(this),0,System.Windows.Input.Key.Escape){RoutedEvent=PreviewKeyDownEvent});
            UpdateLayout();
            return ok&&editing==null&&IsVisible&&!previewScroll.IsMouseCaptured;
        }
        internal bool CrossDrag(Kind key,bool save)
        {
            UpdateLayout();
            var start=sidebarGrips[key].TranslatePoint(new Point(18,14),leftScroll);
            var finish=preview.TranslatePoint(new Point(108,156),leftScroll);
            if(!BeginReorder(key,start))return false;
            TrackReorder(finish);
            bool ok=reorder.Preview!=null&&outline.IsVisible&&!p.Enabled(key);
            EndReorder(save);UpdateLayout();
            return ok&&!leftScroll.IsMouseCaptured&&p.Enabled(key)==save;
        }
        internal int GripLines {get{return ((StackPanel)sidebarGrips[Kind.Cpu].Content).Children.Count;}}
        internal bool ProbeDrag(Kind from,Kind to,bool drop,bool outside=false)
        {
            UpdateLayout();
            var source=sidebarGrips[from];var target=sidebarGrips[to];
            var start=source.TranslatePoint(new Point(16,14),leftScroll);
            var finish=target.TranslatePoint(new Point(16,14),leftScroll);
            if(!BeginReorder(from,start))return false;
            var initial=p.Order.ToArray();
            TrackReorder(finish);
            bool placed=marker.Visibility==Visibility.Visible&&reorder.Items[reorder.To]==to&&
                marker.Parent==sidebar&&Panel.GetZIndex(marker)<Panel.GetZIndex(sidebarRows[from])&&
                sidebarRows[from].Effect!=null&&p.Order.SequenceEqual(initial);
            if(outside)TrackReorder(new Point(-50,finish.Y));
            if(drop)EndReorder(true);
            else RaiseEvent(new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,
                PresentationSource.FromVisual(this),0,System.Windows.Input.Key.Escape){RoutedEvent=PreviewKeyDownEvent});
            return placed&&reorder==null&&marker.Visibility==Visibility.Collapsed&&IsVisible&&!leftScroll.IsMouseCaptured;
        }
    }
    internal sealed partial class Host
    {
        internal void RightClickTray(){TrayMouseUp(tray,new System.Windows.Forms.MouseEventArgs(System.Windows.Forms.MouseButtons.Right,1,0,0,0));}
        internal bool TrioActive{get{return tray.Visible&&dynamicIcon!=null&&tray.Icon==dynamicIcon;}}
    }
    internal sealed partial class Clips
    {
        internal void StartFixture(Preferences p)
        {
            if(Enabled || p.Folder==Preferences.DirectoryPath)throw new InvalidOperationException();
            source.RemoveHook(OnMessage);
            Enabled=true;Configure(p);
        }
    }
}

internal static partial class UiSmoke
{
    sealed class TestFan : IWindowsPlugin, IFanController
    {
        internal int Target;
        public string Name {get{return "Test fan";}}
        public int MinimumRpm {get{return 1000;}}
        public int MaximumRpm {get{return 4000;}}
        public int CurrentRpm {get{return 2000;}}
        public void SetTarget(int rpm){Target=rpm;}
        public void RestoreAutomatic(){Target=0;}
        public void Start(){}
        public FrameworkElement CreateSettings(){return null;}
        public FrameworkElement CreateCard(){return null;}
        public void Dispose(){}
    }
    static Detail fanWindow;
    static void TestFanStart(Host host)
    {
        var item=new PluginFile{Plugin=new TestFan()};
        host.Extensions.Add(item);
        // Keep this mock independent of pointer movements over the dashboard between timer ticks.
        host.Main.HideDetail();
        var flyout=fanWindow=new Detail(host,new Palette(false),Kind.Sensors);
        flyout.Show();
        flyout.UpdateLayout();var slider=All(flyout).OfType<Slider>().Single();
        var restore=All(flyout).OfType<Button>().Single(b=>(string)b.Content=="恢复自动");
        Require(!item.Manual&&restore.Visibility==Visibility.Collapsed,"mock fan starts automatic");
        slider.Value=2200;slider.Value=2350;
        Require(item.Manual&&restore.Visibility==Visibility.Visible,"mock fan slider reveals restore immediately");
    }
    static void TestFanFinish(Host host)
    {
        var ext=host.Extensions.Single();
        var fan=(TestFan)ext.Plugin;
        Require(fan.Target==2350,"mock fan latest RPM applied");
        Click(fanWindow,"恢复自动");
        Require(fan.Target==0&&!ext.Manual,"mock fan restore automatic");
        fanWindow.Close();fanWindow=null;ext.Stop();host.Extensions.Remove(ext);
    }
    static void CheckShortcuts(string dir)
    {
        var p=new Preferences(Path.Combine(dir,"shortcuts"));
        var results=new System.Collections.Generic.Dictionary<int,uint>();
        Action<int,uint,uint,string> collect=(id,mods,key,name)=>results.Add(id,mods*256+key);
        Host.Shortcuts(p,collect);Require(results.Count==0,"no default key registrations");
        foreach(string key in new[]{"fn","audioKeys","clipKeys","extraKeys"})p.Set(key,true);
        Host.Shortcuts(p,collect);
        Require(results.OrderBy(x=>x.Key).Select(x=>x.Value).SequenceEqual(
            new uint[]{6*256+86,112,113,121,122,123,3*256+40,3*256+38}),"shortcut mapping, without OS interception");
    }
    static bool Fits(CardLayout layout)
    {
        var cards=layout.Cards.Values.ToList();
        return cards.All(r=>r.Top>=0&&r.Left>=0&&r.Right<=CardLayout.Width)&&
            cards.Select((r,i)=>!cards.Skip(i+1).Any(r.IntersectsWith)).All(x=>x);
    }
    static void CheckBoard(string dir)
    {
        var path=Path.Combine(dir,"board.txt");
        var p=new Preferences(path);var origin=p.Board();
        var layout=origin.Place(Kind.Cpu,1,new Point(47,origin.Bottom+31),true);
        p.Store(layout);
        Require(p.Save()&&layout.Cards[Kind.Cpu].X==47&&layout.Cards[Kind.Cpu].Y==origin.Bottom+31&&
            layout.Cards[Kind.Ram]==origin.Cards[Kind.Ram],"drop on empty canvas with exact offset, stationary neighbor");
        p=new Preferences(path);
        Require(p.Board().Cards[Kind.Cpu]==layout.Cards[Kind.Cpu]&&p.Order.Where(p.Enabled).Last()==Kind.Cpu,"manual layout relaunch and reading order");
        p.ToggleCard(Kind.Cpu);p.ToggleCard(Kind.Cpu);
        Require(p.Board().Cards[Kind.Cpu]==layout.Cards[Kind.Cpu],"hidden card returns at saved position");
        p.Resize(Kind.Cpu,3);
        Require(p.Board().Cards[Kind.Cpu].Width==330&&Fits(p.Board()),"full row grows without overlap");
        p.Resize(Kind.Cpu,1);
        var b=p.Board().Place(Kind.Cpu,1,new Point(167,0),true);
        Require(b.Cards[Kind.Cpu].X==170&&b.Cards[Kind.Uptime].Y>=110&&Fits(b),"snap right and displace colliding row");
        var rand=new Random(123);
        for(int i=0;i<250;i++){
            Kind k=b.Cards.Keys.ElementAt(rand.Next(b.Cards.Count));
            b=b.Place(k,p.Size[(int)k],new Point(rand.Next(-10,225),rand.Next(0,760)),true);
            if(!Fits(b))throw new Exception("card collision "+i);
        }
        Require(Fits(b),"250 random layout placements with no overlap");
        Require(SettingsWindow.SizeAt(1,true,new Vector(800,0))==2&&
            SettingsWindow.SizeAt(1,true,new Vector(46,52))==3&&
            SettingsWindow.SizeAt(1,true,new Vector(0,120))==1&&
            SettingsWindow.SizeAt(2,true,new Vector(-65,65))==1&&
            SettingsWindow.SizeAt(2,true,new Vector(80,0))==2&&
            SettingsWindow.SizeAt(3,true,new Vector(0,-34))==2&&
            SettingsWindow.SizeAt(2,false,new Vector(0,100))==2,"orthogonal width and height thresholds");
        p.Pack();Require(!p.On("freeLayout")&&Fits(p.Board()),"pack manual layout");
        File.Delete(path);
    }
    static void CheckGrip(SettingsWindow w,Preferences p)
    {
        w.UpdateLayout();
        var prior=p.Order.ToArray();
        Require(w.CrossDrag(Kind.Wifi,false)&&!p.On("freeLayout"),"cancel sidebar to empty canvas");
        Require(w.CrossDrag(Kind.Wifi,true)&&Fits(p.Board()),"drop a hidden sidebar module onto the canvas");
        p.ToggleCard(Kind.Wifi);p.Order=prior.ToList();p.Pack();w.Select(0);
        Require(w.GripLines==3,"three line reorder grip");
        Require(w.ProbeEdit(Kind.Cpu,true,3,2,true)&&p.Size[0]==1,"tap on resize corner does nothing");
        Require(w.ProbeEdit(Kind.Cpu,true,23,15,true)&&p.Size[0]==1,"short diagonal drag does not resize");
        var cpu=p.Board().Cards[Kind.Cpu];var order=p.Order.ToArray();
        Require(w.ProbeEdit(Kind.Cpu,false,90,24,false)&&p.Board().Cards[Kind.Cpu]==cpu&&!p.On("freeLayout"),"escape cancels live preview drag");
        Require(w.ProbeEdit(Kind.Cpu,false,-40,24,true)&&!p.On("freeLayout"),"drop in margin cancels");
        Require(w.ProbeEdit(Kind.Cpu,false,42,25,true)&&p.On("freeLayout")&&p.Board().Cards[Kind.Cpu].X>30&&
            p.Board().Cards[Kind.Cpu].Y==cpu.Y+25&&Fits(p.Board()),"drag away from slots and save without resize");
        Require(new Preferences(prefsFile(p.Folder)).Board().Cards[Kind.Cpu]==p.Board().Cards[Kind.Cpu],"live drag saved to disk");
        Click(w,"自动排列");
        Require(!p.On("freeLayout"),"auto arrange command");
        p.Order=order.ToList();w.Select(0);
        Require(w.ProbeEdit(Kind.Cpu,true,86,0,true)&&p.Size[0]==2&&Cpu(w).ActualWidth>200,"right drag expands width only");
        Require(w.ProbeEdit(Kind.Cpu,true,0,35,false)&&p.Size[0]==2,"escape discards height preview");
        Require(w.ProbeEdit(Kind.Cpu,true,0,38,true)&&p.Size[0]==3,"down drag expands height");
        Require(w.ProbeEdit(Kind.Cpu,true,0,-32,true)&&p.Size[0]==2,"up drag reduces height");
        Require(w.ProbeEdit(Kind.Cpu,true,-67,0,true)&&p.Size[0]==1,"left drag shrinks width");
        Require(w.ProbeEdit(Kind.Cpu,true,54,0,true)&&p.Size[0]==2&&p.Order.SequenceEqual(order),"resize leaves order intact");
    }
    static void TestAllCardSizes(Host h)
    {
        var p=h.Pref;var main=h.Main;
        var sizes=(int[])p.Size.Clone();
        var slim=new Instrument(Kind.Power,new History{Last=new Sample{Battery=72}},new Palette(false),false,false);
        slim.Measure(new Size(130,70));slim.Arrange(new Rect(0,0,130,70));
        new RenderTargetBitmap(130,70,96,96,PixelFormats.Pbgra32).Render(slim);
        Require(slim.ActualWidth==130,"narrow battery card renders during scale change");
        foreach(int scale in new[]{50,125}){
            p.Set("scale",scale);
            foreach(int size in new[]{1,2,3}){
                foreach(var k in p.Order)p.Resize(k,size==3&&!p.Large(k)?2:size);
                main.Restyle();main.UpdateLayout();
                var items=All(main).OfType<Instrument>().ToList();
                Require(items.Count==12&&items.All(x=>x.ActualHeight>0&&x.ActualWidth>=110&&
                    (size==1?x.ActualWidth<180:x.ActualWidth>=240)),"all cards "+scale+"% size "+size);
            }
        }
        p.Size=sizes;p.Set("scale",100);main.Restyle();
    }
    static void SaveFlyout(string[] args,string name,params Window[] windows)
    {
        if(args.Length==0)return;
        var bounds=Rect.Empty;
        foreach(var win in windows){
            win.UpdateLayout();
            bounds.Union(new Rect(win.Left,win.Top,win.ActualWidth,win.ActualHeight));
        }
        var root=new DrawingVisual();
        using(var g=root.RenderOpen()){
            foreach(var win in windows){
                var target=new RenderTargetBitmap((int)Math.Ceiling(win.ActualWidth*3),(int)Math.Ceiling(win.ActualHeight*3),288,288,PixelFormats.Pbgra32);
                target.Render(win);
                g.DrawImage(target,new Rect(win.Left-bounds.Left,win.Top-bounds.Top,win.ActualWidth,win.ActualHeight));
            }
        }
        var shot=new RenderTargetBitmap((int)Math.Ceiling(bounds.Width*3),(int)Math.Ceiling(bounds.Height*3),288,288,PixelFormats.Pbgra32);
        shot.Render(root);
        var encoder=new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(shot));
        using(var f=File.Create(Path.Combine(args[0],name+".png")))encoder.Save(f);
    }
    static void CheckMenu(Host host)
    {
        var menu=host.Menu;
        Require(host.InMenu&&menu!=null&&menu.IsVisible,"right mouse-up opens tray flyout");
        menu.UpdateLayout();
        var items=All(menu).OfType<Button>().ToArray();
        Require(items.Length==5&&items.All(b=>b.ActualHeight>=34),"five menu targets at least 34 DIPs");
        Require(items.Select(b=>System.Windows.Automation.AutomationProperties.GetName(b)).SequenceEqual(
            new[]{"打开 MyStatus","悬浮球","剪贴板","设置","退出 MyStatus"}),"all tray commands accessible");
    }
    static void CheckBall(Host host)
    {
        var ball=host.Ball;var w=host.Work;
        Require(ball.IsVisible&&ball.AllowsTransparency&&ball.ActualWidth==ball.ActualHeight&&ball.Primary==Kind.Cpu,"compact round CPU widget");
        ball.Place(w.Right+500,w.Bottom+10,w);ball.Expand();
        Require(ball.Left+ball.Width<=w.Right+1&&ball.Top+ball.Height<=w.Bottom+1&&ball.Popup.Left<ball.Left
            &&ball.Popup.Top+ball.Popup.ActualHeight<=w.Bottom+1,"bottom-right opens inwards");
        Click(ball.Popup,"网络");Require(ball.Primary==Kind.Network&&ball.Popup==null,"pin download speed and collapse");
        var p=new Preferences(prefsFile(host.Pref.Folder));
        Require(p.Num("orbMetric",-1,0,11)==(int)Kind.Network,"pinned reading persists");
        ball.Place(w.Left-300,w.Top-300,w);ball.Expand();
        Require(ball.Left>=w.Left&&ball.Top>=w.Top&&ball.Popup.Left>=ball.Left+ball.Width,"top-left opens inwards");
        Click(ball.Popup,"CPU");
        host.Pref.Set("meterCpu",false);host.SyncMini(true);
        Require(ball.Primary==Kind.Network,"disabled primary falls back to another reading");
        host.Pref.Set("meterNetwork",false);host.SyncMini(true);
        Require(!ball.Primary.HasValue,"no selected readings keeps launcher");
        host.Pref.Set("meterCpu",true);host.Pref.Set("meterNetwork",true);
        host.SyncMini(true);
        ball.Locate();ball.Expand();
    }
    static Clip TextSample(string text)
    {
        var sample=new Clip{Text=text,App="Fixture"};
        sample.Formats["Text"]=Encoding.Unicode.GetBytes(text+"\0");return sample;
    }
    static void TestClips(Host h)
    {
        var p=h.Pref;var c=h.Clipboard;var v=h.Main;
        p.Set("keepClips",true);
        c.StartFixture(p);
        var table=TextSample("Month\tDays\nJanuary\t31");table.Pinned=true;table.Tag="片段";
        c.Remember(table);c.Remember(TextSample(table.Text));
        Require(c.Items.Count==1&&c.Items[0].Pinned&&c.Items[0].Tag=="片段","duplicate preserves pin and snippet");
        var rich=TextSample("Rich example");rich.Formats["RTF"]=Encoding.ASCII.GetBytes(@"{\rtf1 Rich example}");
        c.Remember(rich);
        Require(rich.Type=="富文本"&&rich.Payload(false).Count==2&&rich.Payload(true).Count==1
            &&Encoding.Unicode.GetString(rich.Payload(true)["Text"])==rich.Text+"\0","RTF and plain text payload");
        var html=TextSample("Sheet");html.Formats["HTML"]=Encoding.UTF8.GetBytes("<table><tr><td>Sheet</td></tr></table>");
        var link=TextSample("https://example.com");
        var file=new Clip();file.Formats["Files"]=new byte[]{1};
        Require(html.Type=="表格"&&file.Type=="文件"&&link.Type=="链接","HTML table, file and link classification");
        var img=new Clip();
        var frame=BitmapFrame.Create(BitmapSource.Create(2,2,96,96,PixelFormats.Bgra32,null,new byte[16],8));
        var png=new PngBitmapEncoder();png.Frames.Add(frame);
        using(var ms=new MemoryStream()){png.Save(ms);img.Formats["PNG"]=ms.ToArray();}
        Require(img.Type=="图片"&&img.Preview(120).PixelWidth==2&&img.Payload(true).Count==0,"PNG preview, no blank plain copy");
        c.Remember(img);c.Remember(TextSample("#4066F1"));c.Remember(link);
        Require(!c.StorageError&&File.Exists(Path.Combine(p.Folder,"clips.dpapi")),"temporary DPAPI archive written");
        using(var read=new Clips(v)){
            read.StartFixture(p);
            Require(read.Items.Count==5&&read.Items.Single(t=>t.Pinned).Text==table.Text&&read.Items.Any(t=>t.Image),"DPAPI archive reload");
        }
        v.Navigate(2);v.UpdateLayout();
        var search=All(v).OfType<TextBox>().Single();search.Text="rich";
        v.UpdateLayout();
        var row=All(v).OfType<Border>().Single(x=>x.ContextMenu!=null);
        Require(row.ContextMenu.Items.OfType<MenuItem>().Any(m=>(string)m.Header=="仅复制文本"),"clipboard search and plain copy menu");
        Click(v,"片段");v.UpdateLayout();
        Require(All(v).OfType<Border>().Count(x=>x.ContextMenu!=null)==1,"snippet filter");
        Click(v,"图片");v.UpdateLayout();
        Require(All(v).OfType<Border>().Count(x=>x.ContextMenu!=null)==1,"image filter");
        Click(v,"全部");
        var preview=new ClipPreview(v,new Palette(false),table);
        preview.Show();preview.UpdateLayout();
        Require(All(preview).OfType<Grid>().Any(g=>g.ColumnDefinitions.Count==2&&g.RowDefinitions.Count==2),"two-column table preview");
        preview.Close();
        for(int i=0;i<23;i++)c.Remember(TextSample("sample "+i));
        Require(c.Items.Count==20&&c.Items.Any(t=>t.Pinned),"limit retains pinned rows");
        c.ClearUnpinned();Require(c.Items.Count==1&&c.Items[0].Pinned,"clear only unpinned rows");
        c.Delete(c.Items[0]);Require(c.Items.Count==0,"delete entry");
        v.Navigate(0);c.SetEnabled(false);p.Set("keepClips",false);c.Configure(p);
        Require(!File.Exists(Path.Combine(p.Folder,"clips.dpapi"))&&!c.Enabled,"archive cleared on disable");
    }
    static void TestIsland(Host host)
    {
        string root=Path.Combine(host.Pref.Folder,"sessions");
        string folder=Path.Combine(root,DateTime.Now.ToString("yyyy/MM/dd",System.Globalization.CultureInfo.InvariantCulture));
        Directory.CreateDirectory(folder);
        try{
            File.WriteAllText(Path.Combine(folder,"rollout-main123.jsonl"),"{\"type\":\"session_meta\"}\n");
            File.WriteAllText(Path.Combine(folder,"rollout-sub123.jsonl"),"{\"type\":\"session_meta\",\"subagent\":{}}\n");
            string old=Path.Combine(folder,"rollout-old123.jsonl");
            File.WriteAllText(old,"{\"type\":\"session_meta\"}\n");File.SetLastWriteTimeUtc(old,DateTime.UtcNow.AddHours(-2));
            Func<bool,int> visible=hide=>Host.Discover(root,hide,30).Count(x=>x.StartsWith("Codex   ·   ",StringComparison.Ordinal));
            Require(visible(false)==2&&visible(true)==1,"CodeIsland age and child filtering with local fixtures");
        }finally{Directory.Delete(root,true);}
        var settings=host.Settings;
        settings.Select(-7);
        Click(settings,"启用 CodeIsland");
        var win=Application.Current.Windows.OfType<Island>().Single();
        Require(win.IsVisible,"CodeIsland visible");
        Click(win,"详细设置");
        var opts=Application.Current.Windows.OfType<IslandOptions>().Single();
        Click(opts,"10 分");Require(host.Pref.Num("recent",30,1,240)==10,"island detail options");
        Click(settings,"详细设置   ›");
        Require(Application.Current.Windows.OfType<IslandOptions>().Single()==opts,"both entries use same settings window");
        opts.Close();Click(settings,"停用 CodeIsland");
        Require(!Application.Current.Windows.OfType<Island>().Any(),"CodeIsland stopped");
    }
    static void CheckControls(Host h)
    {
        var s=h.Settings;var p=h.Pref;
        s.Select(-1);Click(s,"2 秒");Require(p.Period==2,"refresh interval");
        Click(s,"纯色");Require(h.Main.Material==0,"solid appearance");
        Click(s,"云母");Require(h.Main.Material==1,"mica appearance");
        Click(s,"亚克力");Require(h.Main.Material==2,"acrylic appearance");
        s.UpdateLayout();
        var fields=All(s).OfType<Slider>().ToDictionary(item=>(string)item.Tag);
        foreach(var k in new[]{"tint","cards","density","glow","depth","scale"})fields[k].Value=71;
        Click(s,"浅色");
        Require(!h.Main.Dark&&p.Tint==29&&p.Scale==.71&&new Preferences(prefsFile(p.Folder)).Num("glow",0,0,100)==71,"appearance sliders persist");
        Click(s,"恢复外观");
        Require(p.Tint==28&&p.Scale==1&&p.Theme==0,"restore appearance");
        Click(s,"启用 悬浮球");Require(h.Ball!=null&&h.Ball.IsVisible,"enable ball in sidebar");
        h.Ball.Expand();Click(h.Ball.Popup,"关闭悬浮球");Require(!p.Mini&&h.Ball==null,"close ball");
        s.UpdateLayout();
        Require(All(s).OfType<Button>().Any(b=>(string)b.ToolTip=="启用 悬浮球"),"ball sidebar synchronized");
        Require(p.Trio&&h.TrioActive,"default combined tray icon active");
        Click(s,"停用 三合一状态图标");
        Require(!p.Trio&&!h.TrioActive&&!new Preferences(prefsFile(p.Folder)).Trio,"static tray icon choice persisted");
        Click(s,"启用 三合一状态图标");
        Require(h.TrioActive&&new Preferences(prefsFile(p.Folder)).Trio,"combined tray icon restored");
        Require(!All(s).OfType<Button>().Any(b=>(string)b.ToolTip=="Mos"),"wheel control removed from sidebar");
        s.Select(-5);s.UpdateLayout();
        Require(!p.On("fn")&&!p.On("audioKeys")&&!p.On("clipKeys")&&!p.On("extraKeys")
            &&!All(s).OfType<Button>().Any(b=>((string)b.ToolTip??"").Contains("Alt + B")),"opt-in shortcuts only");
        s.Select((int)Kind.Network);
        Click(s,"5 分钟");Click(s,"查看详情");
        Require(h.Main.Flyout.Chart.Caption=="5 分钟","network detail history interval");
        h.Main.Dismiss();
        s.Select((int)Kind.Wifi);Click(s,"查看详情");
        Require(h.Main.Flyout!=null&&h.Main.Flyout.Key==Kind.Wifi&&!p.Enabled(Kind.Wifi),"hidden card detail without enabling");
        h.Main.Dismiss();
        var mac="[{\"tag_name\":\"mac\",\"assets\":[{\"name\":\"MyStatus.zip\"}]}]";
        var mixed=mac.TrimEnd(']')+",{\"tag_name\":\"win\",\"assets\":[{\"name\":\"MyStatus-x64.exe\"}]}]";
        Require(SettingsWindow.WindowsRelease(mac)==null&&SettingsWindow.WindowsRelease(mixed).tag_name=="win","update filtering with local release data");
    }
    static void CheckTrio(string[] args)
    {
        Require(Host.VolumeDots(0,false)==0&&Host.VolumeDots(double.NaN,false)==0&&Host.VolumeDots(100,true)==0
            &&Host.VolumeDots(40,false)==2&&Host.VolumeDots(41,false)==3&&Host.VolumeDots(100,false)==5,"volume thresholds and mute");
        using(var image=new System.Drawing.Bitmap(400,160))
        using(var g=System.Drawing.Graphics.FromImage(image)){
            g.Clear(System.Drawing.Color.FromArgb(245,247,250));
            g.FillRectangle(System.Drawing.Brushes.Black,0,80,400,80);
            foreach(int px in new[]{16,20,24,32,48}){
                int rendered=0;
                for(int i=0;i<2;i++){
                    int x=0;
                    foreach(int signal in new[]{-1,0,1,2,3}){
                        using(var icon=Host.TrioIcon(px,i==0,signal==-1?100:signal==0?17:signal==1?-1:67,signal==-1,signal,signal<0?5:signal))
                        {
                            if(icon.Width!=px||icon.Height!=px)throw new InvalidOperationException("wrong tray dimensions");
                            rendered++;
                            if(px==48)g.DrawIconUnstretched(icon,new System.Drawing.Rectangle(x+16,i*80+16,px,px));
                        }
                        x+=80;
                    }
                }
                Require(rendered==10,"GDI tray rendering in light and dark at "+px+"px");
            }
            if(args.Length>0)image.Save(Path.Combine(args[0],"v3trio.png"),System.Drawing.Imaging.ImageFormat.Png);
        }
    }
    static void CheckDevices(Host h)
    {
        var a=Audio.List();
        foreach(bool input in new[]{false,true}){
            bool mute;
            var volume=Audio.Level(input,out mute);
            if(a.Any(d=>d.Input==input))
                Require(a.Any(d=>d.Selected&&d.Input==input)&&volume>=0&&volume<=100,input?"read input endpoint":"read output endpoint");
            else Console.WriteLine("SKIP no audio endpoint for input="+input);
        }
        Require(h.Info.Screens.Count>0&&h.Info.Screens.All(d=>d.Screen.Bounds.Width>0),"live display enumeration");
        Require(DeviceAccess.Layouts().Count>0&&DeviceAccess.Language(DeviceAccess.Layout()).Length>0,"keyboard layout enumeration");
        Require(h.Info.Load.Length==Environment.ProcessorCount&&h.Info.Load.All(n=>double.IsNaN(n)||(n>=0&&n<=100)),"logical processor samples");
        Require(h.Info.Tasks.Any(x=>x.Ram>0),"live process activity");
        Console.WriteLine("Brightness-capable displays "+h.Info.Screens.Count(d=>d.Light>=0));
        Console.WriteLine("Audio endpoints "+a.Count+" processors "+h.Info.Load.Length+" displays "+h.Info.Screens.Count);
    }
}
