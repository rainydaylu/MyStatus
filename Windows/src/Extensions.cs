using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Security.Cryptography;
using System.Collections.Generic;

namespace MyStatus
{
    // Windows extension ABI. Only explicitly trusted .NET Framework assemblies can run.
    public interface IWindowsPlugin:IDisposable
    {
        string Name {get;}
        void Start();
        FrameworkElement CreateCard();
        FrameworkElement CreateSettings();
    }
    public interface IFanController
    {
        string Name{get;}
        int MinimumRpm{get;}
        int MaximumRpm{get;}
        int CurrentRpm{get;}
        void SetTarget(int rpm);
        void RestoreAutomatic();
    }
    internal sealed class PluginFile
    {
        internal string File,Hash,Error;
        internal IWindowsPlugin Plugin;
        internal bool Manual;
        internal string Name {get{return Path.GetFileNameWithoutExtension(File);}}
        internal string Key{get{return "extension."+Hash;}}
        internal static string Digest(byte[] bytes)
        {
            using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","");
        }
        internal bool Start()
        {
            if(Plugin!=null)return true;
            try{
                byte[] data=System.IO.File.ReadAllBytes(File);if(Digest(data)!=Hash)throw new Exception("插件已更改，请重新扫描并确认。");
                var t=Assembly.Load(data).GetExportedTypes().First(x=>typeof(IWindowsPlugin).IsAssignableFrom(x)&&!x.IsAbstract);
                Plugin=(IWindowsPlugin)Activator.CreateInstance(t);Plugin.Start();Error=null;return true;
            }catch(Exception ex){Error=ex.Message;Stop();return false;}
        }
        internal void Stop(){
            if(Plugin==null)return;
            try{if(Manual&&Plugin is IFanController)((IFanController)Plugin).RestoreAutomatic();Manual=false;}catch(Exception){Error="请在厂商工具中恢复系统风扇控制。";}
            try{Plugin.Dispose();}catch(Exception){}
            Plugin=null;
        }
    }
    internal sealed partial class Host
    {
        internal readonly List<PluginFile> Extensions=new List<PluginFile>();
        internal string PluginFolder{get{return System.IO.Path.Combine(Pref.Folder,"Plugins");}}
        internal void DiscoverPlugins()
        {
            if(!Directory.Exists(PluginFolder)){
                foreach(var old in Extensions)old.Stop();
                Extensions.Clear();return;
            }
            try{
                var found=new List<PluginFile>();
                foreach(string f in Directory.EnumerateFiles(PluginFolder,"*.dll").Take(48)){
                    try{
                        var file=new FileInfo(f);
                        if((file.Attributes&FileAttributes.ReparsePoint)!=0||file.Length>16*1024*1024)continue;
                        string digest=PluginFile.Digest(File.ReadAllBytes(f));
                        if(found.Any(x=>x.Hash==digest))continue;
                        var item=Extensions.FirstOrDefault(x=>x.Hash==digest)??new PluginFile{Hash=digest,File=f};
                        if(Pref.On(item.Key)&&!item.Start())Pref.Set(item.Key,false);
                        found.Add(item);
                    }catch(Exception){}
                }
                foreach(var old in Extensions.Except(found))old.Stop();
                Extensions.Clear();Extensions.AddRange(found);
            }catch(Exception){Notify("无法读取 Windows 插件目录。");}
        }
    }
    internal sealed partial class SettingsWindow
    {
        void ManagePlugins(StackPanel g){
            Add(g,Small("仅支持 Windows 版 .NET 插件。新文件默认关闭。更新后需再次确认。"));
            Add(g,Across(ActionButton("打开插件文件夹",null,delegate{
                try{Directory.CreateDirectory(h.PluginFolder);DeviceAccess.Open(h.PluginFolder);}catch{h.Notify("无法打开插件目录");}
            },true),ActionButton("重新扫描",null,delegate{h.DiscoverPlugins();h.Apply();},true)));
            foreach(var file in h.Extensions){
                var item=file;
                Row(g,item.Name,Toggle(item.Plugin!=null,delegate{
                    if(item.Plugin!=null){item.Stop();p.Set(item.Key,false);}
                    else if(MessageBox.Show(this,"此插件将在 MyStatus 内运行，拥有与当前用户相同的权限。仅启用信任的文件。\n\n"+item.File+"\nSHA-256   "+item.Hash,
                        "启用 Windows 插件",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)==MessageBoxResult.Yes)
                        p.Set(item.Key,item.Start());
                    h.Apply();
                },item.Name));
                if(!string.IsNullOrEmpty(item.Error))Add(g,Small(item.Error));
                if(item.Plugin!=null)try{var view=item.Plugin.CreateSettings();if(view!=null)Add(g,view);}catch(Exception e){Add(g,Small(e.Message));}
            }
        }
    }
}
