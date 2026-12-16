using System.Text.RegularExpressions;

namespace Nilce.Core.Updates;

public sealed record AppUpdate(string Name, string Id, string Current, string Available);

/// <summary>Parses the table printed by "winget upgrade". Only real rows from winget's own output are returned.</summary>
public static class WingetParser
{
    private static readonly Regex SafeId = new(@"^[A-Za-z0-9][A-Za-z0-9._+\-]{0,127}$", RegexOptions.Compiled);

    /// <summary>Package ids are passed on a command line, so only plain ids are accepted.</summary>
    public static bool IsSafeId(string? id) => id is not null && SafeId.IsMatch(id);

    public static IReadOnlyList<AppUpdate> ParseUpgradeTable(string output)
    {
        var result = new List<AppUpdate>();
        var lines = output.Replace("\r", "").Split('\n');
        int header = -1;
        for (int i = 0; i < lines.Length - 1; i++)
        {
            if (lines[i].Contains("Name") && lines[i].Contains("Id") && lines[i].Contains("Version") && lines[i + 1].TrimStart().StartsWith("---"))
            { header = i; break; }
        }
        if (header < 0) return result;

        string h = lines[header];
        int idCol = h.IndexOf("Id", StringComparison.Ordinal);
        int verCol = h.IndexOf("Version", StringComparison.Ordinal);
        int availCol = h.IndexOf("Available", StringComparison.Ordinal);
        if (idCol <= 0 || verCol <= idCol || availCol <= verCol) return result;

        for (int i = header + 2; i < lines.Length; i++)
        {
            string line = lines[i];
            if (line.Length <= availCol) continue; // footer such as "3 upgrades available."
            string name = line[..idCol].Trim();
            string id = line[idCol..verCol].Trim();
            string cur = line[verCol..availCol].Trim();
            string avail = line[availCol..].Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";
            if (name.Length == 0 || !IsSafeId(id) || avail.Length == 0) continue;
            result.Add(new AppUpdate(name, id, cur, avail));
        }
        return result;
    }
}
