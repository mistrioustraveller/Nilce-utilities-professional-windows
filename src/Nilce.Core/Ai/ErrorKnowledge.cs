using System.Text.RegularExpressions;

namespace Nilce.Core.Ai;

public sealed record KnownError(string Code, string Name, string Meaning, string[] LikelyCauses, string[] SuggestedActions);

/// <summary>Offline knowledge base of common Windows stop codes and errors. Used for typed questions and for text read from screenshots.</summary>
public static class ErrorKnowledge
{
    public static readonly IReadOnlyList<KnownError> All = new KnownError[]
    {
        new("0x0000007B", "INACCESSIBLE_BOOT_DEVICE", "Windows could not read the drive it boots from.", new[] { "Storage driver or controller mode change (AHCI/RAID)", "Damaged file system or failing disk", "Corrupt boot configuration" }, new[] { "nav:repair", "nav:hardware" }),
        new("0x000000EF", "CRITICAL_PROCESS_DIED", "A process Windows needs to run stopped unexpectedly.", new[] { "Corrupted system files", "A faulty driver or recent update", "Failing disk or memory" }, new[] { "nav:repair" }),
        new("0x0000000A", "IRQL_NOT_LESS_OR_EQUAL", "A driver or the kernel touched memory it should not have.", new[] { "A faulty or outdated device driver", "Faulty RAM", "Incompatible recent software" }, new[] { "nav:hardware", "nav:repair" }),
        new("0x000000D1", "DRIVER_IRQL_NOT_LESS_OR_EQUAL", "A device driver used memory at the wrong time.", new[] { "A recently installed or outdated driver", "Network or graphics driver problems" }, new[] { "nav:apps", "nav:repair" }),
        new("0x0000003B", "SYSTEM_SERVICE_EXCEPTION", "An error occurred while running a system service or driver.", new[] { "Graphics or antivirus driver conflict", "Corrupted system files" }, new[] { "nav:repair" }),
        new("0x00000050", "PAGE_FAULT_IN_NONPAGED_AREA", "Windows asked for memory that is not there.", new[] { "Faulty RAM", "Faulty driver or disk problem" }, new[] { "nav:hardware", "nav:repair" }),
        new("0x0000001E", "KMODE_EXCEPTION_NOT_HANDLED", "Kernel-mode code raised an error nothing handled.", new[] { "Faulty driver", "Hardware problems" }, new[] { "nav:repair" }),
        new("0x00000124", "WHEA_UNCORRECTABLE_ERROR", "The hardware reported a fatal error.", new[] { "Overheating or unstable overclock", "Failing CPU, RAM or power supply" }, new[] { "nav:hardware" }),
        new("0x0000009F", "DRIVER_POWER_STATE_FAILURE", "A driver did not handle sleep or wake correctly.", new[] { "Outdated chipset, USB or graphics driver", "Power settings" }, new[] { "nav:performance", "nav:apps" }),
        new("0x00000133", "DPC_WATCHDOG_VIOLATION", "A driver took too long to respond.", new[] { "Outdated SSD firmware or storage driver", "Faulty driver" }, new[] { "nav:hardware", "nav:repair" }),
        new("0x80070005", "Access denied", "Windows or a program was refused permission.", new[] { "Not running as administrator", "Security software or file permissions" }, new[] { "nav:repair" }),
        new("0x80070057", "Invalid parameter", "A setting or file passed to Windows was not valid.", new[] { "Corrupted update cache", "Damaged system files" }, new[] { "nav:repair" }),
        new("0x800F0922", "Windows Update install failure", "An update could not be installed.", new[] { "Low space on the system or recovery partition", "Damaged component store" }, new[] { "nav:cleanup", "nav:repair" }),
        new("0x80070422", "Service not running", "A required Windows service, often Windows Update, is disabled.", new[] { "Service disabled or stopped" }, new[] { "nav:repair" }),
        new("0xC000021A", "STATUS_SYSTEM_PROCESS_TERMINATED", "A core Windows process stopped, so Windows shut down.", new[] { "Corrupted system files or registry", "Mismatched files after a failed update" }, new[] { "nav:repair" }),
        new("0x0000007E", "SYSTEM_THREAD_EXCEPTION_NOT_HANDLED", "A system thread raised an error nothing handled.", new[] { "Faulty driver, often graphics" }, new[] { "nav:apps", "nav:repair" }),
    };

    private static readonly Regex CodeRegex = new(@"0x[0-9a-fA-F]{6,8}", RegexOptions.Compiled);

    /// <summary>Finds known errors mentioned in free text (a question, or text read from a screenshot).</summary>
    public static IReadOnlyList<KnownError> Find(string text)
    {
        var found = new List<KnownError>();
        string upper = text.ToUpperInvariant();
        foreach (var e in All)
        {
            bool nameHit = upper.Contains(e.Name.ToUpperInvariant().Replace(' ', '_')) || upper.Contains(e.Name.ToUpperInvariant());
            bool codeHit = false;
            foreach (Match m in CodeRegex.Matches(text))
                if (Normalize(m.Value) == Normalize(e.Code)) codeHit = true;
            if (nameHit || codeHit) found.Add(e);
        }
        return found;
    }

    private static string Normalize(string code) => code.ToLowerInvariant().Replace("0x", "").TrimStart('0');
}
