using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Windows.Input;
using System.Windows.Threading;
using Nilce.Core;
using Nilce.Core.Health;
using Nilce.Core.Models;
using Nilce.Core.Reporting;
using Nilce.Core.Scanning;
using Nilce.Windows;
using Nilce.Windows.Checks;

namespace Nilce.App.ViewModels;

public sealed class RelayCommand(Action<object?> execute, Func<object?, bool>? canExecute = null) : ICommand
{
    public event EventHandler? CanExecuteChanged;
    public bool CanExecute(object? p) => canExecute?.Invoke(p) ?? true;
    public void Execute(object? p) => execute(p);
    public void Refresh() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
}

public sealed class MainViewModel : ObservableObject, IDisposable
{
    private readonly WindowsSystemProbe _probe = new();
    private readonly ScanEngine _engine = new();
    private readonly DispatcherTimer _liveTimer = new() { Interval = TimeSpan.FromSeconds(2) };
    private readonly DispatcherTimer _statusTimer = new() { Interval = TimeSpan.FromSeconds(60) };
    private readonly Queue<double> _cpuHistory = new();
    private readonly NilceSettings _settings = NilceSettings.Load();
    private CancellationTokenSource? _scanCts;
    private LiveMetrics? _live;
    private SystemStatus? _status;
    private ScanResult? _lastScan;
    private bool _statusRefreshing;

    public MainViewModel()
    {
        Machine = _probe.GetMachineInfo();
        StartScanCommand = new RelayCommand(_ => _ = RunScanAsync(), _ => !IsScanning);
        CancelScanCommand = new RelayCommand(_ => _scanCts?.Cancel(), _ => IsScanning);
        OpenReportCommand = new RelayCommand(_ => OpenReport(), _ => LastReportPath is not null);
        OpenLogsCommand = new RelayCommand(_ => Process.Start(new ProcessStartInfo(AppPaths.Logs) { UseShellExecute = true }));
        _liveTimer.Tick += (_, _) => SampleLive();
        _statusTimer.Tick += async (_, _) => await RefreshStatusAsync();
        LastReportPath = _settings.LastScanReportPath is { } p && File.Exists(p) ? p : null;
        LastScanText = _settings.LastScanAt is { } d ? d.ToString("g") : "Never";
        SampleLive();
        _liveTimer.Start();
        _statusTimer.Start();
        _ = RefreshStatusAsync();
    }

    public MachineInfo Machine { get; }
    public NilceSettings Settings => _settings;
    public bool AnimationsEnabled => _settings.AnimationsEnabled;
    public ObservableCollection<Finding> Findings { get; } = new();

    public ICommand StartScanCommand { get; }
    public ICommand CancelScanCommand { get; }
    public ICommand OpenReportCommand { get; }
    public ICommand OpenLogsCommand { get; }

    // ----- dashboard values (null = unavailable) -----
    private double? _health, _performance, _cpu, _gpu, _ram;
    private string _healthNote = "Reading system status...", _perfNote = "", _cpuText = "", _gpuText = "", _ramText = "", _diskText = "", _netText = "",
        _batteryText = "", _tempText = "", _defenderText = "", _internetText = "", _startupText = "", _lastScanText = "Never";
    private double? _diskUsed;

    public double? Health { get => _health; private set => Set(ref _health, value); }
    public double? Performance { get => _performance; private set => Set(ref _performance, value); }
    public double? Cpu { get => _cpu; private set => Set(ref _cpu, value); }
    public double? Gpu { get => _gpu; private set => Set(ref _gpu, value); }
    public double? Ram { get => _ram; private set => Set(ref _ram, value); }
    public double? DiskUsed { get => _diskUsed; private set => Set(ref _diskUsed, value); }
    private string _nextStep = "Run a Deep Scan to find and fix problems.";
    public string NextStepText { get => _nextStep; private set => Set(ref _nextStep, value); }
    public string HealthNote { get => _healthNote; private set => Set(ref _healthNote, value); }
    public string PerfNote { get => _perfNote; private set => Set(ref _perfNote, value); }
    public string CpuText { get => _cpuText; private set => Set(ref _cpuText, value); }
    public string GpuText { get => _gpuText; private set => Set(ref _gpuText, value); }
    public string RamText { get => _ramText; private set => Set(ref _ramText, value); }
    public string DiskText { get => _diskText; private set => Set(ref _diskText, value); }
    public string NetText { get => _netText; private set => Set(ref _netText, value); }
    public string BatteryText { get => _batteryText; private set => Set(ref _batteryText, value); }
    public string TempText { get => _tempText; private set => Set(ref _tempText, value); }
    public string DefenderText { get => _defenderText; private set => Set(ref _defenderText, value); }
    public string InternetText { get => _internetText; private set => Set(ref _internetText, value); }
    public string StartupText { get => _startupText; private set => Set(ref _startupText, value); }
    public string LastScanText { get => _lastScanText; private set => Set(ref _lastScanText, value); }
    public string UptimeText => _live?.Uptime.IsAvailable == true ? $"{(int)_live.Uptime.Value.TotalDays}d {_live.Uptime.Value.Hours}h {_live.Uptime.Value.Minutes}m" : "Unavailable";

