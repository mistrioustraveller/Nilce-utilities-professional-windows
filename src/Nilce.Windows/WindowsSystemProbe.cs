using System.Diagnostics;
using System.Management;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Runtime.Versioning;
using Microsoft.Win32;
using Nilce.Core;
using Nilce.Core.Models;

namespace Nilce.Windows;

/// <summary>
/// Reads real values from Windows using performance counters, WMI/CIM, Win32 APIs and the registry.
/// Anything that cannot be read is returned as Unavailable with the reason.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsSystemProbe : ISystemProbe, IDisposable
{
    private readonly PerformanceCounter? _cpu;
    private readonly string? _cpuError;
    private List<PerformanceCounter> _gpuCounters = new();
    private DateTime _gpuRefreshedAt = DateTime.MinValue;
    private string? _gpuError;
    private long _lastRx, _lastTx;
    private DateTime _lastNetAt = DateTime.MinValue;
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(5) };

    public WindowsSystemProbe()
    {
        try
        {
            // "% Processor Utility" matches Task Manager on Windows 8+; fall back to the classic counter.
            _cpu = PerformanceCounterCategory.CounterExists("% Processor Utility", "Processor Information")
                ? new PerformanceCounter("Processor Information", "% Processor Utility", "_Total", readOnly: true)
                : new PerformanceCounter("Processor", "% Processor Time", "_Total", readOnly: true);
            _cpu.NextValue(); // first sample is always 0
        }
        catch (Exception ex)
        {
            _cpuError = $"CPU performance counter unavailable: {ex.Message}";
            Log.Warn(_cpuError);
        }
    }

    public MachineInfo GetMachineInfo()
    {
        string cpuName = "Unknown processor";
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
            cpuName = (key?.GetValue("ProcessorNameString") as string)?.Trim() ?? cpuName;
        }
        catch (Exception ex) { Log.Warn($"CPU name: {ex.Message}"); }

        string osVersion = Environment.OSVersion.Version.ToString();
        string osName = System.Runtime.InteropServices.RuntimeInformation.OSDescription;
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
            var product = key?.GetValue("ProductName") as string;
            var display = key?.GetValue("DisplayVersion") as string;
            // ProductName still says "Windows 10" on Windows 11; the build number tells them apart.
            if (product is not null && Environment.OSVersion.Version.Build >= 22000)
                product = product.Replace("Windows 10", "Windows 11");
            if (product is not null) osName = display is null ? product : $"{product} {display}";
            var ubr = key?.GetValue("UBR");
            if (ubr is not null) osVersion = $"{osVersion}.{ubr}";
        }
        catch (Exception ex) { Log.Warn($"OS name: {ex.Message}"); }

        var mem = ReadMemory();
        return new MachineInfo(Environment.MachineName, osName, osVersion, cpuName, Environment.ProcessorCount,
            mem.IsAvailable ? mem.Value.TotalBytes : 0);
    }

    public LiveMetrics SampleLive() => new(
        DateTime.Now,
        ReadCpu(),
        ReadGpu(),
        ReadMemory(),
        ReadDrives(),
        ReadNetwork(),
        ReadBattery(),
        Reading<TimeSpan>.Of(TimeSpan.FromMilliseconds(Environment.TickCount64)));

    public async Task<SystemStatus> ReadStatusAsync(CancellationToken ct)
    {
        var internet = CheckInternetAsync(ct);
        var temp = Task.Run(ReadCpuTemperature, ct);
        var disks = Task.Run(ReadPhysicalDisks, ct);
        var defender = Task.Run(ReadDefender, ct);
        var firewall = Task.Run(ReadFirewall, ct);
        var startup = Task.Run(() => StartupInventory.Read(), ct);
        var restart = Task.Run(ReadRestartPending, ct);
        await Task.WhenAll(internet, temp, disks, defender, firewall, startup, restart).ConfigureAwait(false);
        return new SystemStatus(DateTime.Now, temp.Result, disks.Result, defender.Result, firewall.Result,
            internet.Result, startup.Result, restart.Result);
    }

    // ---------- live readings ----------

    private Reading<double> ReadCpu()
    {
        if (_cpu is null) return Reading<double>.Unavailable(_cpuError ?? "Unavailable");
        try { return Reading<double>.Of(Math.Clamp(_cpu.NextValue(), 0, 100)); }
        catch (Exception ex) { return Reading<double>.Unavailable(ex.Message); }
    }

    private Reading<double> ReadGpu()
    {
        try
        {
            // GPU engine instances come and go with processes, so rebuild the list periodically.
            if (DateTime.Now - _gpuRefreshedAt > TimeSpan.FromSeconds(15))
            {
                foreach (var c in _gpuCounters) c.Dispose();
                _gpuCounters = new();
                _gpuRefreshedAt = DateTime.Now;
                if (!PerformanceCounterCategory.Exists("GPU Engine"))
                {
                    _gpuError = "This Windows version or GPU driver does not publish GPU usage counters";
                }
                else
                {
                    var cat = new PerformanceCounterCategory("GPU Engine");
                    foreach (var inst in cat.GetInstanceNames().Where(n => n.EndsWith("engtype_3D", StringComparison.OrdinalIgnoreCase)))
                    {
                        var pc = new PerformanceCounter("GPU Engine", "Utilization Percentage", inst, readOnly: true);
                        pc.NextValue();
                        _gpuCounters.Add(pc);
                    }
                    _gpuError = _gpuCounters.Count == 0 ? "No GPU 3D engine counters found" : null;
                }
            }
            if (_gpuError is not null) return Reading<double>.Unavailable(_gpuError);
            double sum = 0;
            foreach (var c in _gpuCounters)
            {
                try { sum += c.NextValue(); } catch (InvalidOperationException) { /* process exited */ }
            }
            return Reading<double>.Of(Math.Clamp(sum, 0, 100));
        }
        catch (Exception ex)
        {
            return Reading<double>.Unavailable($"GPU counters unavailable: {ex.Message}");
        }
    }

    private static Reading<MemoryReading> ReadMemory()
    {
        var status = new NativeMethods.MEMORYSTATUSEX();
        if (!NativeMethods.GlobalMemoryStatusEx(status))
            return Reading<MemoryReading>.Unavailable("GlobalMemoryStatusEx failed");
        return Reading<MemoryReading>.Of(new MemoryReading(status.ullTotalPhys, status.ullAvailPhys));
    }

    private static Reading<IReadOnlyList<LogicalDriveReading>> ReadDrives()
    {
        try
        {
            string sysRoot = Path.GetPathRoot(Environment.GetFolderPath(Environment.SpecialFolder.Windows)) ?? @"C:\";
            var list = DriveInfo.GetDrives()
                .Where(d => d.DriveType == DriveType.Fixed && d.IsReady)
                .Select(d => new LogicalDriveReading(d.Name.TrimEnd('\\'), d.VolumeLabel, d.DriveFormat, d.TotalSize, d.AvailableFreeSpace,
                    string.Equals(d.Name, sysRoot, StringComparison.OrdinalIgnoreCase)))
                .ToList();
            return Reading<IReadOnlyList<LogicalDriveReading>>.Of(list);
        }
        catch (Exception ex)
        {
            return Reading<IReadOnlyList<LogicalDriveReading>>.Unavailable(ex.Message);
        }
    }

    private Reading<NetworkThroughput> ReadNetwork()
    {
        try
        {
            var nics = NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up
                            && n.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel))
                .ToList();
            long rx = 0, tx = 0;
            foreach (var n in nics)
            {
                var s = n.GetIPStatistics();
                rx += s.BytesReceived;
                tx += s.BytesSent;
            }
            var now = DateTime.Now;
            double secs = (now - _lastNetAt).TotalSeconds;
            double rxRate = 0, txRate = 0;
            if (_lastNetAt != DateTime.MinValue && secs > 0)
            {
                rxRate = Math.Max(0, (rx - _lastRx) / secs);
                txRate = Math.Max(0, (tx - _lastTx) / secs);
            }
            _lastRx = rx; _lastTx = tx; _lastNetAt = now;
            return Reading<NetworkThroughput>.Of(new NetworkThroughput(rxRate, txRate, nics.Count));
        }
        catch (Exception ex)
        {
            return Reading<NetworkThroughput>.Unavailable(ex.Message);
        }
    }

    private static Reading<BatteryReading> ReadBattery()
    {
        if (!NativeMethods.GetSystemPowerStatus(out var s))
            return Reading<BatteryReading>.Unavailable("GetSystemPowerStatus failed");
        if (s.BatteryFlag == 255)
            return Reading<BatteryReading>.Unavailable("Windows reports the battery state as unknown");
        bool present = (s.BatteryFlag & 128) == 0;
        if (!present)
            return Reading<BatteryReading>.Of(new BatteryReading(false, null, s.ACLineStatus == 1, false));
        int? pct = s.BatteryLifePercent == 255 ? null : s.BatteryLifePercent;
        return Reading<BatteryReading>.Of(new BatteryReading(true, pct, s.ACLineStatus == 1, (s.BatteryFlag & 8) != 0));
    }

    // ---------- status readings ----------

    private static async Task<Reading<bool>> CheckInternetAsync(CancellationToken ct)
    {
        if (!NetworkInterface.GetIsNetworkAvailable())
            return Reading<bool>.Of(false);
        try
        {
            // Same probe Windows itself uses for its "No internet" indicator.
            var text = await Http.GetStringAsync("http://www.msftconnecttest.com/connecttest.txt", ct).ConfigureAwait(false);
            return Reading<bool>.Of(text.StartsWith("Microsoft Connect Test", StringComparison.Ordinal));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception)
        {
            return Reading<bool>.Of(false);
        }
    }

    private static Reading<double> ReadCpuTemperature()
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(@"root\WMI", "SELECT CurrentTemperature FROM MSAcpi_ThermalZoneTemperature");
            var temps = new List<double>();
            foreach (ManagementObject mo in searcher.Get())
            {
                using (mo)
                {
                    double kelvinTenths = Convert.ToDouble(mo["CurrentTemperature"]);
                    double c = kelvinTenths / 10.0 - 273.15;
                    if (c is > 0 and < 125) temps.Add(c);
                }
            }
            return temps.Count == 0
                ? Reading<double>.Unavailable("Firmware does not expose a temperature sensor to Windows")
                : Reading<double>.Of(Math.Round(temps.Max(), 1));
        }
        catch (ManagementException ex) when (ex.ErrorCode == ManagementStatus.AccessDenied)
        {
            return Reading<double>.Unavailable("Temperature sensors need administrator rights");
        }
        catch (Exception)
        {
            return Reading<double>.Unavailable("Firmware does not expose a temperature sensor to Windows");
        }
    }

    private static Reading<IReadOnlyList<PhysicalDiskReading>> ReadPhysicalDisks()
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(@"root\Microsoft\Windows\Storage",
                "SELECT FriendlyName, MediaType, HealthStatus, OperationalStatus, Size FROM MSFT_PhysicalDisk");
            var list = new List<PhysicalDiskReading>();
            foreach (ManagementObject mo in searcher.Get())
            {
                using (mo)
                {
                    string media = Convert.ToUInt16(mo["MediaType"] ?? 0) switch { 3 => "HDD", 4 => "SSD", 5 => "SCM", _ => "disk" };
                    var health = Convert.ToUInt16(mo["HealthStatus"] ?? 5) switch
                    {
                        0 => DiskHealth.Healthy, 1 => DiskHealth.Warning, 2 => DiskHealth.Unhealthy, _ => DiskHealth.Unknown,
                    };
                    string op = "Unknown";
                    if (mo["OperationalStatus"] is ushort[] codes && codes.Length > 0)
                        op = string.Join(", ", codes.Select(OperationalStatusText));
                    list.Add(new PhysicalDiskReading((mo["FriendlyName"] as string ?? "Disk").Trim(), media, health, op,
                        Convert.ToInt64(mo["Size"] ?? 0L)));
                }
            }
            return list.Count == 0
                ? Reading<IReadOnlyList<PhysicalDiskReading>>.Unavailable("No physical disks reported by Windows Storage")
                : Reading<IReadOnlyList<PhysicalDiskReading>>.Of(list);
        }
        catch (Exception ex)
        {
            return Reading<IReadOnlyList<PhysicalDiskReading>>.Unavailable($"Storage health unavailable: {ex.Message}");
        }
    }

    private static string OperationalStatusText(ushort code) => code switch
    {
        2 => "OK", 3 => "Degraded", 5 => "Predictive failure", 6 => "Error", 10 => "Stopped", 13 => "Lost communication",
        0xD00D => "In service", 0xD010 => "Starting", 0xD012 => "Transient error", _ => $"Code {code}",
    };

    private static Reading<DefenderReading> ReadDefender()
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(@"root\Microsoft\Windows\Defender",
                "SELECT AntivirusEnabled, RealTimeProtectionEnabled, AntivirusSignatureAge, QuickScanEndTime, AMProductVersion FROM MSFT_MpComputerStatus");
            foreach (ManagementObject mo in searcher.Get())
            {
                using (mo)
                {
                    DateTime? lastQuick = null;
                    if (mo["QuickScanEndTime"] is string dmtf && dmtf.Length > 0)
                    {
                        try { lastQuick = ManagementDateTimeConverter.ToDateTime(dmtf); } catch { /* not set */ }
                    }
                    int? age = mo["AntivirusSignatureAge"] is null ? null : Convert.ToInt32(mo["AntivirusSignatureAge"]);
                    // 65535 means "never updated / unknown".
                    if (age is >= 65535) age = null;
                    return Reading<DefenderReading>.Of(new DefenderReading(
                        mo["AntivirusEnabled"] as bool?, mo["RealTimeProtectionEnabled"] as bool?, age, lastQuick,
                        mo["AMProductVersion"] as string));
                }
            }
            return Reading<DefenderReading>.Unavailable("Microsoft Defender status not reported (another antivirus may be active)");
        }
        catch (Exception ex)
        {
            return Reading<DefenderReading>.Unavailable($"Microsoft Defender status unavailable: {ex.Message}");
        }
    }

    private static Reading<FirewallReading> ReadFirewall()
    {
        try
        {
            var type = Type.GetTypeFromProgID("HNetCfg.FwPolicy2");
            if (type is null) return Reading<FirewallReading>.Unavailable("Windows Firewall API not available");
            dynamic policy = Activator.CreateInstance(type)!;
            try
            {
                // NET_FW_PROFILE2_DOMAIN = 1, PRIVATE = 2, PUBLIC = 4
                bool domain = policy.FirewallEnabled[1];
                bool priv = policy.FirewallEnabled[2];
                bool pub = policy.FirewallEnabled[4];
                return Reading<FirewallReading>.Of(new FirewallReading(domain, priv, pub));
            }
            finally
            {
                System.Runtime.InteropServices.Marshal.FinalReleaseComObject(policy);
            }
        }
        catch (Exception ex)
        {
            return Reading<FirewallReading>.Unavailable($"Firewall status unavailable: {ex.Message}");
        }
    }

    private static Reading<bool> ReadRestartPending()
    {
        try
        {
            using var wu = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired");
            using var cbs = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing\RebootPending");
            return Reading<bool>.Of(wu is not null || cbs is not null);
        }
        catch (Exception ex)
        {
            return Reading<bool>.Unavailable(ex.Message);
        }
    }

    public void Dispose()
    {
        _cpu?.Dispose();
        foreach (var c in _gpuCounters) c.Dispose();
    }
}
