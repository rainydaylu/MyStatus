using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

namespace MyStatus
{
    internal partial class Glass
    {
        protected TextBlock Small(string s)
        {
            var t=Label(s,P.Sub,12);t.LineHeight=19;t.TextWrapping=TextWrapping.Wrap;t.TextTrimming=TextTrimming.None;
            return t;
        }
        protected Button Toggle(bool yes,Action click,string hint,bool compact=false)
        {
            double diameter=compact?13:16;
            var knob=new Border{Width=diameter,Height=diameter,Background=Brushes.White,CornerRadius=new CornerRadius(8),
                HorizontalAlignment=yes?HorizontalAlignment.Right:HorizontalAlignment.Left};
            var track=new Border{Width=compact?31:37,Height=diameter+5,CornerRadius=new CornerRadius(11),Padding=new Thickness(2.5),
                Background=yes?P.Blue:Palette.Solid(P.Dark?0x66717C:0xA6ADB9),Child=knob};
            var btn=ActionButton(track,hint,click,false,false,29);btn.Padding=new Thickness(2);
            System.Windows.Automation.AutomationProperties.SetItemStatus(btn,yes?"On":"Off");
            return btn;
        }
        protected Slider Bar(double n,int min,int max,double width,Action<int> update)
        {
            var slider=new Slider{Minimum=min,Maximum=max,Width=width,Value=n,IsMoveToPointEnabled=true,VerticalAlignment=VerticalAlignment.Center};
            StyleSlider(slider);slider.ValueChanged+=delegate{update((int)Math.Round(slider.Value));};return slider;
        }
        protected FrameworkElement Choice(string[] labels,int selected,Action<int> choose)
        {
            var row=Across();int index=0;
            foreach(string title in labels)
            {
                int i=index++;
                var btn=ActionButton(title,null,delegate{choose(i);},selected==i,false,28);
                btn.Margin=new Thickness(1,0,1,0);btn.FontSize=12;row.Children.Add(btn);
            }
            var group=Surface(row,10,2);group.Background=P.Track;group.BorderThickness=new Thickness(0);return group;
        }
    }

    internal sealed partial class Host
    {
        internal SettingsWindow Settings;
        internal void OpenSettings(int page)
        {
            Main.Dismiss();
            if(Settings==null){Settings=new SettingsWindow(this);Settings.Closed+=delegate{Settings=null;};}
            if(Settings.WindowState==WindowState.Minimized)Settings.WindowState=WindowState.Normal;
            Settings.Select(page); Settings.Raise();
        }
        internal void Apply()
        {
            Save(); Speed(); Main.Restyle(); UpdateTools();
            if(Settings!=null)Settings.Render();
        }
    }

