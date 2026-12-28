using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using MyStatus;

public sealed class LocalClock : IWindowsPlugin
{
    readonly DispatcherTimer timer = new DispatcherTimer { Interval=TimeSpan.FromSeconds(1) };
    TextBlock text;
    public string Name { get { return "Local clock"; } }
    public void Start() {timer.Tick+=Tick;timer.Start();}
    void Tick(object sender,EventArgs e){if(text!=null)text.Text=DateTime.Now.ToString("yyyy-MM-dd     HH:mm:ss");}
    public FrameworkElement CreateCard() {text=new TextBlock{FontSize=16};Tick(null,null);return text;}
    public FrameworkElement CreateSettings(){return new TextBlock{Text="Local clock  ·  24h"};}
    public void Dispose(){timer.Stop();timer.Tick-=Tick;text=null;}
}
