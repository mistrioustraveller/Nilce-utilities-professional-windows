using System.Management;
using System.Runtime.Versioning;

namespace Nilce.Windows.Modules;

[SupportedOSPlatform("windows")]
public static class RestorePoint
{
    /// <summary>Creates a System Restore point through WMI (needs administrator rights). Returns null on success or an explanation.</summary>
    public static string? Create(string description)
    {
        try
        {
            using var cls = new ManagementClass(new ManagementScope(@"\\.\root\default"), new ManagementPath("SystemRestore"), null);
            using var p = cls.GetMethodParameters("CreateRestorePoint");
            p["Description"] = description;
            p["RestorePointType"] = 12; // MODIFY_SETTINGS
            p["EventType"] = 100;       // BEGIN_SYSTEM_CHANGE
            using var r = cls.InvokeMethod("CreateRestorePoint", p, null);
            uint code = Convert.ToUInt32(r?["ReturnValue"] ?? 1u);
            return code == 0 ? null : $"Windows returned code {code}. System Protection may be turned off, or a restore point was already created in the last 24 hours.";
        }
        catch (ManagementException ex) when (ex.ErrorCode == ManagementStatus.AccessDenied) { return "Creating a restore point needs administrator rights."; }
        catch (Exception ex) { return ex.Message; }
    }
}
