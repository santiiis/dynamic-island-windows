using System.Runtime.InteropServices;

namespace DynamicIsland.Services;

/// <summary>
/// CPU, GPU (all vendors, via Windows "GPU Engine" counters) and RAM load. Sample from a background thread.
/// One PDH query reads every GPU engine at once: asking each engine's counter separately made Windows
/// re-read its whole (huge) GPU table hundreds of times a second - that was most of the load in games.
/// </summary>
public sealed class SystemStats : IDisposable
{
    public sealed record Snapshot(double Cpu, double Gpu, double Ram, double RamUsedGb, double RamTotalGb, string GpuName);

    private IntPtr _query, _cpu, _gpu;
    private bool _opened;
    private string _gpuName = "";

    public Snapshot? Last { get; private set; }

    private DateTime _retryAt;

    public Snapshot Sample()
    {
        if (!_opened && DateTime.UtcNow >= _retryAt)
        {
            _retryAt = DateTime.UtcNow.AddSeconds(30);
            if (PdhOpenQuery(null, IntPtr.Zero, out _query) == 0)
            {
                _opened = true;
                if (PdhAddEnglishCounter(_query, @"\Processor Information(_Total)\% Processor Utility", IntPtr.Zero, out _cpu) != 0)
                    PdhAddEnglishCounter(_query, @"\Processor(_Total)\% Processor Time", IntPtr.Zero, out _cpu);
                PdhAddEnglishCounter(_query, @"\GPU Engine(*engtype_3D)\Utilization Percentage", IntPtr.Zero, out _gpu);
                PdhCollectQueryData(_query);   // rates need two samples: this is the first
            }
            _gpuName = GpuName();
        }

        double cpu = 0, gpu = 0;
        if (_query != IntPtr.Zero && PdhCollectQueryData(_query) == 0)
        {
            if (_cpu != IntPtr.Zero && PdhGetFormattedCounterValue(_cpu, PDH_FMT_DOUBLE | PDH_FMT_NOCAP100, out _, out var v) == 0 && v.CStatus == 0)
                cpu = v.Value;
            if (_gpu != IntPtr.Zero) gpu = SumArray(_gpu);
        }

        var mem = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        GlobalMemoryStatusEx(ref mem);
        double total = mem.ullTotalPhys / 1073741824.0, avail = mem.ullAvailPhys / 1073741824.0;

        Last = new Snapshot(Math.Clamp(cpu, 0, 100), Math.Clamp(gpu, 0, 100), mem.dwMemoryLoad, total - avail, total, _gpuName);
        return Last;
    }

    /// <summary>Sum of all instances of a wildcard counter (every 3D engine of every process).</summary>
    private static double SumArray(IntPtr counter)
    {
        uint size = 0;
        int r = PdhGetFormattedCounterArray(counter, PDH_FMT_DOUBLE | PDH_FMT_NOCAP100, ref size, out var count, IntPtr.Zero);
        if (r != PDH_MORE_DATA || size == 0) return 0;
        var buf = Marshal.AllocHGlobal((int)size);
        try
        {
            if (PdhGetFormattedCounterArray(counter, PDH_FMT_DOUBLE | PDH_FMT_NOCAP100, ref size, out count, buf) != 0) return 0;
            double sum = 0;
            int item = Marshal.SizeOf<PDH_FMT_COUNTERVALUE_ITEM>();
            for (int i = 0; i < count; i++)
            {
                var it = Marshal.PtrToStructure<PDH_FMT_COUNTERVALUE_ITEM>(buf + i * item);
                if (it.Value.CStatus == 0) sum += it.Value.Value;
            }
            return sum;
        }
        finally { Marshal.FreeHGlobal(buf); }
    }

/// <summary>How busy the graphics card is for one process: all its engines, % of one engine, since the last sample.</summary>
    public sealed class GpuMeter : IDisposable
    {
        private IntPtr _query, _counter;
        private readonly object _lock = new();   // closed while a sample runs on another thread

        public GpuMeter(int pid)
        {
            if (PdhOpenQuery(null, IntPtr.Zero, out _query) != 0) { _query = IntPtr.Zero; return; }
            if (PdhAddEnglishCounter(_query, $@"\GPU Engine(pid_{pid}_*)\Utilization Percentage", IntPtr.Zero, out _counter) != 0) _counter = IntPtr.Zero;
            else PdhCollectQueryData(_query);
        }

