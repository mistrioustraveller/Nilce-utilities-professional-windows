using System.Management;
using System.Runtime.Versioning;

namespace Nilce.Windows.Modules;

public sealed record HardwareRow(string Category, string Name, string Detail);

/// <summary>Read-only hardware inventory from WMI. Items Windows does not report are simply absent, never guessed.</summary>
[SupportedOSPlatform("windows")]
public static class HardwareInventory
{
    public static IReadOnlyList<HardwareRow> Read()
    {
        var rows = new List<HardwareRow>();
        Query(rows, "Processor", "SELECT Name, Manufacturer, NumberOfCores, NumberOfLogicalProcessors, MaxClockSpeed FROM Win32_Processor",
            m => (S(m, "Name"), $"{S(m, "Manufacturer")}, {S(m, "NumberOfCores")} cores, {S(m, "NumberOfLogicalProcessors")} threads, {Convert.ToDouble(m["MaxClockSpeed"] ?? 0) / 1000:0.0} GHz max"));
        Query(rows, "Memory", "SELECT Manufacturer, PartNumber, Capacity, Speed, DeviceLocator FROM Win32_PhysicalMemory",
            m => ($"{S(m, "DeviceLocator")} {Convert.ToInt64(m["Capacity"] ?? 0L) / 1073741824} GB", $"{S(m, "Manufacturer")} {S(m, "PartNumber")} {S(m, "Speed")} MHz".Trim()));
        Query(rows, "Graphics", "SELECT Name, AdapterRAM, DriverVersion FROM Win32_VideoController",
            m => (S(m, "Name"), $"Driver {S(m, "DriverVersion")}"));
        Query(rows, "Motherboard", "SELECT Manufacturer, Product FROM Win32_BaseBoard", m => ($"{S(m, "Manufacturer")} {S(m, "Product")}", ""));
        Query(rows, "BIOS / UEFI", "SELECT Manufacturer, SMBIOSBIOSVersion, ReleaseDate FROM Win32_BIOS",
            m => ($"{S(m, "Manufacturer")} {S(m, "SMBIOSBIOSVersion")}", $"Released {FormatDate(m["ReleaseDate"] as string)}"));
        Query(rows, "Storage", "SELECT Model, Size, InterfaceType, MediaType FROM Win32_DiskDrive",
            m => (S(m, "Model"), $"{Convert.ToInt64(m["Size"] ?? 0L) / 1_000_000_000} GB, {S(m, "InterfaceType")}"));
        Query(rows, "Network adapter", "SELECT Name, MACAddress FROM Win32_NetworkAdapter WHERE PhysicalAdapter = TRUE", m => (S(m, "Name"), S(m, "MACAddress")));
        Query(rows, "Audio", "SELECT Name, Status FROM Win32_SoundDevice", m => (S(m, "Name"), S(m, "Status")));
        Query(rows, "USB controller / device", "SELECT Name FROM Win32_PnPEntity WHERE PNPClass = 'USB' AND Present = TRUE", m => (S(m, "Name"), ""));
        Query(rows, "Battery", "SELECT Name, EstimatedChargeRemaining, BatteryStatus FROM Win32_Battery", m => (S(m, "Name"), $"{S(m, "EstimatedChargeRemaining")}% charge"));
        Query(rows, "Monitor", "SELECT Name, ScreenWidth, ScreenHeight FROM Win32_DesktopMonitor", m => (S(m, "Name"), $"{S(m, "ScreenWidth")}x{S(m, "ScreenHeight")}"));
        return rows;
    }

    private static string S(ManagementBaseObject m, string p) => m[p]?.ToString()?.Trim() ?? "";

    private static string FormatDate(string? dmtf)
    {
        try { return dmtf is null ? "unknown" : ManagementDateTimeConverter.ToDateTime(dmtf).ToString("yyyy-MM-dd"); } catch { return "unknown"; }
    }

    private static void Query(List<HardwareRow> rows, string category, string wql, Func<ManagementObject, (string Name, string Detail)> map)
    {
        try
        {
            using var s = new ManagementObjectSearcher(wql);
            foreach (ManagementObject m in s.Get())
                using (m)
                {
                    var (n, d) = map(m);
                    if (!string.IsNullOrWhiteSpace(n)) rows.Add(new HardwareRow(category, n, d));
                }
        }
        catch (Exception ex)
        {
            rows.Add(new HardwareRow(category, "Unavailable", ex.Message));
        }
    }
}
