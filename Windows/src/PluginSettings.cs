using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Linq;
using System.Diagnostics;
using System.Collections.Generic;
using System.Net;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace MyStatus
{
    internal sealed partial class SettingsWindow
    {
        void DeviceSettings(Kind k,StackPanel g)
        {
            if(k==Kind.Sound){
                foreach(bool input in new[]{false,true}){
                    var devices=Audio.List().Where(d=>d.Input==input).ToArray();
                    if(devices.Length==0)continue;
                    var box=new ComboBox{ItemsSource=devices,SelectedItem=devices.FirstOrDefault(d=>d.Selected),MaxWidth=260,MinWidth=140};
                    box.SelectionChanged+=delegate{var item=box.SelectedItem as AudioDevice;
                        if(item!=null&&!Audio.Choose(item.Id)){DeviceAccess.Open("ms-settings:sound");Render();}};
                    Row(g,input?"输入设备":"输出设备",box);
                }
                var outputs=Audio.List().Where(d=>!d.Input).ToList();
                if(outputs.Count>0){
                    string target=p.Get("lidOutput","");
                    var combo=new ComboBox{ItemsSource=outputs,SelectedItem=outputs.FirstOrDefault(d=>d.Id==target),MaxWidth=255,MinWidth=120};
                    combo.SelectionChanged+=delegate{if(combo.SelectedItem is AudioDevice){p.Set("lidOutput",((AudioDevice)combo.SelectedItem).Id);h.Save();}};
                    Row(g,"合盖时的外接输出",combo);
                    Flag(g,"合盖后自动切换到选定输出","lidAudio");
                }
                Row(g,"按应用调节",Open("音量合成器","ms-settings:apps-volume"));
                Row(g,"音频输出",Open("系统设置","ms-settings:sound"));
            }
            if(k==Kind.Display){
                Flag(g,"无硬件亮度时允许软件调暗","dimmer");
                Flag(g,"快捷键优先控制外接屏","external");
                foreach(var d in h.Info.Screens)Row(g,d.Name,Label(d.Light<0?"无硬件亮度":(d.Internal?"WMI  ":"DDC/CI  ")+d.Light+"%",P.Sub));
                Row(g,"",Across(ActionButton("取消所有调暗",null,h.RemoveShades,true),Open("显示设置","ms-settings:display")));
            }
            if(k==Kind.Input)Row(g,"添加与移除输入法",Open("语言设置","ms-settings:regionlanguage"));
            if(k==Kind.Wifi||k==Kind.Bluetooth){
                bool wifi=k==Kind.Wifi;Row(g,"设备状态",Label(wifi?h.Info.Wifi:h.Info.Bt,P.Sub,12));
                Row(g,wifi?"管理已知网络":"管理配对",Open("系统设置",wifi?"ms-settings:network-wifi":"ms-settings:bluetooth"));
            }
        }
        void PowerSettings(StackPanel g)
        {
            Flag(g,"记录电量并校准 App 能耗","learning");
            if(p.On("learning")){
                Row(g,"校准方式",Choice(new[]{"简易","精准"},p.On("precise")?1:0,delegate(int i){p.Set("precise",i==1);h.Apply();}));
                Add(g,Small("每分钟在本机记录电量与活跃进程名，保留 14 天。每天根据连续放电记录拟合，初次校准可能需要一天。精准模式按应用单独拟合。"));
            }else Add(g,Small("开启后每分钟在本机保存电量、供电状态和活跃进程名。关闭后停止新增记录。"));
            var e=h.Learning;g=Group("电量记录");
            var data=e.Recent;
            if(data.Length>0){
                var graph=new System.Windows.Controls.Primitives.UniformGrid{Rows=1,Columns=data.Length,Height=78};
                foreach(var r in data)graph.Children.Add(new Border{Background=r.Ac?P.Mint:P.Blue,Margin=new Thickness(.4,0,.4,0),
                    Height=Math.Max(1,r.Percent*.75),VerticalAlignment=VerticalAlignment.Bottom,
                    ToolTip=r.Time.ToLocalTime().ToString("MM-dd HH:mm")+"   "+Display.Percent(r.Percent)+(r.Ac?"   电源":"   放电")});
                Add(g,graph);
            }
            Row(g,"分钟记录",Label(e.Count+" 条",P.Sub));
            Row(g,"有效放电区间",Label(e.Windows+" 段",P.Sub));
            Row(g,"校准进度",Label(e.Windows<3?"等待放电样本":("全局系数 "+e.Global.ToString("0.00")+"   ·   "+e.Factors+" 个应用"),P.Sub));
            if(e.StoreError)Add(g,Small("无法写入本地记录，请检查磁盘权限。"));
            Row(g,"",Across(ActionButton("刷新",null,delegate{Render();},true),ActionButton("清除记录",null,delegate{
                if(MessageBox.Show(this,"清空本机电量记录与校准系数？","MyStatus",MessageBoxButton.YesNo)==MessageBoxResult.Yes)
                {try{e.Clear();h.AppRates.Clear();Render();}catch{h.Notify("无法清除文件");}}})));
            Add(g,Small("应用耗电按 CPU 活动分摊，%/h 为估算值。系统未提供独立的应用功率。"));
        }
        void ToggleHistory()
        {
            var c=h.Clipboard;
            if(c.Enabled && c.Items.Count>0 && MessageBox.Show(this,"关闭将清空包括置顶在内的所有历史。继续吗？","MyStatus",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
            if(c.SetEnabled(!c.Enabled)){p.Set("history",c.Enabled);h.Apply();}else h.Notify("无法启动剪贴板监听。");
        }
        void Plugins()
        {
            var g=Group("");
            if(Page==-10)ManagePlugins(g);
            if(Page==-2){
                Row(g,"启用悬浮球",Toggle(p.Mini,delegate{p.Mini=!p.Mini;h.Apply();},"启用悬浮球"));
                Add(g,Small("悬停或右键展开读数，点击一项让它常驻球面。拖动可换位置，单击打开主面板，滚轮调节音量。"));
                g=Group("实时读数");
                foreach(var k in p.Order){
                    Kind key=k;
                    Row(g,Preferences.Names[(int)k],Toggle(p.Readout(k),delegate{p.Set("meter"+key,!p.Readout(key));p.Mini=true;h.Apply();},Preferences.Names[(int)k]));
                }
            }
            if(Page==-3){
                Flag(g,"显示组合状态图标","trio",true);
                Add(g,Small("外圈显示电量，接电时为绿色。中间显示 Wi-Fi 状态，底部五个圆点表示音量。关闭后恢复普通托盘图标。"));
            }
            if(Page==-4){
                var c=h.Clipboard;
                Row(g,"剪贴板历史",Toggle(c.Enabled,ToggleHistory,"剪贴板历史"));
                Flag(g,"Ctrl + Shift + V 打开历史","clipKeys");
                Row(g,"历史上限",Choice(new[]{"20","100","500","1000"},Array.IndexOf(new[]{20,100,500,1000},p.Num("limit",20,20,1000)),
                    delegate(int i){p.Set("limit",new[]{20,100,500,1000}[i]);h.Apply();}));
                Row(g,"加密保存在本机，重启后保留",Toggle(p.On("keepClips"),delegate{
                    if(p.On("keepClips")&&MessageBox.Show(this,"关闭后删除本地历史文件，本次运行的内存记录会保留。继续吗？","MyStatus",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
                    p.Set("keepClips",!p.On("keepClips"));h.Apply();},"加密保存"));
                Add(g,Small("仅从开启后开始记录。标记为私密或排除历史的内容会跳过。未做标记的敏感文本也可能被保存。关闭记录会清空本应用的历史。"));
                Row(g,"",Across(ActionButton("打开剪贴板",null,delegate{h.ShowPanel();h.Main.Navigate(2);},true),
                    ActionButton("清空未置顶",null,delegate{c.ClearUnpinned();Render();})));
            }
            if(Page==-5){
                Flag(g,"F1 / F2   调节鼠标所在屏幕亮度","fn");
                Flag(g,"Ctrl + Alt + ↑ / ↓   备用亮度键","extraKeys");
                Flag(g,"F10 / F11 / F12   静音和音量","audioKeys");
                Flag(g,"Ctrl + Shift + V   剪贴板","clipKeys");
                Add(g,Small("仅注册已开启的快捷键。开启后，其他应用可能无法使用这些组合键。"));
            }
            if(Page==-7){
                Flag(g,"显示 CodeIsland 顶部面板","island");
                Add(g,Small("在顶部浮窗显示本机正在运行的 Codex、Claude、Gemini 等编程工具。可选授权读取本机 Codex 会话变更。"));
                Add(g,ActionButton("详细设置   ›",null,delegate{h.ShowIslandOptions();},true,true,38));
                Flag(g,"隐藏子智能体线程","hideAgents",true);
                Row(g,"会话目录",Label(p.Get("sessionRoot","未选择")==""?"未选择":System.IO.Path.GetFileName(p.Get("sessionRoot","未选择")),P.Sub));
                Add(g,ActionButton("选择本机 Codex 会话目录",null,delegate{h.ChooseSessions();},true));
                if(p.Get("sessionRoot","")!="")Add(g,ActionButton("停止读取会话",null,delegate{p.Set("sessionRoot","");h.Apply();}));
            }
            if(Page==-9){
                Row(g,"MyStatus for Windows",Label("0.2.4   ·   预览版",P.Sub));
                var status=Small("仅检查 Windows 附件。内置模块随应用更新，不加载 Mac 插件。");
                Add(g,status);
                var check=ActionButton("检查 GitHub 更新",null,delegate{},true);
                check.Click+=async delegate{check.IsEnabled=false;status.Text="正在查询…";
                    try{using(var client=new WebClient()){
                        client.Headers.Add("User-Agent","MyStatus-Windows/0.2.4");
                        var json=await client.DownloadStringTaskAsync(new Uri("https://api.github.com/repos/rainydaylu/MyStatus/releases?per_page=20"));
                        var win=WindowsRelease(json);
                        status.Text=win==null?"没有找到 Windows 发布包。":"Windows 发布版本   "+win.tag_name;
                    }}catch(Exception){status.Text="无法访问 GitHub，请稍后重试。";}finally{check.IsEnabled=true;}};
                Add(g,check);Add(g,Open("打开发布页","https://github.com/rainydaylu/MyStatus/releases"));
            }
            if(h.KeyStatus!=""&&(Page==-4||Page==-5))Add(g,Small("组合键被占用，注册失败  "+h.KeyStatus));
        }
        internal static Release WindowsRelease(string json)
        {
            var entries=new JavaScriptSerializer{MaxJsonLength=8000000}.Deserialize<Release[]>(json);
            return entries.FirstOrDefault(x=>x.assets!=null&&x.assets.Any(a=>a.name!=null&&
                a.name.StartsWith("MyStatus",StringComparison.OrdinalIgnoreCase)&&
                (a.name.EndsWith(".exe",StringComparison.OrdinalIgnoreCase)||a.name.EndsWith(".msi",StringComparison.OrdinalIgnoreCase))));
        }
        public class Asset {public string name{get;set;}}
        public class Release {public string tag_name{get;set;} public Asset[] assets{get;set;}}
    }
}
