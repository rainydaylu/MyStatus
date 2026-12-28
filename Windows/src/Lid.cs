using System;
using System.Runtime.InteropServices;
using System.Linq;
using System.Threading.Tasks;

namespace MyStatus
{
    internal sealed partial class Host
    {
        [DllImport("user32.dll")]static extern IntPtr RegisterPowerSettingNotification(IntPtr h,ref Guid id,int flags);
        [DllImport("user32.dll")]static extern bool UnregisterPowerSettingNotification(IntPtr h);
        Guid lid=new Guid("BA3E0F4D-B817-4094-A2D1-D56379E6A0F3");
        IntPtr lidWatcher;
        bool closed;
        int route;
        void WatchLid(){lidWatcher=RegisterPowerSettingNotification(source.Handle,ref lid,0);}
        void EndLid(){if(lidWatcher!=IntPtr.Zero)UnregisterPowerSettingNotification(lidWatcher);}
        void PowerEvent(IntPtr lp){
            if((Guid)Marshal.PtrToStructure(lp,typeof(Guid))!=lid||Marshal.ReadInt32(lp,16)!=4)return;
            closed=Marshal.ReadInt32(lp,20)==0;RouteLidAudio();
        }
        async void RouteLidAudio(){
            int ticket=++route;
            if(!closed||!Pref.On("lidAudio"))return;
            await Task.Delay(1500);
            if(ticket!=route||disposed||!closed||!Pref.On("lidAudio"))return;
            string id=Pref.Get("lidOutput","");
            if(id.Length==0)return;
            var target=Audio.List().FirstOrDefault(x=>!x.Input&&!x.Selected&&x.Id==id);
            if(target!=null&&!Audio.Choose(id))Notify("未能切换到指定的外接音频设备。");
        }
    }
}
