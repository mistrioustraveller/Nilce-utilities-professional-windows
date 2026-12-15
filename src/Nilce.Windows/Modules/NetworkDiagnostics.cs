using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using System.Text.RegularExpressions;
using Nilce.Core.Network;
using Nilce.Core.Scanning;

namespace Nilce.Windows.Modules;

public sealed record AdapterInfo(string Name, string Type, string Status, string Ipv4, string Gateway, string Dns, string Mac, long SpeedMbps);
public sealed record WifiInfo(string Ssid, int SignalPercent, string Band, string Radio);

[SupportedOSPlatform("windows")]
public static class NetworkDiagnostics
{
    [DllImport("dnsapi.dll", EntryPoint = "DnsFlushResolverCache")]
    private static extern bool DnsFlushResolverCache();

    public static IReadOnlyList<AdapterInfo> Adapters()
    {
        var list = new List<AdapterInfo>();
        foreach (var n in NetworkInterface.GetAllNetworkInterfaces().Where(n => n.NetworkInterfaceType != NetworkInterfaceType.Loopback && n.NetworkInterfaceType != NetworkInterfaceType.Tunnel))
        {
            var props = n.GetIPProperties();
            string ip = props.UnicastAddresses.FirstOrDefault(a => a.Address.AddressFamily == AddressFamily.InterNetwork)?.Address.ToString() ?? "-";
            string gw = props.GatewayAddresses.FirstOrDefault(g => g.Address.AddressFamily == AddressFamily.InterNetwork)?.Address.ToString() ?? "-";
            string dns = string.Join(", ", props.DnsAddresses.Where(a => a.AddressFamily == AddressFamily.InterNetwork).Select(a => a.ToString()));
            list.Add(new AdapterInfo(n.Name, n.NetworkInterfaceType.ToString(), n.OperationalStatus.ToString(), ip, gw, dns.Length == 0 ? "-" : dns,
                string.Join("-", n.GetPhysicalAddress().GetAddressBytes().Select(b => b.ToString("X2"))), n.Speed > 0 ? n.Speed / 1_000_000 : 0));
        }
        return list;
    }

