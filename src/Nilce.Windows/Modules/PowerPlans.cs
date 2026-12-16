using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Cryptography;

namespace Nilce.Windows.Modules;

public sealed record PowerPlan(Guid Id, string Name, bool Active);

/// <summary>Reads and switches Windows power plans through the PowrProf API (no command line involved).</summary>
[SupportedOSPlatform("windows")]
public static class PowerPlans
{
    public static readonly Guid Balanced = new("381b4222-f694-41f0-9685-ff5bb260df2e");
    public static readonly Guid HighPerformance = new("8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c");
    public static readonly Guid PowerSaver = new("a1841308-3541-4fab-bc81-f71556f20b4a");

    [DllImport("powrprof.dll")] private static extern uint PowerGetActiveScheme(IntPtr userRoot, out IntPtr activePolicyGuid);
    [DllImport("powrprof.dll")] private static extern uint PowerSetActiveScheme(IntPtr userRoot, ref Guid schemeGuid);
    [DllImport("powrprof.dll")] private static extern uint PowerEnumerate(IntPtr rootKey, IntPtr scheme, IntPtr subgroup, uint flags, uint index, IntPtr buffer, ref uint bufferSize);
    [DllImport("powrprof.dll")] private static extern uint PowerReadFriendlyName(IntPtr rootKey, ref Guid scheme, IntPtr subgroup, IntPtr setting, IntPtr buffer, ref uint bufferSize);
    [DllImport("kernel32.dll")] private static extern IntPtr LocalFree(IntPtr hMem);

    private const uint ACCESS_SCHEME = 16;

    public static Guid? Active()
    {
        if (PowerGetActiveScheme(IntPtr.Zero, out var p) != 0) return null;
        try { return Marshal.PtrToStructure<Guid>(p); } finally { LocalFree(p); }
    }

    public static IReadOnlyList<PowerPlan> List()
    {
        var active = Active();
        var plans = new List<PowerPlan>();
        for (uint i = 0; ; i++)
        {
            uint size = (uint)Marshal.SizeOf<Guid>();
            IntPtr buf = Marshal.AllocHGlobal((int)size);
            try
            {
                uint rc = PowerEnumerate(IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, ACCESS_SCHEME, i, buf, ref size);
                if (rc != 0) break; // ERROR_NO_MORE_ITEMS
                var guid = Marshal.PtrToStructure<Guid>(buf);
                plans.Add(new PowerPlan(guid, FriendlyName(guid), active == guid));
            }
            finally { Marshal.FreeHGlobal(buf); }
        }
        return plans;
    }

    private static string FriendlyName(Guid g)
    {
        uint size = 0;
        PowerReadFriendlyName(IntPtr.Zero, ref g, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, ref size);
        if (size == 0) return g.ToString();
        IntPtr buf = Marshal.AllocHGlobal((int)size);
        try
        {
            return PowerReadFriendlyName(IntPtr.Zero, ref g, IntPtr.Zero, IntPtr.Zero, buf, ref size) == 0 ? Marshal.PtrToStringUni(buf) ?? g.ToString() : g.ToString();
        }
        finally { Marshal.FreeHGlobal(buf); }
    }

    /// <summary>Switches plan and verifies Windows reports it as active. Returns null on success.</summary>
    public static string? Activate(Guid id)
    {
        uint rc = PowerSetActiveScheme(IntPtr.Zero, ref id);
        if (rc != 0) return $"Windows refused the change (code {rc}). The plan may not exist on this computer.";
        return Active() == id ? null : "Windows did not report the new plan as active.";
    }

    /// <summary>
    /// A fixed, repeatable CPU workload (SHA-256 over a memory buffer, one thread per core for ~2 s).
    /// Returns MB/s. Used to measure whether a setting actually changed performance; it is not a general benchmark.
    /// </summary>
    public static double MeasureCpuThroughputMBps(TimeSpan duration)
    {
        long total = 0;
        var sw = Stopwatch.StartNew();
        var data = new byte[4 * 1024 * 1024];
        new Random(42).NextBytes(data);
        Parallel.For(0, Environment.ProcessorCount, _ =>
        {
            using var sha = SHA256.Create();
            long local = 0;
            while (sw.Elapsed < duration) { sha.ComputeHash(data); local += data.Length; }
            Interlocked.Add(ref total, local);
        });
        return total / 1048576.0 / sw.Elapsed.TotalSeconds;
    }
}
