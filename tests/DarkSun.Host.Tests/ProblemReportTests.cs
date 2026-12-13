using System.IO.Compression;
using System.Text;
using DarkSun.Host.Sdl;
using static DarkSun.Host.Sdl.SdlNative;

namespace DarkSun.Host.Tests;

/// <summary>The problem report (Ctrl-F12): the key, the zip's contents and what never goes into it (headless, temporary folders).</summary>
public sealed class ProblemReportTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "dsun-report-" + Guid.NewGuid().ToString("N"));
    private readonly string _saves;
    private readonly string _logs;
    private readonly string _settings;

    public ProblemReportTests()
    {
        _saves = Path.Combine(_folder, "saves");
        _logs = Path.Combine(_folder, "logs");
        Directory.CreateDirectory(_saves);
        Directory.CreateDirectory(_logs);
        _settings = Path.Combine(_folder, "settings.json");
        File.WriteAllText(_settings, "{ \"scale\": 3 }");
    }

    public void Dispose() => Directory.Delete(_folder, true);

    private ReportContext Context(string? current = null, string[]? args = null) =>
        new(Path.Combine(_folder, "reports"), Path.Combine(_logs, "playtest.log"), _settings, _saves, current, args ?? ["--launcher"]);

    private static SdlEvent Key(int scancode, ushort mod, byte repeat = 0, uint type = EventKeyDown)
    {
        var e = new SdlEvent { Type = type };
        e.Keyboard.Repeat = repeat;
        e.Keyboard.Scancode = scancode;
        e.Keyboard.Mod = mod;
        return e;
    }

    private static Dictionary<string, byte[]> Read(string zipPath)
    {
        using var zip = ZipFile.OpenRead(zipPath);
        return zip.Entries.ToDictionary(e => e.FullName, e =>
        {
            using var s = e.Open();
            using var m = new MemoryStream();
            s.CopyTo(m);
            return m.ToArray();
        });
    }

    [Fact]
    public void TheKeyIsControlF12AndNothingElse()
    {
        Assert.True(ProblemReport.IsReportKey(Key(69, 0x0040)));      // left control
        Assert.True(ProblemReport.IsReportKey(Key(69, 0x0080)));      // right control
        Assert.False(ProblemReport.IsReportKey(Key(69, 0)));          // F12 alone
        Assert.False(ProblemReport.IsReportKey(Key(68, 0x0040)));     // Ctrl-F11
        Assert.False(ProblemReport.IsReportKey(Key(69, 0x0040, repeat: 1)));
        Assert.False(ProblemReport.IsReportKey(Key(69, 0x0040, type: EventKeyUp)));
    }

    [Fact]
    public void TheZipHoldsTheReportTheLogTheSettingsAndTheCurrentSave()
    {
        File.WriteAllText(Path.Combine(_logs, "playtest.log"), "--- a run\nsome line\n");
        File.WriteAllBytes(Path.Combine(_saves, "SAVE01.SAV"), [1, 2, 3]);

        var path = ProblemReport.Create(Context(), new DateTime(2026, 11, 20, 12, 30, 5));

        Assert.Equal(Path.Combine(_folder, "reports", "DarkSun-report-20261120-123005.zip"), path);
        var files = Read(path);
        Assert.Equal(["playtest.log", "report.txt", "save/SAVE01.SAV", "settings.json"], files.Keys.Order().ToArray());
        var report = Encoding.UTF8.GetString(files["report.txt"]);
        Assert.StartsWith(ProblemReport.Title, report);
        Assert.Contains("Command line: --launcher", report);
        Assert.Equal("--- a run\nsome line\n", Encoding.UTF8.GetString(files["playtest.log"]));
        Assert.Equal([1, 2, 3], files["save/SAVE01.SAV"]);
        Assert.Matches(@"^\d+\.\d+\.\d+(\.\d+)?$", ProblemReport.Version);   // a fix-only release has a fourth part (0.9.7.1)
    }

    [Fact]
    public void ALogOverTheLimitIsCutToItsEnd()
    {
        File.WriteAllText(Path.Combine(_logs, "playtest.log"), new string('a', ProblemReport.LogTailBytes) + "THE END");

        var files = Read(ProblemReport.Create(Context(), DateTime.Now));

        Assert.Equal(ProblemReport.LogTailBytes, files["playtest.log"].Length);
        Assert.EndsWith("THE END", Encoding.UTF8.GetString(files["playtest.log"]));
    }

    [Fact]
    public void WithNothingYetTheZipStillHoldsTheReport()
    {
        File.Delete(_settings);

        var files = Read(ProblemReport.Create(Context(), DateTime.Now));

        Assert.Equal(["report.txt"], files.Keys.ToArray());
        Assert.Contains("save: none", Encoding.UTF8.GetString(files["report.txt"]));
    }

    [Fact]
    public void OnlyASavedGameGoesInNeverAGameFile()
    {
        // the folders of a player: the saves folder holds the game's other files by mistake, and --save names a game archive
        File.WriteAllBytes(Path.Combine(_saves, "RESOURCE.GFF"), [9, 9]);
        File.WriteAllBytes(Path.Combine(_saves, "DSUN.EXE"), [9, 9]);
        var archive = Path.Combine(_folder, "GPLDATA.GFF");
        File.WriteAllBytes(archive, [7]);

        var files = Read(ProblemReport.Create(Context(current: archive), DateTime.Now));

        Assert.DoesNotContain(files.Keys, k => k.StartsWith("save/", StringComparison.Ordinal));
        Assert.Equal(["report.txt", "settings.json"], files.Keys.Order().ToArray());
    }

    [Fact]
    public void TheCurrentSaveIsTheNamedOneUntilAnotherIsWritten()
    {
        var named = Path.Combine(_folder, "OLD.SAV");
        File.WriteAllBytes(named, [1]);
        File.SetLastWriteTimeUtc(named, new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        var saved = Path.Combine(_saves, "SAVE02.SAV");
        File.WriteAllBytes(saved, [2]);
        File.SetLastWriteTimeUtc(saved, new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc));

        Assert.Equal(saved, ProblemReport.CurrentSaveFile(Context(current: named)));
        File.SetLastWriteTimeUtc(named, new DateTime(2026, 1, 3, 0, 0, 0, DateTimeKind.Utc));
        Assert.Equal(named, ProblemReport.CurrentSaveFile(Context(current: named)));
    }

    [Fact]
    public void ASecondReportInTheSameSecondKeepsTheFirst()
    {
        var now = new DateTime(2026, 11, 20, 1, 2, 3);
        var first = ProblemReport.Create(Context(), now);
        var second = ProblemReport.Create(Context(), now);

        Assert.NotEqual(first, second);
        Assert.True(File.Exists(first) && File.Exists(second));
        Assert.Empty(Directory.GetFiles(Path.Combine(_folder, "reports"), "*.part"));
    }
}
