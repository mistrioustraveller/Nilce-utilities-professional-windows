using Nilce.Core.Files;
using Nilce.Core.Updates;
using Xunit;

namespace Nilce.Core.Tests;

public class UpdatesAndShredderTests
{
    private const string Table =
        "Name                 Id                    Version   Available Source\r\n" +
        "---------------------------------------------------------------------\r\n" +
        "7-Zip                7zip.7zip             23.01     24.08     winget\r\n" +
        "Git                  Git.Git               2.43.0    2.47.1    winget\r\n" +
        "2 upgrades available.\r\n";

    [Fact]
    public void ParsesRealRowsOnly()
    {
        var r = WingetParser.ParseUpgradeTable(Table);
        Assert.Equal(2, r.Count);
        Assert.Equal("7zip.7zip", r[0].Id);
        Assert.Equal("24.08", r[0].Available);
    }

    [Fact]
    public void NoTableMeansNoUpdates() => Assert.Empty(WingetParser.ParseUpgradeTable("No installed package found."));

    [Theory]
    [InlineData("Git.Git", true)]
    [InlineData("x; calc", false)]
    [InlineData("", false)]
    public void IdValidation(string id, bool ok) => Assert.Equal(ok, WingetParser.IsSafeId(id));

    [Fact]
    public void ShredderDeletesFile()
    {
        string p = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".tmp");
        File.WriteAllText(p, "secret secret secret");
        var r = Shredder.Shred(p, 2);
        Assert.True(r.Success);
        Assert.False(File.Exists(p));
    }
}

public class PerfAnalystTests
{
    private static Nilce.Core.Ai.PerfInput Make(double load, string plan = "Balanced", bool saver = false, double ram = 40) =>
        new("Test CPU", 4, 8, 3000, 3000, new[] { load, load, load }, 1000, null, ram, plan, false, saver, 3, Array.Empty<Nilce.Core.Ai.ProcessUse>());

    [Fact]
    public void HighLoadIsCritical()
    {
        var r = Nilce.Core.Ai.PerfAnalyst.Analyze(Make(92));
        Assert.Contains(r.Findings, f => f.Level == "Critical");
        Assert.True(r.Score < 80);
    }

    [Fact]
    public void PowerSaverSuggestsCpuOptimizer()
    {
        var r = Nilce.Core.Ai.PerfAnalyst.Analyze(Make(10, "Power saver", true));
        Assert.Contains(r.Findings, f => f.ActionId == "opt:cpu");
    }

    [Fact]
    public void NoMeasurementsMeansNoScore()
    {
        var r = Nilce.Core.Ai.PerfAnalyst.Analyze(new("x", 1, 1, null, null, Array.Empty<double>(), null, null, null, null, false, false, null, Array.Empty<Nilce.Core.Ai.ProcessUse>()));
        Assert.Null(r.Score);
    }
}
