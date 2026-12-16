using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Win32;
using Nilce.Core;
using Nilce.Core.Security;

namespace Nilce.Windows.Modules;

public sealed record QuarantineItem(string Id, string OriginalPath, string Sha256, DateTime At);

/// <summary>Gathers the evidence the AI guard analyses, and carries out its (reversible) repairs.</summary>
[SupportedOSPlatform("windows")]
public static class GuardCollector
{
    public static string HostsPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "drivers", "etc", "hosts");
    private const string InternetKey = @"Software\Microsoft\Windows\CurrentVersion\Internet Settings";

    public static async Task<GuardInput> CollectAsync(bool? defenderRealTime, CancellationToken ct)
    {
        var programs = await Task.Run(() => SignatureVerifier.RunningPrograms().Concat(SignatureVerifier.StartupPrograms()).Select(ThreatHeuristics.Analyze).ToList(), ct).ConfigureAwait(false);
        var hosts = ReadHosts();
        var (en, server, pac) = ReadProxy();
        var tasks = await ReadTasksAsync(ct).ConfigureAwait(false);
        var services = ReadServices();
        int active = DefenderActions.ThreatHistory().Count(t => t.Active);
        return new GuardInput(programs, hosts, en, server, pac, tasks, services, defenderRealTime, active);
    }

    public static IReadOnlyList<string> ReadHosts()
    {
        try { return File.Exists(HostsPath) ? File.ReadAllLines(HostsPath) : Array.Empty<string>(); }
        catch (Exception ex) { Log.Warn("Could not read the hosts file: " + ex.Message); return Array.Empty<string>(); }
    }

    public static (bool Enabled, string? Server, string? Pac) ReadProxy()
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(InternetKey);
            return (Convert.ToInt32(k?.GetValue("ProxyEnable") ?? 0) == 1, k?.GetValue("ProxyServer") as string, k?.GetValue("AutoConfigURL") as string);
        }
        catch (Exception) { return (false, null, null); }
    }

    private static async Task<IReadOnlyList<TaskEntry>> ReadTasksAsync(CancellationToken ct)
    {
        var list = new List<TaskEntry>();
        try
        {
            var r = await new ProcessRunner().RunAsync("schtasks.exe", "/query /fo csv /v /nh", TimeSpan.FromSeconds(60), null, ct).ConfigureAwait(false);
            foreach (var line in r.Output.Replace("\r", "").Split('\n'))
            {
                var f = ParseCsv(line);
                if (f.Count > 8 && f[1].Length > 0 && f[8].Length > 0 && !f[8].StartsWith("COM handler", StringComparison.OrdinalIgnoreCase)) list.Add(new TaskEntry(f[1], f[8]));
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { Log.Warn("Could not list scheduled tasks: " + ex.Message); }
        return list.GroupBy(t => t.Name + "|" + t.Command).Select(g => g.First()).ToList();
    }

    internal static List<string> ParseCsv(string line)
    {
        var res = new List<string>(); var sb = new StringBuilder(); bool q = false;
        foreach (char c in line)
        {
            if (c == '"') q = !q;
            else if (c == ',' && !q) { res.Add(sb.ToString()); sb.Clear(); }
            else sb.Append(c);
        }
        res.Add(sb.ToString());
        return res;
    }

    private static IReadOnlyList<ServiceEntry> ReadServices()
    {
        var list = new List<ServiceEntry>();
        try
        {
            using var root = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services");
            if (root is null) return list;
            foreach (var name in root.GetSubKeyNames())
            {
                using var k = root.OpenSubKey(name);
                if (k?.GetValue("ImagePath") is string p && Convert.ToInt32(k.GetValue("Type") ?? 0) is 0x10 or 0x20 or 0x110 or 0x120)
                    list.Add(new ServiceEntry(name, Environment.ExpandEnvironmentVariables(p)));
            }
        }
        catch (Exception ex) { Log.Warn("Could not list services: " + ex.Message); }
        return list;
    }

    // ---- repairs -------------------------------------------------------------------------------------------------

    public static string ResetProxy()
    {
        try
        {
            var (en, server, pac) = ReadProxy();
            using var k = Registry.CurrentUser.OpenSubKey(InternetKey, true);
            if (k is null) return "Could not open the Windows proxy settings.";
            k.SetValue("ProxyEnable", 0, RegistryValueKind.DWord);
            if (pac is not null) k.DeleteValue("AutoConfigURL", false);
            Log.Info($"Proxy reset. Previous: enabled={en}, server={server}, pac={pac}");
            var (en2, _, pac2) = ReadProxy();
            return !en2 && pac2 is null ? $"The proxy is now off (it was {server ?? pac}). Windows applies this to new connections; restart the browser." : "Windows did not accept the change.";
        }
        catch (Exception ex) { Log.Error("Reset proxy", ex); return "Failed: " + ex.Message; }
    }

    public static (string? Error, IReadOnlyList<string> Removed) CleanHosts(bool apply)
    {
        try
        {
            var lines = File.ReadAllLines(HostsPath);
            var kept = GuardEngine.CleanHosts(lines, out var removed);
            if (!apply || removed.Count == 0) return (null, removed);
            string backup = HostsPath + ".nilce-backup-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
            File.Copy(HostsPath, backup, true);
            File.WriteAllLines(HostsPath, kept);
            Log.Info($"Hosts file cleaned; {removed.Count} lines removed; backup {backup}");
            return (null, removed);
        }
        catch (UnauthorizedAccessException) { return ("Windows refused to change the hosts file. Run NILCE as administrator.", Array.Empty<string>()); }
        catch (Exception ex) { return (ex.Message, Array.Empty<string>()); }
    }

    private static string QuarantineDir => Path.Combine(AppPaths.Root, "Quarantine");
    private static string Manifest => Path.Combine(QuarantineDir, "manifest.jsonl");

    /// <summary>Moves a file into NILCE's quarantine folder (renamed, not deleted) and records how to restore it.</summary>
    public static string Quarantine(string path)
    {
        try
        {
            if (!File.Exists(path)) return "The file no longer exists.";
            string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            if (path.StartsWith(win, StringComparison.OrdinalIgnoreCase)) return "Files inside the Windows folder are never quarantined by NILCE.";
            string pd = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
            string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
            if (path.StartsWith(Path.Combine(pd, "Microsoft"), StringComparison.OrdinalIgnoreCase) || path.StartsWith(pf, StringComparison.OrdinalIgnoreCase) || path.StartsWith(pf86, StringComparison.OrdinalIgnoreCase))
                return "NILCE does not quarantine files in Program Files or Microsoft's ProgramData folders, because they belong to installed software and Windows security. Use Defender or uninstall the program from Installed Apps.";
            if (Nilce.Core.Processes.ProcessRules.IsProtected(Path.GetFileNameWithoutExtension(path), 0)) return "This is a protected Windows program and will not be moved.";
            foreach (var p in System.Diagnostics.Process.GetProcesses())
                using (p)
                {
                    try
                    {
                        if (p.Id != Environment.ProcessId && string.Equals(p.MainModule?.FileName, path, StringComparison.OrdinalIgnoreCase)) { p.Kill(); p.WaitForExit(4000); }
                    }
                    catch (Exception) { /* not ours to end */ }
                }
            Directory.CreateDirectory(QuarantineDir);
            string hash; using (var s = File.OpenRead(path)) hash = Convert.ToHexString(SHA256.HashData(s));
            string id = Guid.NewGuid().ToString("N");
            File.Move(path, Path.Combine(QuarantineDir, id + ".nilceq"));
            File.AppendAllText(Manifest, JsonSerializer.Serialize(new QuarantineItem(id, path, hash, DateTime.Now)) + Environment.NewLine);
            Log.Info($"Quarantined {path} as {id}");
            return $"Moved to quarantine. It can be restored from the AI Security Guard screen. SHA-256: {hash[..16]}...";
        }
        catch (Exception ex) { Log.Error("Quarantine", ex); return "Could not quarantine the file: " + ex.Message; }
    }

    public static IReadOnlyList<QuarantineItem> QuarantineList()
    {
        var res = new List<QuarantineItem>();
        try
        {
            if (File.Exists(Manifest))
                foreach (var l in File.ReadAllLines(Manifest).Where(l => l.Trim().Length > 0))
                    if (JsonSerializer.Deserialize<QuarantineItem>(l) is { } it && File.Exists(Path.Combine(QuarantineDir, it.Id + ".nilceq"))) res.Add(it);
        }
        catch (Exception ex) { Log.Warn("Could not read quarantine list: " + ex.Message); }
        return res;
    }

    public static string Restore(QuarantineItem it)
    {
        try
        {
            string src = Path.Combine(QuarantineDir, it.Id + ".nilceq");
            if (!File.Exists(src)) return "The quarantined copy is gone.";
            if (File.Exists(it.OriginalPath)) return "A file already exists at the original location.";
            Directory.CreateDirectory(Path.GetDirectoryName(it.OriginalPath)!);
            File.Move(src, it.OriginalPath);
            Log.Info($"Restored {it.OriginalPath}");
            return "Restored to " + it.OriginalPath;
        }
        catch (Exception ex) { return "Could not restore: " + ex.Message; }
    }
}