    internal sealed partial class SettingsWindow:Glass
    {
        readonly Host h;
        readonly Preferences p;
        internal int Page=-1;
        internal bool Editor;
        StackPanel detail,sidebar;
        Canvas preview;
        ScrollViewer leftScroll,rightScroll,previewScroll;
        string query="";
        readonly List<Instrument> miniatures=new List<Instrument>();
        static readonly Dictionary<int,string> titles=new Dictionary<int,string>{
            {-10,"第三方插件"},{-1,"偏好设置"},{-2,"悬浮球"},{-3,"三合一状态图标"},{-4,"剪贴板"},{-5,"键盘快捷键"},
            {-7,"CodeIsland"},{-9,"版本与更新"}};
        internal SettingsWindow(Host host):base(new Palette(host.Pref.Dark),18,830)
        {
            h=host;p=h.Pref;Title="MyStatus 设置";Topmost=false;ShowInTaskbar=true;WindowStyle=WindowStyle.SingleBorderWindow;
            ResizeMode=ResizeMode.CanResize;SizeToContent=SizeToContent.Manual;
            Width=Math.Min(890,h.Work.Width-30);Height=Math.Min(710,h.Work.Height-36);
            MinHeight=Math.Min(485,Height);MinWidth=Math.Min(774,Width);
            WindowStartupLocation=WindowStartupLocation.CenterScreen;
            Icon=Imaging.CreateBitmapSourceFromHIcon(h.Logo.Handle,Int32Rect.Empty,System.Windows.Media.Imaging.BitmapSizeOptions.FromEmptyOptions());
            PreviewKeyDown+=delegate(object o,KeyEventArgs e){
                if(e.Key!=Key.Escape)return;
                e.Handled=true;
                if(editing!=null)EndEdit(false);else if(reorder!=null)EndReorder(false);else Close();
            };
            Deactivated+=delegate{EndEdit(false);EndReorder(false);};
            Closing+=delegate{EndEdit(false,false);EndReorder(false);};
            Closed+=delegate{h.Save();};
        }
        internal void Select(int id)
        {
            Page=id;
            if(Editor&&Width<1080&&id<0)Editor=false;
            query="";Render(true);
        }
        static ScrollViewer Scroll(StackPanel content)
        {
            return new ScrollViewer{Content=content,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,PanningMode=PanningMode.VerticalOnly};
        }
        void Stretch(Button b)
        {
            b.HorizontalContentAlignment=HorizontalAlignment.Left;
            var factory=new FrameworkElementFactory(typeof(Border));
            factory.SetValue(Border.CornerRadiusProperty,new CornerRadius(8));
            factory.SetValue(Border.BackgroundProperty,new TemplateBindingExtension(Control.BackgroundProperty));
            factory.SetValue(Border.PaddingProperty,new Thickness(10,0,9,0));
            var presenter=new FrameworkElementFactory(typeof(ContentPresenter));
            presenter.SetValue(VerticalAlignmentProperty,VerticalAlignment.Center);factory.AppendChild(presenter);
            b.Template=new ControlTemplate(typeof(Button)){VisualTree=factory};
        }
        void ToggleCard(Kind k)
        {
            if(!p.ToggleCard(k)){h.Notify("至少保留一个栏目");return;}
            LayoutChanged();
        }
        void LayoutChanged()
        {
            h.Save();h.Main.Refresh();h.SyncMini(true);
            if(p.Enabled(Kind.Display)&&h.Info.Screens.Count==0)h.ScanScreens();
            Render();
        }
        void Nav(int id,string icon)
        {
            string title=Lang.T(id<0?titles[id]:Preferences.Names[id]);bool active=Page==id;
            var symbol=Label(icon,active?P.Blue:P.Sub,15);symbol.FontFamily=Symbols;symbol.Width=25;
            var label=Label(title,active?P.Blue:P.Ink,13,active);
            var el=new DockPanel();el.Children.Add(symbol);el.Children.Add(label);
            var b=ActionButton(el,title,delegate{Select(id);},false,false,34);Stretch(b);
            var controls=Across();
            bool on=false;Action toggle=null;Button grip=null;
            if(id>=0){
                grip=SidebarGrip((Kind)id,title);
                controls.Children.Add(grip);
                on=p.Enabled((Kind)id);toggle=delegate{ToggleCard((Kind)id);};
            }else if(id==-2){
                on=p.Mini;toggle=h.ToggleMini;
            }else if(id==-4){
                on=h.Clipboard.Enabled;toggle=ToggleHistory;
            }else if(id==-3||id==-7){
                string key=id==-3?"trio":"island";
                on=id==-3?p.Trio:p.On(key);toggle=delegate{p.Set(key,!on);h.Apply();};
            }
            if(toggle!=null){
                var sw=Toggle(on,toggle,Lang.T(on?"停用":"启用")+" "+title,true);
                sw.Margin=new Thickness(8,0,6,0);controls.Children.Add(sw);
            }
            var row=new Border{Child=Pair(b,controls),Tag=title,Margin=new Thickness(0,1,0,1),
                Background=active?P.Active:Brushes.Transparent,CornerRadius=new CornerRadius(9)};
            if(id>=0)RegisterSidebarRow((Kind)id,row,b,grip);
            sidebar.Children.Add(row);
        }
        void Category(string s)
        {
            var heading=Label(Lang.T(s),P.Sub,11,true);
            FrameworkElement row=heading;
            if(s=="栏目"){
                var sort=Label(Lang.T("排序"),P.Sub,11,true);sort.TextAlignment=TextAlignment.Center;sort.Width=38;
                var show=Label(Lang.T("显示"),P.Sub,11,true);show.TextAlignment=TextAlignment.Center;show.Width=49;
                row=Pair(heading,Across(sort,show));
            }
            row.Margin=new Thickness(10,15,0,5);sidebar.Children.Add(row);
        }
        internal void Render(bool reset=false)
        {
            EndEdit(false,false);EndReorder(false);sidebarRows.Clear();sidebarGrips.Clear();
            var lo=leftScroll==null?0:leftScroll.VerticalOffset;var ro=reset||rightScroll==null?0:rightScroll.VerticalOffset;
            var po=previewScroll==null?0:previewScroll.VerticalOffset;
            previewScroll=null;preview=null;previewTargets.Clear();tileLayers.Clear();
            P=new Palette(p.Dark);SetGlass(P,18);miniatures.Clear();
            var grid=new DockPanel{Background=Palette.Solid(P.Dark?0x181F2E:0xF3F8FF,123)};
            var nav=new DockPanel{Width=264,Margin=new Thickness(9,0,0,10)};
            var brand=new StackPanel();
            brand.Children.Add(Label("MyStatus   0.2.4",P.Ink,15,true));brand.Children.Add(Label(Lang.T("你的桌面控制中心"),P.Sub,11));
            var heading=Across(new Image {Width=34,Height=34,Source=Icon,Margin=new Thickness(0,0,10,0)},brand);
            heading.Margin=new Thickness(9,16,0,12);DockPanel.SetDock(heading,Dock.Top);nav.Children.Add(heading);
            var q=new TextBox{Foreground=P.Ink,Background=Brushes.Transparent,CaretBrush=P.Blue,BorderThickness=new Thickness(0),
                Text=query,ToolTip="搜索栏目或插件",FontSize=13,VerticalContentAlignment=VerticalAlignment.Center};
            var lens=Label("\uE721",P.Sub,13);lens.FontFamily=Symbols;lens.Margin=new Thickness(3,0,7,0);
            var search=new DockPanel();search.Children.Add(lens);
            var clear=Glyph("\uE711","清除搜索",delegate{q.Clear();q.Focus();});clear.Width=22;clear.Height=20;clear.FontSize=10;
            DockPanel.SetDock(clear,Dock.Right);search.Children.Add(clear);
            var hint=Label("搜索栏目或插件",P.Sub,12);hint.IsHitTestVisible=false;
            var field=new Grid();field.Children.Add(hint);field.Children.Add(q);search.Children.Add(field);
            var finder=Surface(search,10,5);finder.Margin=new Thickness(2,0,11,9);DockPanel.SetDock(finder,Dock.Top);nav.Children.Add(finder);
            sidebar=new StackPanel{Margin=new Thickness(0,0,8,10)};
            Nav(-1,"\uE713");Category("栏目");
            foreach(var k in p.Order) Nav((int)k,Preferences.Icons[(int)k]);
            Category("任务栏");Nav(-2,"\uEA3A");Nav(-3,"\uE91B");
            Category("插件");Nav(-4,"\uE77F");Nav(-5,"\uE765");Nav(-7,"\uE756");Nav(-10,"\uE74C");Nav(-9,"\uE895");
            Action applyQuery=delegate{
                query=q.Text.Trim();bool empty=query.Length==0;
                hint.Visibility=empty?Visibility.Visible:Visibility.Hidden;clear.Visibility=empty?Visibility.Collapsed:Visibility.Visible;
                foreach(FrameworkElement element in sidebar.Children){
                    if(element==marker)continue;
                    var name=element.Tag as string;
                    element.Visibility=empty||(name!=null&&name.IndexOf(query,StringComparison.CurrentCultureIgnoreCase)>=0)?Visibility.Visible:Visibility.Collapsed;
                }
            };
            q.TextChanged+=delegate{EndReorder(false);applyQuery();leftScroll.ScrollToTop();};applyQuery();
            leftScroll=Scroll(sidebar);nav.Children.Add(SidebarViewport());DockPanel.SetDock(nav,Dock.Left);grid.Children.Add(nav);
            var pane=new DockPanel{Background=Palette.Solid(P.Dark?0x171C25:0xF9FAFC,244)};
            var head=Pair(Label(Lang.T(Page<0?titles[Page]:Preferences.Names[Page]),P.Ink,21,true),
              ActionButton(Editor?"排序   ‹":"排序   ›","排序",ToggleEditor,Editor,true));
            head.Margin=new Thickness(22,16,22,12);DockPanel.SetDock(head,Dock.Top);pane.Children.Add(head);
            detail=new StackPanel{Margin=new Thickness(21,0,21,21)};
            if(Page==-1) General();
            else if(Page>=0) Section((Kind)Page);
            else Plugins();
            rightScroll=Scroll(detail);
            if(Editor){
                var edit=BuildPreview();DockPanel.SetDock(edit,Dock.Right);grid.Children.Add(edit);
                if(Width<1080){grid.Children.Remove(edit);pane.Children.Add(edit);}else pane.Children.Add(rightScroll);
            }else pane.Children.Add(rightScroll);
            grid.Children.Add(pane);Content=grid;
            leftScroll.ScrollToVerticalOffset(lo);rightScroll.ScrollToVerticalOffset(ro);if(previewScroll!=null)previewScroll.ScrollToVerticalOffset(po);
        }
        internal void ToggleEditor()
        {
            Editor=!Editor;
            if(WindowState==WindowState.Normal)
            {
                Width=Math.Min(h.Work.Width-32,Editor?1190:890);
                Left=Math.Max(h.Work.Left+12,h.Work.Left+(h.Work.Width-Width)/2);
            }
            Render();
        }
        internal void Tick(){foreach(var item in miniatures)item.InvalidateVisual();}
        void Shift(int id,int step)
        {
            int dst=p.Order.IndexOf((Kind)id)+step;if(dst<0||dst>=p.Order.Count)return;
            p.Move((Kind)id,p.Order[dst]);LayoutChanged();
        }
        Border CardPreview(Kind k)
        {
            var face=new Instrument(k,h.Data,P,p.Small(k),false,p.Size[(int)k]==3);
            miniatures.Add(face);
            var box=Surface(face,14,12);
            box.Height=face.Height;face.Height=double.NaN;
            return box;
        }
        FrameworkElement SizePicker(Kind k)
        {
            int n=(int)k;
            return Choice(p.Large(k)?new[]{"小","中","大"}:new[]{"小","中"},p.Size[n]-1,
                delegate(int i){p.Resize(k,i+1);Page=n;LayoutChanged();});
        }
        internal StackPanel Group(string title)
        {
            if(title!=""){var t=Label(Lang.T(title),P.Ink,13,true);t.Margin=new Thickness(2,13,0,8);detail.Children.Add(t);}
            var stack=new StackPanel();var box=Surface(stack,13,0);box.Padding=new Thickness(13,3,13,3);
            box.Margin=new Thickness(0,0,0,4);box.BorderBrush=P.Track;detail.Children.Add(box);return stack;
        }
        void Add(StackPanel g,FrameworkElement item)
        {
            if(g.Children.Count>0)g.Children.Add(new Border{Height=1,Background=P.Track});
            item.Margin=new Thickness(1,8,1,8);g.Children.Add(item);
        }
        void Row(StackPanel g,string label,UIElement control)
        {
            var title=Label(Lang.T(label),P.Ink,13);title.Margin=new Thickness(0,0,8,0);title.TextWrapping=TextWrapping.Wrap;
            Add(g,Pair(title,control));
        }
        void Flag(StackPanel g,string label,string key,bool fallback=false)
        {
            var on=p.On(key,fallback);Row(g,label,Toggle(on,delegate{p.Set(key,!on);h.Apply();},label));
        }
        void MeterRow(StackPanel g,string title,string key,int initial,int min,int max,string unit)
        {
            int val=p.Num(key,initial,min,max);
            var amount=Label(val+unit,P.Sub,12);amount.Width=58;amount.TextAlignment=TextAlignment.Right;
            var bar=Bar(val,min,max,Math.Min(188,Math.Max(114,Width-640)),delegate(int v){
                amount.Text=v+unit;p.Set(key,v);
                if(key=="tint")p.Tint=100-v;
            });
            bar.Tag=key;
            Action commit=delegate{h.Save();h.Main.Restyle();};
            bar.PreviewMouseUp+=delegate{commit();};bar.KeyUp+=delegate{commit();};bar.LostKeyboardFocus+=delegate{commit();};
            Row(g,title,Across(bar,amount));
        }
        void General()
        {
            var g=Group("通用");
            Row(g,"登录时启动",Toggle(Startup.Enabled,delegate{try{Startup.Set(!Startup.Enabled);}catch(Exception){h.Notify("无法更改登录启动项");}Render();},"登录时启动"));
            Row(g,"刷新间隔",Choice(new[]{"1 秒","2 秒","5 秒"},p.Period==1?0:p.Period==2?1:2,delegate(int i){p.Set("period",new[]{1,2,5}[i]);h.Apply();}));
            Row(g,"主面板显示开机时间",Toggle(p.Enabled(Kind.Uptime),delegate{ToggleCard(Kind.Uptime);},"主面板显示开机时间"));
            var language=new ComboBox{MinWidth=148,ItemsSource=Lang.Names,SelectedIndex=Lang.Index};
            language.SelectionChanged+=delegate{if(language.SelectedIndex<0)return;Lang.Index=language.SelectedIndex;p.Set("lang",Lang.Index);h.Apply();};
            Row(g,"界面语言",language);
            g=Group("界面");
            MeterRow(g,"紧凑程度","density",100,50,100,"%");MeterRow(g,"窗口大小","scale",100,50,125,"%");
            Row(g,"外观",Choice(new[]{"系统","浅色","深色"},p.Theme,delegate(int n){p.Theme=n;h.Apply();}));
            g=Group("玻璃效果");
            MeterRow(g,"卡片透明度","cards",40,0,100,"%");
            MeterRow(g,"背景透明度","tint",100-p.Tint,0,100,"%");
            MeterRow(g,"背景深度","depth",15,0,100,"%");
            Row(g,"背景材质",Choice(new[]{"纯色","云母","亚克力"},p.Num("blur",2,0,2),delegate(int i){p.Set("blur",i);h.Apply();}));
            MeterRow(g,"鼠标光晕","glow",20,0,100,"%");
            Row(g,"",Across(ActionButton("预览面板",null,h.ShowPanel,true),ActionButton("恢复外观",null,delegate{
                foreach(var k in new[]{"glow","scale","density","depth","cards","blur","tint"})p.Set(k,"");
                p.Tint=28;p.Theme=0;h.Apply();})));
            g=Group("权限");
            Row(g,"蓝牙与无线设备",Open("隐私设置","ms-settings:privacy"));
            Row(g,"定位服务",Open("访问权限","ms-settings:privacy-location"));
            Row(g,"剪贴板",ActionButton(h.Clipboard.Enabled?"正在记录":"未开启",null,delegate{Select(-4);},true));
            Row(g,"MyStatus  0.2.4",ActionButton("退出 MyStatus",null,h.Exit,false,true));
        }
        Button Open(string name,string uri){return ActionButton(name,null,delegate{DeviceAccess.Open(uri);},true);}
        void Section(Kind k)
        {
            int n=(int)k;
            var g=Group("显示");
            Row(g,"在主面板显示",Toggle(p.Enabled(k),delegate{ToggleCard(k);},"在主面板显示"));
            Row(g,"卡片大小",SizePicker(k));
            if(!Editor&&p.Enabled(k)){
                var previewBox=CardPreview(k);
                previewBox.Width=p.Small(k)?164:338;
                previewBox.HorizontalAlignment=HorizontalAlignment.Right;
                previewBox.BorderBrush=P.Track;
                Row(g,"实时预览",previewBox);
            }
            Row(g,"在悬浮球显示",Toggle(p.Readout(k),delegate{p.Set("meter"+k,!p.Readout(k));p.Mini=true;h.Apply();},"在悬浮球显示"));
            Row(g,"栏目位置",Across(Glyph("\uE70E","上移",delegate{Shift(n,-1);}),Glyph("\uE70D","下移",delegate{Shift(n,1);})));
            g=Group("选项");
            if(k==Kind.Power)PowerSettings(g);
            else if(k==Kind.Sound||k==Kind.Wifi||k==Kind.Bluetooth||k==Kind.Input||k==Kind.Display) DeviceSettings(k,g);
            else
            {
                if(k==Kind.Cpu||k==Kind.Ram)Flag(g,"详情中显示占用最高的应用","apps"+k,true);
                if(k==Kind.Network||k==Kind.Disk||k==Kind.Cpu||k==Kind.Ram)
                    Row(g,"历史范围",Choice(new[]{"1 分钟","5 分钟","1 小时","5 小时"},p.Num("range"+k,0,0,3),delegate(int i){p.Set("range"+k,i);h.Apply();}));
                if(k==Kind.Sensors)Add(g,Small("读取系统 ACPI 温度、风扇和兼容监控服务提供的传感器。没有可写控制器时只显示读数。"));
                if(k==Kind.Uptime)Add(g,Small("已运行 "+Display.Uptime()+"    ·    "+Extra.Boot.ToString("MM 月 dd 日 HH:mm")+" 启动"));
            }
            Row(g,"",ActionButton("查看详情",null,delegate{h.ShowPanel();h.Main.OpenDetail(k);},true));
        }
    }

    internal static class Startup
    {
        const string Path=@"Software\Microsoft\Windows\CurrentVersion\Run";
        internal static bool Enabled {get{try{using(var k=Registry.CurrentUser.OpenSubKey(Path))return k!=null&&k.GetValue("MyStatus")!=null;}catch{return false;}}}
        internal static void Set(bool enable)
        {
            using(var k=Registry.CurrentUser.CreateSubKey(Path))
            {
                if(enable)k.SetValue("MyStatus","\""+System.Reflection.Assembly.GetExecutingAssembly().Location+"\" --tray");
                else k.DeleteValue("MyStatus",false);
            }
        }
    }
}
