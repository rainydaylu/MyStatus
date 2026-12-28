using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using System.Windows.Media.Imaging;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Linq;

namespace MyStatus
{
    internal sealed class Clip
    {
        internal string Text="",App="",Tag="";
        internal DateTime At=DateTime.Now;
        internal bool Pinned;
        internal readonly Dictionary<string,byte[]> Formats=new Dictionary<string,byte[]>();
        internal bool Image {get{return Formats.ContainsKey("PNG")||Formats.ContainsKey("DIB");}}
        internal string Type
        {
            get {
                if(Formats.ContainsKey("Files"))return "文件";
                if(Text.Contains("\t")||(Formats.ContainsKey("HTML")&&Encoding.UTF8.GetString(Formats["HTML"]).IndexOf("<table",StringComparison.OrdinalIgnoreCase)>=0))return "表格";
                if(Text.Length==0&&Image)return "图片";
                if(Text.StartsWith("https://",StringComparison.OrdinalIgnoreCase)||Text.StartsWith("http://",StringComparison.OrdinalIgnoreCase))return "链接";
                if(System.Text.RegularExpressions.Regex.IsMatch(Text,@"^#?[a-fA-F0-9]{6}$"))return "颜色";
                if(Formats.ContainsKey("RTF")||Formats.ContainsKey("HTML"))return "富文本";
                return "文本";
            }
        }
        internal int Size{get{return Formats.Values.Sum(v=>v.Length);}}
        internal string Caption{get{return string.IsNullOrWhiteSpace(Text)?Type+"   ·   "+Math.Ceiling(Size/1024.0)+" KB":Text;}}
        internal Dictionary<string,byte[]> Payload(bool plain)
        {
            if(!plain)return Formats;
            var result=new Dictionary<string,byte[]>();
            if(Text.Length>0)result["Text"]=Encoding.Unicode.GetBytes(Text+"\0");
            return result;
        }
        internal BitmapSource Preview(int width)
        {
            if(!Image)return null;
            try {
                byte[] bytes;
                if(!Formats.TryGetValue("PNG",out bytes)){
                    var dib=Formats["DIB"];if(dib.Length<40)return null;
                    int header=BitConverter.ToInt32(dib,0),bits=BitConverter.ToInt16(dib,14);
                    if(header<40||header>124||bits<16)return null;
                    int offset=14+header+((header==40&&BitConverter.ToInt32(dib,16)==3)?12:0);
                    using(var stream=new MemoryStream())using(var writer=new BinaryWriter(stream)){
                        writer.Write((ushort)0x4d42);writer.Write(dib.Length+14);writer.Write(0);writer.Write(offset);writer.Write(dib);bytes=stream.ToArray();
                    }
                }
                using(var stream=new MemoryStream(bytes)){
                    var decoder=BitmapDecoder.Create(stream,BitmapCreateOptions.DelayCreation,BitmapCacheOption.None);
                    var frame=decoder.Frames[0];
                    if(frame.PixelWidth<1||frame.PixelHeight<1||(long)frame.PixelWidth*frame.PixelHeight>40000000)return null;
                    double scale=Math.Min(1,Math.Min((double)width/frame.PixelWidth,width*1.5/frame.PixelHeight));
                    stream.Position=0;
                    var img=new BitmapImage();img.BeginInit();img.StreamSource=stream;img.CacheOption=BitmapCacheOption.OnLoad;
                    img.DecodePixelWidth=Math.Max(1,(int)Math.Round(frame.PixelWidth*scale));img.EndInit();img.Freeze();return img;
                }
            }catch(Exception){return null;}
        }
    }
    internal sealed partial class Clips:IDisposable
    {
        readonly List<Clip> items=new List<Clip>();
        readonly IntPtr handle;
        readonly HwndSource source;
        readonly Dispatcher dispatcher;
        readonly uint exclude,history,cloud;
        readonly Dictionary<string,uint> formats;
        bool disposed,busy,keep,loaded,loadProblem;
        volatile int generation;
        uint lastSequence;
        int limit=20;
        string path;
        const int MaxTotal=64*1024*1024,MaxEntry=16*1024*1024;
        internal bool Enabled{get;private set;}
        internal IList<Clip> Items {get{return items.AsReadOnly();}}
        internal event Action Changed;
        internal bool StorageError{get;private set;}
        internal Clips(Window owner)
        {
            handle=new WindowInteropHelper(owner).Handle;source=HwndSource.FromHwnd(handle);dispatcher=owner.Dispatcher;
            exclude=RegisterClipboardFormat("ExcludeClipboardContentFromMonitorProcessing");
            history=RegisterClipboardFormat("CanIncludeInClipboardHistory");cloud=RegisterClipboardFormat("CanUploadToCloudClipboard");
            formats=new Dictionary<string,uint>{{"Text",13},{"Files",15},{"HTML",RegisterClipboardFormat("HTML Format")},
                {"RTF",RegisterClipboardFormat("Rich Text Format")},{"PNG",RegisterClipboardFormat("PNG")},{"DIB",8}};
            source.AddHook(OnMessage);
        }
        internal void Configure(Preferences p)
        {
            path=Path.Combine(p.Folder,"clips.dpapi");limit=p.Num("limit",20,20,1000);
            int before=items.Count;
            bool next=p.On("keepClips"); bool was=keep;
            if(!next&&keep){try{File.Delete(path);}catch{StorageError=true;}}
            keep=next;
            if(keep&&Enabled&&!loaded){loaded=true;Load();}
            Trim();
            if(Enabled&&(before!=items.Count||was!=next))Persist();
        }
        internal bool SetEnabled(bool enable)
        {
            if(disposed)return false;if(enable==Enabled)return true;
            if(enable){
                if(source.IsDisposed||exclude==0||history==0||cloud==0||!AddClipboardFormatListener(handle))return false;
                lastSequence=GetClipboardSequenceNumber();Enabled=true;
            }else{
                Enabled=false;generation++;RemoveClipboardFormatListener(handle);items.Clear();loaded=false;loadProblem=false;
                try{if(path!=null&&File.Exists(path))File.Delete(path);}catch{StorageError=true;}
            }
            if(Changed!=null)Changed();return true;
        }
        internal void ClearUnpinned(){generation++;items.RemoveAll(c=>!c.Pinned);Notify();}
        internal void Delete(Clip c){items.Remove(c);Notify();}
        internal void Notify(){Persist();if(Changed!=null)Changed();}
        void Trim()
        {
            int total=items.Sum(c=>c.Size);
            while(items.Count>limit||total>MaxTotal){
                int i=items.FindLastIndex(c=>!c.Pinned);if(i<0)break;
                total-=items[i].Size;items.RemoveAt(i);
            }
        }
        void Persist()
        {
            if(!keep||!Enabled||loadProblem||path==null)return;
            try{
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                using(var ms=new MemoryStream())using(var w=new BinaryWriter(ms))
                {
                    w.Write(1);w.Write(items.Count);
                    foreach(var c in items){
                        w.Write(c.At.ToBinary());w.Write(c.App);w.Write(c.Pinned);w.Write(c.Tag);w.Write(c.Text);w.Write(c.Formats.Count);
                        foreach(var pair in c.Formats){w.Write(pair.Key);w.Write(pair.Value.Length);w.Write(pair.Value);}
                    }
                    File.WriteAllBytes(path+".tmp",ProtectedData.Protect(ms.ToArray(),null,DataProtectionScope.CurrentUser));
                    if(File.Exists(path))File.Replace(path+".tmp",path,null);else File.Move(path+".tmp",path);
                    StorageError=false;
                }
            }catch(Exception){StorageError=true;}
        }
        void Load()
        {
            if(!File.Exists(path))return;
            try{
                if(new FileInfo(path).Length>MaxTotal*3)throw new InvalidDataException();
                var raw=ProtectedData.Unprotect(File.ReadAllBytes(path),null,DataProtectionScope.CurrentUser);
                using(var reader=new BinaryReader(new MemoryStream(raw))){
                    if(reader.ReadInt32()!=1)throw new InvalidDataException();
                    int count=reader.ReadInt32();if(count<0||count>1000)throw new InvalidDataException();
                    var saved=new List<Clip>();
                    for(int i=0;i<count;i++){
                        var c=new Clip{At=DateTime.FromBinary(reader.ReadInt64()),App=reader.ReadString(),Pinned=reader.ReadBoolean(),Tag=reader.ReadString(),Text=reader.ReadString()};
                        int n=reader.ReadInt32();if(n<1||n>formats.Count)throw new InvalidDataException();
                        for(int j=0;j<n;j++){
                            var fmt=reader.ReadString();var len=reader.ReadInt32();
                            if(!formats.ContainsKey(fmt)||len<1||len>MaxEntry)throw new InvalidDataException();
                            var bytes=reader.ReadBytes(len);if(bytes.Length!=len)throw new InvalidDataException();c.Formats.Add(fmt,bytes);
                        }saved.Add(c);
                    }items.AddRange(saved);
                }
            }catch(Exception){StorageError=true;loadProblem=true;}
        }
        IntPtr OnMessage(IntPtr hwnd,int msg,IntPtr wp,IntPtr lp,ref bool handled)
        {
            if(msg==0x031d&&Enabled&&!busy)StartRead();return IntPtr.Zero;
        }
        void StartRead()
        {
            uint seq=GetClipboardSequenceNumber();if(seq==0||seq==lastSequence)return;
            lastSequence=seq;busy=true;int ticket=generation;
            ThreadPool.QueueUserWorkItem(delegate{
                Clip clip=null;try{clip=Read(seq,ticket);}catch(Exception){}
                if(dispatcher.HasShutdownStarted)return;
                dispatcher.BeginInvoke(new Action(delegate{
                    busy=false;if(!Enabled||disposed)return;
                    if(ticket==generation&&clip!=null)Remember(clip);
                    if(Enabled)StartRead();
                }));
            });
        }
        internal void Remember(Clip clip)
        {
            if(!Enabled||disposed)return;
            var dup=items.FirstOrDefault(c=>c.Text==clip.Text&&c.Formats.Count==clip.Formats.Count&&c.Size==clip.Size&&
                c.Formats.All(z=>clip.Formats.ContainsKey(z.Key)&&clip.Formats[z.Key].SequenceEqual(z.Value)));
            if(dup!=null){clip.Pinned=dup.Pinned;clip.Tag=dup.Tag;items.Remove(dup);}
            items.Insert(0,clip);Trim();Notify();
        }
        Clip Read(uint seq,int ticket)
        {
            for(int i=0;i<3;i++){
                if(ticket!=generation)return null;if(!OpenClipboard(IntPtr.Zero)){Thread.Sleep(18);continue;}
                try{
                    if(ticket!=generation||seq!=GetClipboardSequenceNumber()||GetClipboardOwner()==handle||
                        IsClipboardFormatAvailable(exclude)||!Allowed(history)||!Allowed(cloud))return null;
                    var c=new Clip();uint pid;GetWindowThreadProcessId(GetClipboardOwner(),out pid);
                    try{using(var proc=System.Diagnostics.Process.GetProcessById((int)pid))c.App=proc.ProcessName;}catch{}
                    foreach(var fmt in formats){
                        if(!IsClipboardFormatAvailable(fmt.Value)||(fmt.Key=="DIB"&&c.Formats.Count>0))continue;
                        IntPtr data=GetClipboardData(fmt.Value);ulong len=GlobalSize(data).ToUInt64();
                        if(len==0||len>(ulong)(MaxEntry-c.Size))continue;
                        var ptr=GlobalLock(data);if(ptr==IntPtr.Zero)continue;
                        try{
                            var bytes=new byte[(int)len];Marshal.Copy(ptr,bytes,0,bytes.Length);c.Formats.Add(fmt.Key,bytes);
                            if(fmt.Key=="Text")c.Text=Encoding.Unicode.GetString(bytes).Split('\0')[0];
                            if(fmt.Key=="Files"){
                                var names=new List<string>();uint n=DragQueryFile(data,uint.MaxValue,null,0);
                                for(uint j=0;j<Math.Min(n,128u);j++){var name=new StringBuilder(2048);DragQueryFile(data,j,name,2048);names.Add(name.ToString());}
                                c.Text=string.Join("\n",names);
                            }
                        }finally{GlobalUnlock(data);}
                    }
                    return c.Formats.Count>0?c:null;
                }finally{CloseClipboard();}
            }
            return null;
        }
        static bool Allowed(uint fmt){
            if(!IsClipboardFormatAvailable(fmt))return true;
            IntPtr data=GetClipboardData(fmt);if(GlobalSize(data).ToUInt64()<4)return false;
            var p=GlobalLock(data);if(p==IntPtr.Zero)return false;
            try{return Marshal.ReadInt32(p)==1;}finally{GlobalUnlock(data);}
        }
        internal bool Copy(Clip c,bool plain)
        {
            if(!Enabled||disposed)return false;
            var buffers=new List<KeyValuePair<uint,IntPtr>>();
            try{
                var bytes=c.Payload(plain);
                if(bytes.Count==0)return false;
                foreach(var f in bytes){
                    IntPtr data=GlobalAlloc(0x42,new UIntPtr((uint)f.Value.Length));if(data==IntPtr.Zero)return false;
                    buffers.Add(new KeyValuePair<uint,IntPtr>(formats[f.Key],data));
                    var ptr=GlobalLock(data);if(ptr==IntPtr.Zero)return false;
                    try{Marshal.Copy(f.Value,0,ptr,f.Value.Length);}finally{GlobalUnlock(data);}
                }
                if(!OpenClipboard(handle))return false;
                try{
                    if(!EmptyClipboard())return false;
                    bool success=true;
                    for(int i=0;i<buffers.Count;i++){
                        if(SetClipboardData(buffers[i].Key,buffers[i].Value)!=IntPtr.Zero)buffers[i]=new KeyValuePair<uint,IntPtr>();
                        else success=false;
                    }
                    lastSequence=GetClipboardSequenceNumber();return success;
                }finally{CloseClipboard();}
            }finally{foreach(var b in buffers)if(b.Value!=IntPtr.Zero)GlobalFree(b.Value);}
        }
        public void Dispose()
        {
            if(disposed)return;
            generation++;disposed=true;Changed=null;
            if(Enabled){RemoveClipboardFormatListener(handle);Enabled=false;}
            items.Clear();if(!source.IsDisposed)source.RemoveHook(OnMessage);
        }
        [DllImport("shell32.dll",CharSet=CharSet.Unicode)]static extern uint DragQueryFile(IntPtr h,uint i,StringBuilder path,uint limit);
        [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(IntPtr h,out uint pid);
        [DllImport("user32.dll")] static extern bool AddClipboardFormatListener(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool RemoveClipboardFormatListener(IntPtr hwnd);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern uint RegisterClipboardFormat(string name);
        [DllImport("user32.dll")] static extern bool IsClipboardFormatAvailable(uint format);
        [DllImport("user32.dll")] static extern uint GetClipboardSequenceNumber();
        [DllImport("user32.dll")] static extern IntPtr GetClipboardOwner();
        [DllImport("user32.dll")] static extern bool OpenClipboard(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool CloseClipboard();
        [DllImport("user32.dll")] static extern bool EmptyClipboard();
        [DllImport("user32.dll")] static extern IntPtr GetClipboardData(uint format);
        [DllImport("user32.dll")] static extern IntPtr SetClipboardData(uint format, IntPtr data);
        [DllImport("kernel32.dll")] static extern IntPtr GlobalAlloc(uint flags, UIntPtr bytes);
        [DllImport("kernel32.dll")] static extern UIntPtr GlobalSize(IntPtr data);
        [DllImport("kernel32.dll")] static extern IntPtr GlobalLock(IntPtr data);
        [DllImport("kernel32.dll")] static extern bool GlobalUnlock(IntPtr data);
        [DllImport("kernel32.dll")] static extern IntPtr GlobalFree(IntPtr data);
    }
}
