using System.Text.Json;

namespace Nilce.Core;

public sealed class NilceSettings
{
    public string Theme { get; set; } = "Dark";
    public bool FirstRunDone { get; set; }
    public bool AnimationsEnabled { get; set; } = true;
    public DateTime? LastScanAt { get; set; }
    public string? LastScanReportPath { get; set; }
    public DateTime? LastOptimizationAt { get; set; }
    public double? LastCpuThroughputMBps { get; set; }

    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public static NilceSettings Load()
    {
        try
        {
            if (File.Exists(AppPaths.SettingsFile))
                return JsonSerializer.Deserialize<NilceSettings>(File.ReadAllText(AppPaths.SettingsFile), Options) ?? new();
        }
        catch (Exception ex)
        {
            Log.Warn($"Settings could not be read, using defaults: {ex.Message}");
        }
        return new();
    }

    public void Save()
    {
        var tmp = AppPaths.SettingsFile + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(this, Options));
        File.Move(tmp, AppPaths.SettingsFile, overwrite: true);
    }
}
