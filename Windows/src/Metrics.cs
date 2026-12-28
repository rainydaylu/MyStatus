using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace MyStatus
{
    // All rates are bytes/second. Missing data (including the first delta) stays missing.
    internal sealed class Sample
    {
        public double Cpu = double.NaN, Memory = double.NaN;
        public double MemoryUsedGB = double.NaN, MemoryTotalGB = double.NaN;
        public double Down = double.NaN, Up = double.NaN;
        public double ReadBps = double.NaN, WriteBps = double.NaN;
        public double FreeGB = double.NaN, DiskGB = double.NaN, Battery = double.NaN;
        public bool OnAC;
        public string Adapter = "", Drive = "";
        public DateTime Time = DateTime.Now;
    }

    // A single background reader owns the baselines and the PDH query for its lifetime.
    internal sealed class Metrics : IDisposable
    {
        const double GiB = 1073741824.0;
        long oldIdle, oldTotal;
        Dictionary<ulong, Link> links = new Dictionary<ulong, Link>();
        long lastNetwork;
        IntPtr query, reads, writes;
        bool triedDisk, disposed;
        readonly string root = Path.GetPathRoot(Environment.SystemDirectory);

        public Sample Read()
        {
            if (disposed) throw new ObjectDisposedException("Metrics");
            Sample s = new Sample();
            long idle, kernel, user;
            if (GetSystemTimes(out idle, out kernel, out user))
            {
                long total = kernel + user; // Kernel time includes idle.
                if (oldTotal > 0) s.Cpu = CpuUsage(idle - oldIdle, total - oldTotal);
                oldIdle = idle;
                oldTotal = total;
            }
            MemoryStatus m = new MemoryStatus();
            m.Length = (uint)Marshal.SizeOf(typeof(MemoryStatus));
            if (GlobalMemoryStatusEx(ref m) && m.Total > 0 && m.Available <= m.Total)
            {
                s.MemoryTotalGB = m.Total / GiB;
                s.MemoryUsedGB = (m.Total - m.Available) / GiB;
                s.Memory = 100 * s.MemoryUsedGB / s.MemoryTotalGB;
            }
            PowerStatus p;
            if (GetSystemPowerStatus(out p))
            {
                s.OnAC = p.Line == 1;
                if (p.Flags != 128 && p.Percent <= 100) s.Battery = p.Percent;
            }
            s.Drive = root.TrimEnd('\\');
            ulong available, capacity, free;
            if (GetDiskFreeSpaceEx(root, out available, out capacity, out free) && capacity > 0)
            {
                s.DiskGB = capacity / GiB;
                s.FreeGB = available / GiB;
            }
            try { ReadNetwork(s); }
            catch (DllNotFoundException) { }
            catch (EntryPointNotFoundException) { }
            try { ReadDisk(s); }
            catch (DllNotFoundException) { }
            catch (EntryPointNotFoundException) { }
            return s;
        }

        internal static double CpuUsage(long idle, long total)
        {
            return total > 0 && idle >= 0 && idle <= total ? 100.0 * (total - idle) / total : double.NaN;
        }

        internal struct Link
        {
            public string Name;
            public bool Physical;
            public ulong Received, Sent;
        }

        void ReadNetwork(Sample sample)
        {
            IntPtr table;
            if (GetIfTable2(out table) != 0) return;
            long now = Stopwatch.GetTimestamp();
            var current = new Dictionary<ulong, Link>();
            try
            {
                int count = Marshal.ReadInt32(table);
                int stride = Marshal.SizeOf(typeof(InterfaceRow));
                IntPtr row = IntPtr.Add(table, Marshal.OffsetOf(typeof(InterfaceTable), "First").ToInt32());
                for (int i = 0; i < count; i++, row = IntPtr.Add(row, stride))
                {
                    var r = (InterfaceRow)Marshal.PtrToStructure(row, typeof(InterfaceRow));
                    // Only connected Ethernet/Wi-Fi/WWAN links. Ignore NDIS filters, loopbacks and tunnels.
                    if (r.OperStatus != 1 || (r.Flags & 2) != 0 ||
                        !(r.Type == 6 || r.Type == 71 || r.Type == 243 || r.Type == 244)) continue;
                    current[r.Luid] = new Link {
                        Name = r.Alias, Physical = (r.Flags & 1) != 0, Received = r.InOctets, Sent = r.OutOctets
                    };
                }
            }
            finally { FreeMibTable(table); }
            NetworkRates(sample, links, current, (now - lastNetwork) / (double)Stopwatch.Frequency);
            links = current;
            lastNetwork = now;
        }

        internal static void NetworkRates(Sample s, Dictionary<ulong, Link> previous,
            Dictionary<ulong, Link> current, double seconds)
        {
            bool physical = false;
            foreach (var link in current.Values) physical |= link.Physical;
            double largest = -1, down = 0, up = 0;
            foreach (var item in current)
            {
                Link n = item.Value, old;
                if (physical && !n.Physical) continue;
                if (s.Adapter.Length == 0) s.Adapter = n.Name;
                if (seconds <= 0 || !previous.TryGetValue(item.Key, out old) ||
                    n.Received < old.Received || n.Sent < old.Sent) continue; // reconnect/reset
                double rx = n.Received - old.Received, tx = n.Sent - old.Sent;
                if (!physical && rx + tx <= largest) continue;
                // In a VM without a physical adapter, use only the busiest virtual link.
                down = physical ? down + rx : rx;
                up = physical ? up + tx : tx;
                if (rx + tx > largest) { largest = rx + tx; s.Adapter = n.Name; }
            }
            if (largest >= 0) { s.Down = down / seconds; s.Up = up / seconds; }
        }

        void ReadDisk(Sample s)
        {
            if (!triedDisk)
            {
                triedDisk = true;
                if (PdhOpenQueryW(null, IntPtr.Zero, out query) != 0) { query = IntPtr.Zero; return; }
                // PdhAddEnglishCounter works on localized Windows installations.
                if (PdhAddEnglishCounterW(query, @"\PhysicalDisk(_Total)\Disk Read Bytes/sec",
                    IntPtr.Zero, out reads) != 0) reads = IntPtr.Zero;
                if (PdhAddEnglishCounterW(query, @"\PhysicalDisk(_Total)\Disk Write Bytes/sec",
                    IntPtr.Zero, out writes) != 0) writes = IntPtr.Zero;
            }
            if (query == IntPtr.Zero || PdhCollectQueryData(query) != 0) return;
            s.ReadBps = Counter(reads);
            s.WriteBps = Counter(writes);
        }

        static double Counter(IntPtr handle)
        {
            CounterValue v;
            // PDH_FMT_DOUBLE | PDH_FMT_NOCAP100. Both VALID_DATA and NEW_DATA are usable.
            if (handle != IntPtr.Zero && PdhGetFormattedCounterValue(handle, 0x8200, IntPtr.Zero, out v) == 0
                && v.Status <= 1 && v.Value >= 0 && !double.IsInfinity(v.Value)) return v.Value;
            return double.NaN;
        }

        public void Dispose()
        {
            if (query != IntPtr.Zero) { PdhCloseQuery(query); query = IntPtr.Zero; }
            disposed = true;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct MemoryStatus
        {
            public uint Length, Load;
            public ulong Total, Available, TotalPage, AvailablePage, TotalVirtual, AvailableVirtual, Extended;
        }
        [StructLayout(LayoutKind.Sequential)]
        struct PowerStatus
        {
            public byte Line, Flags, Percent, Saver;
            public uint Lifetime, FullLifetime;
        }
        [StructLayout(LayoutKind.Sequential)]
        struct CounterValue { public uint Status; public double Value; }

        // MIB_IF_TABLE2 / MIB_IF_ROW2 in netioapi.h. Preserve native alignment and 64-bit counters.
        [StructLayout(LayoutKind.Sequential)]
        internal struct InterfaceTable { public uint Count; public InterfaceRow First; }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        internal struct InterfaceRow
        {
            public ulong Luid;
            public uint Index;
            public Guid InterfaceGuid;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 257)] public string Alias;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 257)] public string Description;
            public uint AddressLength;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 64)] public byte[] Addresses;
            public uint Mtu, Type, Tunnel, Media, PhysicalMedium, Access, Direction;
            public byte Flags;
            public uint OperStatus, AdminStatus, MediaState;
            public Guid NetworkGuid;
            public uint ConnectionType;
            public ulong TxSpeed, RxSpeed, InOctets, InUnicast, InNonUnicast, InDiscards, InErrors;
            public ulong InUnknown, InUnicastBytes, InMulticastBytes, InBroadcastBytes;
            public ulong OutOctets, OutUnicast, OutNonUnicast, OutDiscards, OutErrors;
            public ulong OutUnicastBytes, OutMulticastBytes, OutBroadcastBytes, QueueLength;
        }

        [DllImport("kernel32.dll")] static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
        [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);
        [DllImport("kernel32.dll")] static extern bool GetSystemPowerStatus(out PowerStatus status);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        static extern bool GetDiskFreeSpaceEx(string path, out ulong available, out ulong total, out ulong free);
        [DllImport("iphlpapi.dll")] static extern uint GetIfTable2(out IntPtr table);
        [DllImport("iphlpapi.dll")] static extern void FreeMibTable(IntPtr table);
        [DllImport("pdh.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        static extern uint PdhOpenQueryW(string source, IntPtr userData, out IntPtr query);
        [DllImport("pdh.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        static extern uint PdhAddEnglishCounterW(IntPtr query, string path, IntPtr userData, out IntPtr counter);
        [DllImport("pdh.dll")] static extern uint PdhCollectQueryData(IntPtr query);
        [DllImport("pdh.dll")] static extern uint PdhGetFormattedCounterValue(IntPtr counter, uint flags, IntPtr type, out CounterValue value);
        [DllImport("pdh.dll")] static extern uint PdhCloseQuery(IntPtr query);
    }
}