    // ----- scan state -----
    private bool _isScanning;
    private double _scanPercent;
    private string _scanOperation = "Ready", _scanElapsed = "", _scanSummary = "Run a Quick Scan to check this computer.";
    private string? _lastReportPath;

    public bool IsScanning { get => _isScanning; private set { if (Set(ref _isScanning, value)) { ((RelayCommand)StartScanCommand).Refresh(); ((RelayCommand)CancelScanCommand).Refresh(); } } }
    public double ScanPercent { get => _scanPercent; private set => Set(ref _scanPercent, value); }
    public string ScanOperation { get => _scanOperation; private set => Set(ref _scanOperation, value); }
    public string ScanElapsed { get => _scanElapsed; private set => Set(ref _scanElapsed, value); }
    public string ScanSummary { get => _scanSummary; private set => Set(ref _scanSummary, value); }
    public string? LastReportPath { get => _lastReportPath; private set { if (Set(ref _lastReportPath, value)) ((RelayCommand)OpenReportCommand).Refresh(); } }

    private void SampleLive()
    {
        try
        {
            _live = _probe.SampleLive();
            Cpu = _live.CpuUsagePercent.IsAvailable ? _live.CpuUsagePercent.Value : null;
            if (Cpu is double c)
            {
                _cpuHistory.Enqueue(c);
                while (_cpuHistory.Count > 30) _cpuHistory.Dequeue();
            }
            CpuText = _live.CpuUsagePercent.IsAvailable ? $"{Machine.LogicalProcessors} logical processors" : _live.CpuUsagePercent.UnavailableReason ?? "Unavailable";
            Gpu = _live.GpuUsagePercent.IsAvailable ? _live.GpuUsagePercent.Value : null;
            GpuText = _live.GpuUsagePercent.IsAvailable ? "3D engine usage" : _live.GpuUsagePercent.UnavailableReason ?? "Unavailable";
            if (_live.Memory.IsAvailable)
            {
                Ram = _live.Memory.Value.UsedPercent;
                RamText = $"{_live.Memory.Value.UsedBytes / Evaluators.Gb:0.0} of {_live.Memory.Value.TotalBytes / Evaluators.Gb:0.0} GB used";
            }
            else { Ram = null; RamText = _live.Memory.UnavailableReason ?? "Unavailable"; }

            var sys = _live.Drives.IsAvailable ? _live.Drives.Value.FirstOrDefault(d => d.IsSystemDrive) : null;
            DiskUsed = sys?.UsedPercent;
            DiskText = sys is null ? (_live.Drives.UnavailableReason ?? "System drive not found")
                : $"{sys.Name} {sys.FreeBytes / Evaluators.Gb:0.0} GB free of {sys.TotalBytes / Evaluators.Gb:0.0} GB";
            NetText = _live.Network.IsAvailable
                ? $"↓ {Rate(_live.Network.Value.ReceivedBytesPerSecond)}   ↑ {Rate(_live.Network.Value.SentBytesPerSecond)}"
                : _live.Network.UnavailableReason ?? "Unavailable";
            BatteryText = !_live.Battery.IsAvailable ? _live.Battery.UnavailableReason ?? "Unavailable"
                : !_live.Battery.Value.Present ? "No battery (desktop PC)"
                : $"{(_live.Battery.Value.ChargePercent?.ToString() ?? "?")}% {(_live.Battery.Value.OnAcPower ? "plugged in" : "on battery")}";
            Raise(nameof(UptimeText));
            Recalculate();
        }
        catch (Exception ex)
        {
            Log.Error("Live sampling failed", ex);
        }
    }

    private async Task RefreshStatusAsync()
    {
        if (_statusRefreshing) return;
        _statusRefreshing = true;
        try
        {
            _status = await _probe.ReadStatusAsync(CancellationToken.None);
            TempText = _status.CpuTemperatureC.IsAvailable ? $"{_status.CpuTemperatureC.Value:0.#} °C" : $"Unavailable: {_status.CpuTemperatureC.UnavailableReason}";
            DefenderText = !_status.Defender.IsAvailable ? $"Unavailable: {_status.Defender.UnavailableReason}"
                : $"Real-time protection {(_status.Defender.Value.RealTimeProtectionEnabled switch { true => "on", false => "OFF", _ => "unknown" })}"
                  + (_status.Defender.Value.SignatureAgeDays is int d ? $", definitions {d} day(s) old" : "");
            InternetText = _status.InternetConnected.IsAvailable ? (_status.InternetConnected.Value ? "Connected" : "No internet connection") : "Unavailable";
            StartupText = _status.StartupItems.IsAvailable ? $"{_status.StartupItems.Value.Count} programs start with Windows" : "Unavailable";
            Recalculate();
        }
        catch (Exception ex) { Log.Error("Status refresh failed", ex); }
        finally { _statusRefreshing = false; }
    }

