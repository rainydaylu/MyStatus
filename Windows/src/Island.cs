using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Forms=System.Windows.Forms;

namespace MyStatus
{
    internal sealed partial class Host
    {
        Island island;
        Glass islandOptions;
        DateTime islandPoll;
        bool scanning;
        internal void SyncIsland()
        {
            if(!Pref.On("island")){if(island!=null)island.Close();island=null;}
            else{
                if(island==null){island=new Island(this);island.Show();}
                island.Restyle();islandPoll=DateTime.MinValue;
            }
            UpdateIsland();
        }
        void CloseIsland(){if(island!=null)island.Close();if(islandOptions!=null)islandOptions.Close();}
        internal void ChooseSessions()
        {
            using(var picker=new Forms.FolderBrowserDialog{Description="选择 Windows 本机的 Codex sessions 目录。只检查最近会话的元数据，不读取对话正文。",ShowNewFolderButton=false})
            {
                if(picker.ShowDialog()!=Forms.DialogResult.OK)return;
                var dir=new DirectoryInfo(picker.SelectedPath);
                if(!dir.Name.Equals("sessions",StringComparison.OrdinalIgnoreCase)||dir.FullName.StartsWith(@"\\")||(dir.Attributes&FileAttributes.ReparsePoint)!=0)
                {Notify("请选择本机实际的 sessions 文件夹。");return;}
                Pref.Set("sessionRoot",dir.FullName);Apply();
            }
        }
        internal static List<string> Discover(string folder,bool hide,int minutes)
        {
            var result=new List<string>();
            foreach(string name in new[]{"codex","claude","gemini","opencode","cursor","windsurf"})
            {
                int count=0;
                foreach(var proc in Process.GetProcessesByName(name))using(proc)count++;
                if(count>0)result.Add(name+"   ·   运行中");
            }
            if(folder.Length<1||!Directory.Exists(folder))return result;
            var files=new List<FileInfo>();
            var dir=new DirectoryInfo(folder);
            for(int i=0;i<2;i++)
            {
                string suffix=DateTime.Now.AddDays(-i).ToString("yyyy/MM/dd",System.Globalization.CultureInfo.InvariantCulture);
                var sub=dir;
                foreach(var part in suffix.Split('/')){
                    sub=new DirectoryInfo(System.IO.Path.Combine(sub.FullName,part));
                    if(!sub.Exists||(sub.Attributes&FileAttributes.ReparsePoint)!=0){sub=null;break;}
                }
                if(sub!=null)files.AddRange(sub.EnumerateFiles("rollout-*.jsonl").Take(512));
            }
            foreach(var f in files.Where(x=>(DateTime.UtcNow-x.LastWriteTimeUtc).TotalMinutes<=minutes).OrderByDescending(x=>x.LastWriteTimeUtc).Take(16))
            {
                if((f.Attributes&FileAttributes.ReparsePoint)!=0)continue;
                if(hide)try{
                    using(var stream=new FileStream(f.FullName,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
                    using(var reader=new StreamReader(stream)){
                        var line=new System.Text.StringBuilder();
                        for(int i=0;i<32768;i++){int n=reader.Read();if(n<0||n==10)break;line.Append((char)n);}
                        var meta=line.ToString();
                        if(!meta.Contains("session_meta")||meta.Contains("\"subagent\"")||meta.Contains("\"parent_thread_id\""))continue;
                    }
                }catch(Exception){continue;}
                result.Add("Codex   ·   "+f.Name.Substring(Math.Max(0,f.Name.Length-12),6)+"   "+f.LastWriteTime.ToString("HH:mm"));
            }
            return result;
        }
        async void UpdateIsland()
        {
            if(scanning||island==null||(DateTime.UtcNow-islandPoll).TotalSeconds<5)return;
            scanning=true;islandPoll=DateTime.UtcNow;
            try{
                bool hide=Pref.On("hideAgents",true);int minutes=Pref.Num("recent",30,1,240);
                string folder=Pref.Get("sessionRoot","");
                var rows=await Task.Run(()=>Discover(folder,hide,minutes));
                if(!disposed&&island!=null&&Pref.Get("sessionRoot","")==folder)island.Refresh(rows);
            }catch(Exception){if(!disposed&&island!=null)island.Refresh(new List<string>());}finally{scanning=false;}
        }
        internal void ShowIslandOptions()
        {
            if(islandOptions==null){islandOptions=new IslandOptions(this);islandOptions.Closed+=delegate{islandOptions=null;};}
            islandOptions.Raise();
        }
    }
    internal sealed class IslandOptions:Glass
    {
        readonly Host h;
        internal IslandOptions(Host host):base(new Palette(host.Pref.Dark),35,414)
        {h=host;Title="MyStatus · CodeIsland 详细设置";WindowStartupLocation=WindowStartupLocation.CenterScreen;Refresh();}
        void Refresh()
        {
            var s=new StackPanel{Margin=new Thickness(18)};var p=h.Pref;
            s.Children.Add(Pair(Label("CodeIsland   ·   详细设置",P.Ink,17,true),Glyph("\uE711","关闭",Close)));
            foreach(var key in new[]{"island","hideAgents","hideIdle","centerIsland"}){
                string name=key=="island"?"启用顶部面板":key=="hideAgents"?"隐藏子智能体线程":key=="hideIdle"?"空闲时隐藏":"顶部居中";
                bool flag=p.On(key,key=="hideAgents"||key=="centerIsland");
                var row=Pair(Label(name,P.Ink),Toggle(flag,delegate{p.Set(key,!flag);h.Apply();Refresh();},name));row.Margin=new Thickness(0,10,0,0);s.Children.Add(row);
            }
            var periods=new[]{10,30,60,120};
            var range=Pair(Label("最近会话",P.Ink),Choice(new[]{"10 分","30 分","1 小时","2 小时"},
                Array.IndexOf(periods,p.Num("recent",30,1,240)),delegate(int i){p.Set("recent",periods[i]);h.Apply();Refresh();}));
            range.Margin=new Thickness(0,10,0,13);s.Children.Add(range);
            s.Children.Add(ActionButton("选择 Codex 会话目录",null,h.ChooseSessions,true));Content=s;
        }
    }
    internal sealed class Island:Glass
    {
        readonly Host host;
        bool expanded;
        List<string> rows=new List<string>();
        internal Island(Host owner):base(new Palette(true),82,268)
        {
            host=owner;Title="MyStatus · CodeIsland";ShowActivated=false;
            MouseEnter+=delegate{expanded=true;Render();};MouseLeave+=delegate{expanded=false;Render();};
            Restyle();
        }
        internal void Restyle(){
            Top=host.Work.Top+7;Left=host.Pref.On("centerIsland",true)?host.Work.Left+(host.Work.Width-Width)/2:host.Work.Left+20;
            Refresh(rows);
        }
        internal void Refresh(List<string> items)
        {
            rows=items;
            if(host.Pref.On("hideIdle")&&rows.Count==0){Hide();return;}
            if(!IsVisible)Show();Render();
        }
        void Render()
        {
            var root=new StackPanel{Margin=new Thickness(11,3,6,3)};
            var label=Label(rows.Count==0?"CodeIsland    ·    等待会话":rows[0],P.Ink,12,true);
            label.MouseLeftButtonDown+=delegate{expanded=!expanded;Render();};
            root.Children.Add(Pair(label,Glyph("\uE713","详细设置",host.ShowIslandOptions)));
            if(expanded)foreach(string text in rows.Skip(1).Take(7)){
                var t=Label(text,P.Sub,12);t.Margin=new Thickness(0,6,0,6);root.Children.Add(t);}
            Content=root;
        }
    }
}
