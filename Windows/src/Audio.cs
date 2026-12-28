using System;
using System.Runtime.InteropServices;
using System.Collections.Generic;

namespace MyStatus
{
    internal sealed class AudioDevice { internal string Id,Name;internal bool Input,Selected; public override string ToString(){return Name;} }
    internal static class Audio
    {
        [ComImport,Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]class Factory{}
        [ComImport,Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface Devices {
            void List(int flow,int mask,out Collection c);
            void Default(int flow,int role,out Device d);
        }
        [ComImport,Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface Collection {void Count(out uint n);void Item(uint i,out Device d);}
        [ComImport,Guid("D666063F-1587-4E43-81F1-B948E807363F"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface Device {
            void Activate(ref Guid iid,int ctx,IntPtr param,[MarshalAs(UnmanagedType.IUnknown)]out object obj);
            void Properties(int mode,out Properties bag);
            void Id([MarshalAs(UnmanagedType.LPWStr)]out string id);
        }
        [StructLayout(LayoutKind.Sequential)]struct Key {internal Guid Group;internal uint Id;}
        [StructLayout(LayoutKind.Explicit,Size=24)]struct Value {[FieldOffset(0)]internal ushort Type;[FieldOffset(8)] internal IntPtr Data;}
        [DllImport("ole32.dll")]static extern int PropVariantClear(ref Value v);
        [ComImport,Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface Properties {void Count();void At();void Get(ref Key key,out Value v);}
        [ComImport,Guid("5CDF2C82-841E-4546-9722-0CF74078229A"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface Volume {
            void Register();void Unregister();void Channels();void SetDB();
            void Set(float volume,ref Guid context);void GetDB();void Get(out float volume);
            void SetChannel();void SetChannelScalar();void GetChannel();void GetChannelScalar();
            void Mute([MarshalAs(UnmanagedType.Bool)]bool mute,ref Guid context);
            void Muted([MarshalAs(UnmanagedType.Bool)]out bool mute);
        }
        // Optional Windows endpoint policy. If unavailable, let the user select in Windows Settings.
        [ComImport,Guid("870AF99C-171D-4F9E-AF0D-E63DF40C2BC9")]class PolicyFactory{}
        [ComImport,Guid("F8679F50-850A-41CF-9C72-430F290290C8"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface Policy {
            void Mix();void DeviceFormat();void Reset();void SetFormat();void Period();void SetPeriod();
            void Share();void SetShare();void GetProperty();void SetProperty();
            void SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)]string id,int role);
        }
        static void Free(object o) {if(o!=null && Marshal.IsComObject(o))Marshal.ReleaseComObject(o);}
        static string Name(Device d)
        {
            Properties p=null;Value v=new Value();
            try {
                d.Properties(0,out p);var key=new Key{Group=new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"),Id=14};
                p.Get(ref key,out v);return v.Type==31?Marshal.PtrToStringUni(v.Data):"音频设备";
            }finally{PropVariantClear(ref v); Free(p);}
        }
        internal static List<AudioDevice> List()
        {
            var result=new List<AudioDevice>(); Devices api=null;
            try {
                api=(Devices)new Factory();
                for(int flow=0;flow<2;flow++){
                    Device selected=null;Collection items=null;
                    try{
                        string id="";api.Default(flow,1,out selected);selected.Id(out id);
                        api.List(flow,1,out items);uint count;items.Count(out count);
                        for(uint i=0;i<count;i++){
                            Device d=null;
                            try{items.Item(i,out d);string key;d.Id(out key);
                                result.Add(new AudioDevice{Id=key,Name=Name(d),Input=flow==1,Selected=key==id});
                            }finally{Free(d);}
                        }
                    }catch(COMException){}finally{Free(selected);Free(items);}
                }
            }catch(Exception){}finally{Free(api);}
            return result;
        }
        internal static bool Choose(string id)
        {
            Policy api=null;
            try{api=(Policy)new PolicyFactory();api.SetDefaultEndpoint(id,0);api.SetDefaultEndpoint(id,1);return true;}
            catch(Exception){return false;}finally{Free(api);}
        }
        internal static double Level(bool input,out bool muted,int set=-1,bool toggle=false)
        {
            muted=false;Devices api=null; Device d=null;object obj=null;
            try {
                api=(Devices)new Factory();api.Default(input?1:0,1,out d);
                Guid iid=typeof(Volume).GUID;
                d.Activate(ref iid,23,IntPtr.Zero,out obj);
                float value;
                var v=(Volume)obj;v.Muted(out muted);var context=Guid.Empty;
                if(toggle){muted=!muted;v.Mute(muted,ref context);}
                if(set>=0)v.Set(Math.Min(100,set)/100f,ref context);
                v.Get(out value);return value*100;
            }catch(Exception){return double.NaN;}finally{Free(obj);Free(d);Free(api);}
        }
    }
}
