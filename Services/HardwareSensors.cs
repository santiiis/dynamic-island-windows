using System.Diagnostics;
using System.Text.RegularExpressions;

namespace DynamicIsland.Services;

/// <summary>
/// Temperatures and fans. The graphics card's come from Windows itself (the driver's figures Task Manager shows,
/// no rights needed). The processor's and the board's fans Windows doesn't give without a driver of its own, which
/// Atoll doesn't install: they are read from LibreHardwareMonitor or OpenHardwareMonitor when one of them runs (their
/// readings are published through WMI). Read off the UI thread.
/// </summary>
public static class HardwareSensors
{
    public sealed record Reading(double? CpuTemp, int? CpuFan, double? GpuTemp, int? GpuFan, bool FromMonitorApp);

    private static DateTime _lookForAppAt;
    private static string? _appNamespace;

    public static Reading Read()
    {
        var (gpuTemp, gpuFan) = GpuSensor.Read();
        double? cpuTemp = null;
        int? cpuFan = null;
        bool fromApp = false;
        if (MonitorApp() is { } ns)
        {
            try
            {
                var sensors = Query(ns);
                fromApp = sensors.Count > 0;
                cpuTemp = CpuTemperature(sensors);
                cpuFan = CpuFanSpeed(sensors);
                // the app knows the card's fans even where the driver says nothing
                if (gpuFan is null or 0 && GpuFanSpeed(sensors) is { } f) gpuFan = f;
                gpuTemp ??= sensors.Where(s => s.Type == "Temperature" && IsGpu(s.Parent)).Select(s => (double?)s.Value).Max();
            }
            catch (Exception e)
            {
                Log.Write("sensors: " + ns + ": " + e.GetType().Name + ": " + e.Message);
                _appNamespace = null;
                _lookForAppAt = DateTime.UtcNow.AddSeconds(30);
            }
        }
        return new Reading(cpuTemp, cpuFan, gpuTemp, gpuFan, fromApp);
    }

    /// <summary>The WMI namespace of a running hardware monitor (looked for every 30 s while none runs).</summary>
    private static string? MonitorApp()
    {
        if (_appNamespace != null)
        {
            if (Running(_appNamespace == @"root\LibreHardwareMonitor" ? "LibreHardwareMonitor" : "OpenHardwareMonitor")) return _appNamespace;
            _appNamespace = null;
        }
        if (DateTime.UtcNow < _lookForAppAt) return null;
        _lookForAppAt = DateTime.UtcNow.AddSeconds(30);
        if (Running("LibreHardwareMonitor")) _appNamespace = @"root\LibreHardwareMonitor";
        else if (Running("OpenHardwareMonitor")) _appNamespace = @"root\OpenHardwareMonitor";
        return _appNamespace;
    }

    private static bool Running(string name)
    {
        var all = Process.GetProcessesByName(name);
        foreach (var p in all) p.Dispose();
        return all.Length > 0;
    }

    public sealed record Sensor(string Name, string Type, string Parent, float Value);

    private static List<Sensor> Query(string ns)
    {
        // WMI through its scripting object: no extra package for one query every couple of seconds
        var type = Type.GetTypeFromProgID("WbemScripting.SWbemLocator") ?? throw new InvalidOperationException("no WMI");
        dynamic locator = Activator.CreateInstance(type)!;
        dynamic service = locator.ConnectServer(".", ns);
        dynamic items = service.ExecQuery("SELECT Name, SensorType, Parent, Value FROM Sensor WHERE SensorType = 'Temperature' OR SensorType = 'Fan'");
        var list = new List<Sensor>();
        foreach (dynamic s in items)
            list.Add(new Sensor((string)(s.Name ?? ""), (string)(s.SensorType ?? ""), (string)(s.Parent ?? ""), Convert.ToSingle(s.Value ?? 0f)));
        return list;
    }

    private static bool IsCpu(string parent) => parent.Contains("cpu", StringComparison.OrdinalIgnoreCase);
    private static bool IsGpu(string parent) => parent.Contains("gpu", StringComparison.OrdinalIgnoreCase);

    /// <summary>The processor's temperature: its package (Intel), Tctl/Tdie (AMD), else the hottest core.</summary>
    public static double? CpuTemperature(IReadOnlyList<Sensor> sensors)
    {
        var cpu = sensors.Where(s => s.Type == "Temperature" && IsCpu(s.Parent) && s.Value is > 5 and < 125).ToList();
        if (cpu.Count == 0) return null;
        var main = cpu.FirstOrDefault(s => Regex.IsMatch(s.Name, "package|tctl|tdie", RegexOptions.IgnoreCase));
        return main?.Value ?? cpu.Max(s => s.Value);
    }

    /// <summary>The processor's fan on the board: the one named for it, else the first one turning.</summary>
    public static int? CpuFanSpeed(IReadOnlyList<Sensor> sensors)
    {
        var fans = sensors.Where(s => s.Type == "Fan" && !IsGpu(s.Parent) && s.Value >= 0).ToList();
        var cpu = fans.FirstOrDefault(s => s.Name.Contains("CPU", StringComparison.OrdinalIgnoreCase));
        var any = cpu ?? fans.FirstOrDefault(s => s.Value > 0);
        return any == null ? null : (int)Math.Round(any.Value);
    }

    public static int? GpuFanSpeed(IReadOnlyList<Sensor> sensors)
    {
        var fan = sensors.Where(s => s.Type == "Fan" && IsGpu(s.Parent)).OrderByDescending(s => s.Value).FirstOrDefault();
        return fan == null ? null : (int)Math.Round(fan.Value);
    }
}
