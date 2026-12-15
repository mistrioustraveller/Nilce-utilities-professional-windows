namespace Nilce.Core.Processes;

public sealed record ProcessRow(int Id, string Name, double CpuPercent, long WorkingSetBytes, string? Description, bool IsProtected);

public static class ProcessRules
{
    private static readonly HashSet<string> Protected = new(StringComparer.OrdinalIgnoreCase)
    {
        "System", "Idle", "Registry", "smss", "csrss", "wininit", "winlogon", "services", "lsass", "lsaiso", "svchost",
        "dwm", "fontdrvhost", "MsMpEng", "NisSrv", "SecurityHealthService", "Memory Compression", "explorer", "NILCE",
    };

    /// <summary>Processes that must never be ended from NILCE because Windows or security depends on them.</summary>
    public static bool IsProtected(string name, int pid) => pid <= 4 || Protected.Contains(Path.GetFileNameWithoutExtension(name));
}