    private void Recalculate()
    {
        if (_live is null) return;
        var h = HealthScoreCalculator.CalculateHealth(_live, _status);
        double? avgCpu = _cpuHistory.Count > 0 ? _cpuHistory.Average() : null;
        var p = HealthScoreCalculator.CalculatePerformance(_live, _status, avgCpu);
        Health = h.Score;
        Performance = p.Score;
        HealthNote = h.Score is null ? "Not enough readings available" : h.LimitedData ? "Limited data: some checks unavailable" : Describe(h.Score.Value);
        NextStepText = h.Score is null ? "Run a Deep Scan to check this computer."
            : h.Score >= 85 ? "Everything looks good. Run a Deep Scan once a month to stay that way."
            : h.Score >= 60 ? "Next best step: run a Deep Scan to see what needs attention and how to fix it."
            : "Your PC needs attention. Run a Deep Scan now; every problem comes with a proposed repair.";
        PerfNote = p.Score is null ? "Not enough readings available" : p.LimitedData ? "Limited data" : "Based on CPU, memory, storage and startup load";
    }

    private static string Describe(double s) => s >= 85 ? "Your computer is in good health" : s >= 60 ? "Some items need attention" : "Your computer needs attention";

    private static string Rate(double bytesPerSecond) =>
        bytesPerSecond >= 1_048_576 ? $"{bytesPerSecond / 1_048_576:0.0} MB/s" : $"{bytesPerSecond / 1024:0} KB/s";

    // ----- scanning -----
    public async Task RunScanAsync()
    {
        if (IsScanning) return;
        IsScanning = true;
        Findings.Clear();
        ScanPercent = 0;
        ScanSummary = "Scanning...";
        _scanCts = new CancellationTokenSource();
        var progress = new Progress<ScanProgress>(p =>
        {
            ScanPercent = p.Percent;
            ScanOperation = p.CurrentOperation;
            ScanElapsed = $"{p.Elapsed.TotalSeconds:0}s elapsed, {p.FindingCount} findings";
        });
        try
        {
            var checks = WindowsChecks.QuickScan(_probe);
            var result = await Task.Run(() => _engine.RunAsync(ScanMode.Quick, checks, progress, _scanCts.Token));
            _lastScan = result;
            Infrastructure.AppState.LastScan = result;
            foreach (var f in result.Prioritized) Findings.Add(f);

            await RefreshStatusAsync();
            var health = _live is null ? null : HealthScoreCalculator.CalculateHealth(_live, _status);
            var perf = _live is null ? null : HealthScoreCalculator.CalculatePerformance(_live, _status, _cpuHistory.Count > 0 ? _cpuHistory.Average() : null);
            var report = new DiagnosticReport("NILCE Professional", typeof(MainViewModel).Assembly.GetName().Version?.ToString(3) ?? "0.1.0",
                DateTime.Now, Machine, result, health, perf);
            Infrastructure.AppState.Health = health?.Score;
            Infrastructure.AppState.Performance = perf?.Score;
            LastReportPath = ReportWriter.Save(report, AppPaths.Reports);
            _settings.LastScanAt = DateTime.Now;
            _settings.LastScanReportPath = LastReportPath;
            _settings.Save();
            LastScanText = _settings.LastScanAt?.ToString("g") ?? "Never";

            int bad = result.Count(Severity.Critical) + result.Count(Severity.AttentionRequired);
            ScanSummary = result.WasCancelled
                ? $"Scan cancelled after {result.ChecksCompleted} of {result.ChecksTotal} checks."
                : $"Scan finished in {result.Duration.TotalSeconds:0.0}s: {result.Findings.Count} results, {bad} need attention.";
            ScanOperation = result.WasCancelled ? "Cancelled" : "Finished";
        }
        catch (Exception ex)
        {
            Log.Error("Scan failed", ex);
            ScanSummary = $"The scan could not complete: {ex.Message}";
            ScanOperation = "Error";
        }
        finally
        {
            _scanCts?.Dispose();
            _scanCts = null;
            IsScanning = false;
        }
    }

    private void OpenReport()
    {
        if (LastReportPath is null) return;
        try { Process.Start(new ProcessStartInfo(LastReportPath) { UseShellExecute = true }); }
        catch (Exception ex) { Log.Error("Open report", ex); }
    }

    /// <summary>Used by the installer smoke test: runs a real scan with no UI and writes the report.</summary>
    public static async Task<int> RunHeadlessSmokeTestAsync(string outputDir)
    {
        using var probe = new WindowsSystemProbe();
        var machine = probe.GetMachineInfo();
        var result = await new ScanEngine().RunAsync(ScanMode.Quick, WindowsChecks.QuickScan(probe), null, CancellationToken.None);
        var live = probe.SampleLive();
        var status = await probe.ReadStatusAsync(CancellationToken.None);
        var report = new DiagnosticReport("NILCE Professional", "smoke", DateTime.Now, machine, result,
            HealthScoreCalculator.CalculateHealth(live, status), HealthScoreCalculator.CalculatePerformance(live, status));
        ReportWriter.Save(report, outputDir);
        return result.ChecksCompleted == result.ChecksTotal && result.Findings.Count > 0 ? 0 : 2;
    }

    public void Dispose()
    {
        _liveTimer.Stop();
        _statusTimer.Stop();
        _scanCts?.Cancel();
        _probe.Dispose();
    }
}
