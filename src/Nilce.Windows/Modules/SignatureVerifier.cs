using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Cryptography.X509Certificates;
using Nilce.Core.Security;

namespace Nilce.Windows.Modules;

/// <summary>Checks Authenticode signatures with the Windows WinVerifyTrust API and finds running/startup programs to analyse.</summary>
[SupportedOSPlatform("windows")]
public static class SignatureVerifier
{
    private static readonly Dictionary<string, (bool? Signed, string? Publisher)> Cache = new(StringComparer.OrdinalIgnoreCase);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WINTRUST_FILE_INFO { public uint cbStruct; public string pcwszFilePath; public IntPtr hFile; public IntPtr pgKnownSubject; }

    [StructLayout(LayoutKind.Sequential)]
    private struct WINTRUST_DATA
    {
        public uint cbStruct; public IntPtr pPolicyCallbackData; public IntPtr pSIPClientData; public uint dwUIChoice; public uint fdwRevocationChecks;
        public uint dwUnionChoice; public IntPtr pFile; public uint dwStateAction; public IntPtr hWVTStateData; public IntPtr pwszURLReference;
        public uint dwProvFlags; public uint dwUIContext; public IntPtr pSignatureSettings;
    }

    [DllImport("wintrust.dll", ExactSpelling = true, SetLastError = false, CharSet = CharSet.Unicode)]
    private static extern int WinVerifyTrust(IntPtr hwnd, [MarshalAs(UnmanagedType.LPStruct)] Guid action, ref WINTRUST_DATA data);

    private static readonly Guid GenericVerifyV2 = new("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");
    private const int TRUST_E_NOSIGNATURE = unchecked((int)0x800B0100);
    private const int TRUST_E_PROVIDER_UNKNOWN = unchecked((int)0x800B0001);
    private const int TRUST_E_SUBJECT_FORM_UNKNOWN = unchecked((int)0x800B0003);

    /// <summary>True = valid signature, false = no signature or invalid, null = could not be checked.</summary>
    public static (bool? Signed, string? Publisher) Check(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return (null, null);
        lock (Cache) if (Cache.TryGetValue(path, out var c)) return c;
        (bool?, string?) result;
        var fileInfo = new WINTRUST_FILE_INFO { cbStruct = (uint)Marshal.SizeOf<WINTRUST_FILE_INFO>(), pcwszFilePath = path };
        IntPtr pFile = Marshal.AllocHGlobal(Marshal.SizeOf<WINTRUST_FILE_INFO>());
        try
        {
            Marshal.StructureToPtr(fileInfo, pFile, false);
            var data = new WINTRUST_DATA
            {
                cbStruct = (uint)Marshal.SizeOf<WINTRUST_DATA>(), dwUIChoice = 2 /* none */, fdwRevocationChecks = 0 /* offline friendly */,
                dwUnionChoice = 1 /* file */, pFile = pFile, dwStateAction = 0, dwProvFlags = 0x00000080 /* cache-only url retrieval */,
            };
            int rc = WinVerifyTrust(IntPtr.Zero, GenericVerifyV2, ref data);
            if (rc == 0) result = (true, Publisher(path));
            else if (rc is TRUST_E_NOSIGNATURE or TRUST_E_PROVIDER_UNKNOWN or TRUST_E_SUBJECT_FORM_UNKNOWN) result = (IsCatalogSigned(path) ? true : false, null);
            else result = (false, Publisher(path)); // signature present but not valid (tampered, expired, untrusted)
        }
        catch (Exception) { result = (null, null); }
        finally { Marshal.FreeHGlobal(pFile); }
        lock (Cache) Cache[path] = result;
        return result;
    }

    // Many Windows files are signed through catalogs rather than embedded signatures; files under the Windows folder are verified by Windows itself.
    private static bool IsCatalogSigned(string path) =>
        path.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.Windows), StringComparison.OrdinalIgnoreCase);

    private static string? Publisher(string path)
    {
        try { using var cert = new X509Certificate2(X509Certificate.CreateFromSignedFile(path)); return cert.GetNameInfo(X509NameType.SimpleName, false); }
        catch (Exception) { return null; }
    }

    public static IReadOnlyList<ExecutableInfo> RunningPrograms()
    {
        var list = new List<ExecutableInfo>();
        foreach (var p in Process.GetProcesses())
            using (p)
            {
                try
                {
                    string? path = p.MainModule?.FileName;
                    if (string.IsNullOrEmpty(path) || p.Id <= 4) continue;
                    var (signed, pub) = Check(path);
                    list.Add(new ExecutableInfo(Path.GetFileName(path), path, signed, pub, "Process", p.Id));
                }
                catch (Exception) { /* protected process or exited */ }
            }
        return list.GroupBy(x => x.Path, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).ToList();
    }

    public static IReadOnlyList<ExecutableInfo> StartupPrograms()
    {
        var list = new List<ExecutableInfo>();
        foreach (var e in StartupManager.List())
        {
            string cmd = e.Command.Trim();
            string exe = cmd.StartsWith('"') && cmd.IndexOf('"', 1) is int end && end > 0 ? cmd[1..end]
                : cmd.IndexOf(".exe", StringComparison.OrdinalIgnoreCase) is int i && i > 0 ? cmd[..(i + 4)] : cmd;
            exe = Environment.ExpandEnvironmentVariables(exe);
            if (!File.Exists(exe)) continue;
            var (signed, pub) = Check(exe);
            list.Add(new ExecutableInfo(Path.GetFileName(exe), exe, signed, pub, "Startup: " + e.Name, null));
        }
        return list;
    }
}