        /// <summary>NaN when Windows has no such counters. Slow (tens of ms): call it off the UI thread, one call at a time.</summary>
        public double Sample()
        {
            lock (_lock)
            {
                if (_counter == IntPtr.Zero) return double.NaN;
                PdhCollectQueryData(_query);
                return SumArray(_counter);
            }
        }

        public void Dispose()
        {
            lock (_lock)
            {
                if (_query != IntPtr.Zero) PdhCloseQuery(_query);
                _query = _counter = IntPtr.Zero;
            }
        }
    }

#if DEBUG
    /// <summary>Tests: how busy the graphics card was for one process over <paramref name="ms"/> (all its engines, % of one engine).</summary>
    public static async Task<double> GpuOf(int pid, int ms)
    {
        if (PdhOpenQuery(null, IntPtr.Zero, out var q) != 0) return double.NaN;
        try
        {
            if (PdhAddEnglishCounter(q, $@"\GPU Engine(pid_{pid}_*)\Utilization Percentage", IntPtr.Zero, out var c) != 0) return double.NaN;
            await Task.Run(() => PdhCollectQueryData(q));
            await Task.Delay(ms);
            await Task.Run(() => PdhCollectQueryData(q));
            return SumArray(c);
        }
        finally { PdhCloseQuery(q); }
    }
#endif

    private static string GpuName() => ShortGpuName(Native.GraphicsCards().FirstOrDefault() ?? "");

    /// <summary>
    /// The part of a card's name that tells it: "NVIDIA GeForce RTX 4060 Laptop GPU" → "RTX 4060", "AMD Radeon RX 5700 XT"
    /// → "RX 5700 XT", "Intel(R) UHD Graphics 770" → "UHD 770", "AMD Radeon(TM) Graphics" → "Radeon".
    /// </summary>
    public static string ShortGpuName(string full)
    {
        var s = System.Text.RegularExpressions.Regex.Replace(full, @"\((R|TM|C)\)|®|™", " ", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        string[] noise = ["NVIDIA", "AMD", "ATI", "Intel", "GeForce", "Graphics", "Laptop", "GPU", "Mobile", "Series", "Adapter", "Family"];
        var words = s.Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(w => !noise.Contains(w, StringComparer.OrdinalIgnoreCase)).ToList();
        // "Radeon RX 5700 XT": RX says it already; a Radeon with no model left keeps its family's name
        if (words.Count > 1 && words[0].Equals("Radeon", StringComparison.OrdinalIgnoreCase) && words[1].StartsWith("RX", StringComparison.OrdinalIgnoreCase)) words.RemoveAt(0);
        var shortName = string.Join(' ', words);
        return shortName.Length > 0 ? shortName : full.Trim();
    }

    public void Dispose()
    {
        if (_query != IntPtr.Zero) PdhCloseQuery(_query);
        _query = IntPtr.Zero;
    }

    // ------------------------------------------------------------------ PDH

    private const uint PDH_FMT_DOUBLE = 0x00000200, PDH_FMT_NOCAP100 = 0x00008000;
    private const int PDH_MORE_DATA = unchecked((int)0x800007D2);

    [StructLayout(LayoutKind.Sequential)]
    private struct PDH_FMT_COUNTERVALUE { public uint CStatus; public double Value; }

    [StructLayout(LayoutKind.Sequential)]
    private struct PDH_FMT_COUNTERVALUE_ITEM { public IntPtr Name; public PDH_FMT_COUNTERVALUE Value; }

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] private static extern int PdhOpenQuery(string? source, IntPtr user, out IntPtr query);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] private static extern int PdhAddEnglishCounter(IntPtr query, string path, IntPtr user, out IntPtr counter);
    [DllImport("pdh.dll")] private static extern int PdhCollectQueryData(IntPtr query);
    [DllImport("pdh.dll")] private static extern int PdhGetFormattedCounterValue(IntPtr counter, uint format, out uint type, out PDH_FMT_COUNTERVALUE value);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] private static extern int PdhGetFormattedCounterArray(IntPtr counter, uint format, ref uint size, out uint count, IntPtr buffer);
    [DllImport("pdh.dll")] private static extern int PdhCloseQuery(IntPtr query);

    [StructLayout(LayoutKind.Sequential)]
    private struct MEMORYSTATUSEX
    {
        public uint dwLength, dwMemoryLoad;
        public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile, ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll")] private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX m);
}
