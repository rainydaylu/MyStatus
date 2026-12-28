using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using MyStatus;

internal static class MetricsTests
{
    static int assertions;
    static void Check(bool result, string what)
    {
        if (!result) throw new Exception(what);
        assertions++;
    }

    static Metrics.Link Link(string name, bool physical, ulong received, ulong sent)
    {
        return new Metrics.Link { Name = name, Physical = physical, Received = received, Sent = sent };
    }

    static Sample Compute(Dictionary<ulong, Metrics.Link> a, Dictionary<ulong, Metrics.Link> b, double seconds)
    {
        var s = new Sample();
        Metrics.NetworkRates(s, a, b, seconds);
        return s;
    }

    static void Main(string[] args)
    {
        Check(Marshal.SizeOf(typeof(Metrics.InterfaceRow)) == 1352, "MIB_IF_ROW2 stride");
        Check(Marshal.OffsetOf(typeof(Metrics.InterfaceTable), "First").ToInt32() == 8, "MIB_IF_TABLE2 padding");
        Check(Marshal.OffsetOf(typeof(Metrics.InterfaceRow), "Flags").ToInt32() == 1152, "interface flags");
        Check(Marshal.OffsetOf(typeof(Metrics.InterfaceRow), "InOctets").ToInt32() == 1208, "InOctets layout");
        Check(Marshal.OffsetOf(typeof(Metrics.InterfaceRow), "OutOctets").ToInt32() == 1280, "OutOctets layout");
        Check(Metrics.CpuUsage(0, 200) == 100, "busy");
        Check(Metrics.CpuUsage(200, 200) == 0, "idle");
        Check(Metrics.CpuUsage(75, 100) == 25, "partly idle");
        Check(double.IsNaN(Metrics.CpuUsage(75, 0)), "empty interval");
        Check(double.IsNaN(Metrics.CpuUsage(-3, 20)), "counter reset");

        var a = new Dictionary<ulong, Metrics.Link>();
        var b = new Dictionary<ulong, Metrics.Link>();
        b[1] = Link("VM", false, 200, 500);
        Check(double.IsNaN(Compute(a, b, 1).Down), "warm up");
        a[1] = Link("VM", false, 100, 100);
        a[2] = Link("mirror", false, 0, 0);
        b[2] = Link("mirror", false, 99, 399);
        var s = Compute(a, b, 2);
        Check(s.Down == 50 && s.Up == 200 && s.Adapter == "VM", "virtual adapter fallback");
        a[3] = Link("Wi-Fi", true, 4294967295UL, 10);
        b[3] = Link("Wi-Fi", true, 4294967305UL, 20);
        a[4] = Link("Ethernet", true, 0, 0);
        b[4] = Link("Ethernet", true, 40, 15);
        s = Compute(a, b, 0.5);
        Check(s.Down == 100 && s.Up == 50 && s.Adapter == "Ethernet", "sum physical only, 64-bit");
        Check(double.IsNaN(Compute(b, a, 1).Down), "negative delta ignored");
        Check(double.IsNaN(Compute(a, b, 0).Up), "no elapsed time");
        b[5] = Link("hotplug", true, 8521823, 3000);
        Check(Compute(a, b, 1).Up == 25, "new interface does not spike");

        if (Array.IndexOf(args, "--live") < 0){Console.WriteLine("{0} checks passed.", assertions);return;}
        using (var metrics = new Metrics())
        {
            metrics.Read();
            Thread.Sleep(1200);
            var actual = metrics.Read();
            Console.WriteLine("CPU {0:0.0}% RAM {1:0.0}% down/up {2:0}/{3:0} B/s disk read/write {4:0}/{5:0} B/s battery {6}% AC {7}",
                actual.Cpu, actual.Memory, actual.Down, actual.Up, actual.ReadBps, actual.WriteBps, actual.Battery, actual.OnAC);
            Check(actual.Cpu >= 0 && actual.Cpu <= 100, "live CPU");
            Check(actual.Memory >= 0 && actual.Memory <= 100 && actual.MemoryTotalGB > 0, "live RAM");
            Check(actual.FreeGB >= 0 && actual.FreeGB <= actual.DiskGB, "live capacity");
        }
        Console.WriteLine("{0} checks passed.", assertions);
    }
}