    public static string? DefaultGateway() =>
        NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
            .SelectMany(n => n.GetIPProperties().GatewayAddresses)
            .FirstOrDefault(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any))?.Address.ToString();

    public static async Task<LatencyStats> PingAsync(string host, int count, CancellationToken ct)
    {
        var samples = new List<double?>();
        using var ping = new Ping();
        for (int i = 0; i < count; i++)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var reply = await ping.SendPingAsync(host, 2000).ConfigureAwait(false);
                samples.Add(reply.Status == IPStatus.Success ? reply.RoundtripTime : null);
            }
            catch (PingException) { samples.Add(null); }
            await Task.Delay(200, ct).ConfigureAwait(false);
        }
        return LatencyStats.From(samples);
    }

    public static async Task<(bool Ok, double Ms, string Detail)> ResolveAsync(string host, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        try
        {
            var addrs = await Dns.GetHostAddressesAsync(host, ct).ConfigureAwait(false);
            return (addrs.Length > 0, sw.Elapsed.TotalMilliseconds, string.Join(", ", addrs.Take(2)));
        }
        catch (Exception ex) { return (false, sw.Elapsed.TotalMilliseconds, ex.Message); }
    }

    /// <summary>Reads Wi-Fi state from Windows (netsh runs hidden; its output is shown only inside NILCE).</summary>
    public static async Task<WifiInfo?> WifiAsync(CancellationToken ct)
    {
        try
        {
            var psi = new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "netsh.exe"), "wlan show interfaces")
            { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, StandardOutputEncoding = Encoding.UTF8 };
            using var p = Process.Start(psi);
            if (p is null) return null;
            string text = await p.StandardOutput.ReadToEndAsync(ct).ConfigureAwait(false);
            await p.WaitForExitAsync(ct).ConfigureAwait(false);
            string Grab(string key) => Regex.Match(text, $@"^\s*{key}\s*:\s*(.+)$", RegexOptions.Multiline | RegexOptions.IgnoreCase).Groups[1].Value.Trim();
            string ssid = Grab("SSID");
            var sig = Regex.Match(text, @"Signal\s*:\s*(\d+)\s*%", RegexOptions.IgnoreCase);
            if (ssid.Length == 0 || !sig.Success) return null;
            return new WifiInfo(ssid, int.Parse(sig.Groups[1].Value), Grab("Band"), Grab("Radio type"));
        }
        catch (Exception) { return null; }
    }

    /// <summary>Downloads a fixed amount from Cloudflare's public speed endpoint. Only called after the user chooses to run a speed test.</summary>
    public static async Task<double?> DownloadSpeedMbpsAsync(CancellationToken ct)
    {
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
            var sw = Stopwatch.StartNew();
            using var resp = await http.GetAsync("https://speed.cloudflare.com/__down?bytes=25000000", HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            resp.EnsureSuccessStatusCode();
            long total = 0; var buf = new byte[81920];
            await using var s = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            int n;
            while ((n = await s.ReadAsync(buf, ct).ConfigureAwait(false)) > 0) total += n;
            return total * 8 / 1_000_000.0 / sw.Elapsed.TotalSeconds;
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception) { return null; }
    }

    public static bool FlushDnsCacheDirect() { try { return DnsFlushResolverCache(); } catch { return false; } }

    /// <summary>Runs the standard diagnostic sequence and returns findings for display and reporting.</summary>
    public static async Task<IReadOnlyList<Finding>> DiagnoseAsync(IProgress<string>? progress, CancellationToken ct)
    {
        var f = new List<Finding>();
        progress?.Report("Reading network adapters");
        var up = Adapters().Where(a => a.Status == "Up").ToList();
        f.Add(up.Count == 0
            ? new Finding("net.adapter", ScanCategory.Network, Severity.Critical, "No active network adapter", "Windows reports no connected network adapter.", "Check cable or Wi-Fi, or enable the adapter in Windows Settings.")
            : new Finding("net.adapter", ScanCategory.Network, Severity.Healthy, $"{up.Count} active adapter(s)", string.Join("; ", up.Select(a => $"{a.Name} {a.Ipv4}"))));

        progress?.Report("Pinging the router");
        string? gw = DefaultGateway();
        if (gw is null) f.Add(new Finding("net.gateway", ScanCategory.Network, Severity.AttentionRequired, "No default gateway", "No router address is configured.", "Reconnect to the network or renew the IP address."));
        else
        {
            var s = await PingAsync(gw, 5, ct).ConfigureAwait(false);
            f.Add(Describe("net.gateway", $"Router ({gw})", s, 5, 30));
        }

        progress?.Report("Testing DNS");
        foreach (var host in new[] { "www.microsoft.com", "www.cloudflare.com" })
        {
            var (ok, ms, detail) = await ResolveAsync(host, ct).ConfigureAwait(false);
            f.Add(ok
                ? new Finding("net.dns", ScanCategory.Network, ms > 500 ? Severity.OptimizationAvailable : Severity.Healthy, $"DNS lookup for {host}", $"Resolved in {ms:0} ms ({detail}).", ms > 500 ? "DNS is slow. Consider a faster DNS provider or flushing the cache." : null)
                : new Finding("net.dns", ScanCategory.Network, Severity.AttentionRequired, $"DNS lookup for {host} failed", detail, "Flush the DNS cache or check your DNS server settings."));
        }

        progress?.Report("Measuring internet latency and packet loss");
        var net = await PingAsync("1.1.1.1", 10, ct).ConfigureAwait(false);
        f.Add(Describe("net.internet", "Internet (1.1.1.1)", net, 10, 100));

        progress?.Report("Checking Wi-Fi");
        var wifi = await WifiAsync(ct).ConfigureAwait(false);
        if (wifi is not null)
            f.Add(new Finding("net.wifi", ScanCategory.Network, wifi.SignalPercent < 40 ? Severity.AttentionRequired : wifi.SignalPercent < 60 ? Severity.OptimizationAvailable : Severity.Healthy,
                $"Wi-Fi signal {wifi.SignalPercent}%", $"Network {wifi.Ssid}, {wifi.Radio} {wifi.Band}".Trim(), wifi.SignalPercent < 60 ? "Move closer to the router or reduce obstacles." : null));
        return f;
    }

    private static Finding Describe(string id, string label, LatencyStats s, int count, double slowMs)
    {
        if (s.Received == 0)
            return new Finding(id, ScanCategory.Network, Severity.Critical, $"{label}: no reply", $"0 of {count} packets answered.", "Check the connection or restart the router.");
        string detail = $"{s.Received} of {s.Sent} replies, average {s.AvgMs:0} ms (min {s.MinMs:0}, max {s.MaxMs:0}), jitter {s.JitterMs:0} ms, loss {s.LossPercent:0}%.";
        var sev = s.LossPercent >= 10 ? Severity.AttentionRequired : s.LossPercent > 0 || s.AvgMs > slowMs ? Severity.OptimizationAvailable : Severity.Healthy;
        return new Finding(id, ScanCategory.Network, sev, $"{label}: {(sev == Severity.Healthy ? "stable" : "unstable or slow")}", detail,
            sev == Severity.Healthy ? null : "Packet loss or high latency can come from weak Wi-Fi, a busy network or a faulty cable.");
    }
}
