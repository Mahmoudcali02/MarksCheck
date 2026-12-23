using MarksCheck.Cli;
using MarksCheck.Commands;
using MarksCheck.Models;
using MarksCheck.Services;

namespace MarksCheck.Tests;

public class ArgParserTests
{
    [Fact]
    public void ParsesOptionsAndFlags()
    {
        var p = ArgParser.Parse(["check-code", "--module", "WM9QG", "--json", "--quiet", "--path", "src"]);
        Assert.Equal("check-code", p.Command);
        Assert.Equal("WM9QG", p.Get("module"));
        Assert.Equal("src", p.Get("path"));
        Assert.True(p.Has("json"));
        Assert.True(p.Has("quiet"));
        Assert.False(p.Has("force"));
    }

    [Fact]
    public void MissingValueIsUsageError()
    {
        var ex = Assert.Throws<MarksCheckException>(() => ArgParser.Parse(["check-code", "--module"]));
        Assert.Equal(ExitCodes.Usage, ex.ExitCode);
        Assert.Contains("--module needs a value", ex.Message);
    }

    [Fact]
    public void OptionFollowedByOptionIsMissingValue()
    {
        var ex = Assert.Throws<MarksCheckException>(() => ArgParser.Parse(["check-code", "--module", "--json"]));
        Assert.Equal(ExitCodes.Usage, ex.ExitCode);
    }

    [Fact]
    public void UnknownCommandAndOptionAndMissingRequired()
    {
        Assert.Equal(ExitCodes.Usage, Assert.Throws<MarksCheckException>(() => ArgParser.Parse(["nope"])).ExitCode);
        Assert.Equal(ExitCodes.Usage, Assert.Throws<MarksCheckException>(() => ArgParser.Parse(["list", "--bogus"])).ExitCode);
        Assert.Equal(ExitCodes.Usage, Assert.Throws<MarksCheckException>(() => ArgParser.Parse(["check-report", "--module", "x"])).ExitCode);
        Assert.Equal(ExitCodes.Usage, Assert.Throws<MarksCheckException>(() => ArgParser.Parse([])).ExitCode);
    }
}

public class StorageTests
{
    private static RuleFile Sample(string module = "wm9qg", string kind = "code") => new()
    {
        Module = module,
        Kind = kind,
        ComponentWeight = 30,
        GeneratedUtc = "2026-12-23T20:01:00Z",
        Model = "m",
        Rules = { new Rule { Id = "R1", Name = "Tests", Weight = 100, Description = "d", EvidenceHint = "h", RubricQuote = "q" } },
    };

    [Fact]
    public void WritesAndReadsRuleFile()
    {
        using var dir = new TempDir();
        var storage = new Storage(dir.Path);
        storage.Save(Sample());
        var loaded = storage.Load("wm9qg", "code");
        Assert.NotNull(loaded);
        Assert.Equal("R1", loaded!.Rules[0].Id);
        Assert.Equal(30, loaded.ComponentWeight);
        Assert.Contains("\"componentWeight\": 30", File.ReadAllText(storage.RulesPath("wm9qg", "code")));
    }

    [Fact]
    public void BackupCopiesOldFileWithTimestamp()
    {
        using var dir = new TempDir();
        var storage = new Storage(dir.Path);
        storage.Save(Sample());
        var backup = storage.Backup("wm9qg", "code", new DateTime(2026, 12, 23, 20, 1, 0, DateTimeKind.Utc));
        Assert.NotNull(backup);
        Assert.EndsWith("wm9qg.code.rules.2026-12-23T200100Z.json", backup);
        Assert.True(File.Exists(backup));
        Assert.Null(storage.Backup("wm9qg", "report", DateTime.UtcNow));
    }

    [Fact]
    public void RespectsMarksCheckHome()
    {
        using var dir = new TempDir();
        var root = Storage.ResolveRoot(k => k == "MARKSCHECK_HOME" ? dir.Path : null);
        Assert.Equal(Path.GetFullPath(dir.Path), root);
        var fallback = Storage.ResolveRoot(_ => null);
        Assert.EndsWith("MarksCheck", fallback);
    }

    [Fact]
    public void ListsModulesAndLowerCasesCodes()
    {
        using var dir = new TempDir();
        var storage = new Storage(dir.Path);
        storage.Save(Sample("wm9qg"));
        storage.Save(Sample("wm9b7", "report"));
        Assert.Equal(["wm9b7", "wm9qg"], storage.ListModules());
        Assert.Equal("wm9qf", Storage.NormaliseModule(" WM9QF "));
        Assert.Throws<MarksCheckException>(() => Storage.NormaliseModule("../evil"));
    }
}

public class RuleBuilderTests
{
    [Fact]
    public void AssignsIdsAndRescalesWeights()
    {
        var reply = new SaveRulesReply
        {
            ComponentWeight = 30,
            Rules =
            {
                new RuleDraft { Name = "A", Weight = 30 },
                new RuleDraft { Name = "B", Weight = 30 },
                new RuleDraft { Name = "C", Weight = 30 },
            },
        };
        var (file, warnings) = RuleBuilder.Build("m", "code", reply, "model", "hash", DateTime.UtcNow);
        Assert.Equal(["R1", "R2", "R3"], file.Rules.Select(r => r.Id));
        Assert.Equal(100.0, file.Rules.Sum(r => r.Weight), 6);
        Assert.Single(warnings); // 90 is outside 95..105
    }

    [Fact]
    public void NearHundredIsRescaledSilently()
    {
        var reply = new SaveRulesReply { ComponentWeight = 70, Rules = { new RuleDraft { Name = "A", Weight = 48 }, new RuleDraft { Name = "B", Weight = 50 } } };
        var (file, warnings) = RuleBuilder.Build("m", "report", reply, "model", "hash", DateTime.UtcNow);
        Assert.Empty(warnings);
        Assert.Equal(100.0, file.Rules.Sum(r => r.Weight), 6);
    }
}

public class GradeCalculatorTests
{
    [Fact]
    public void ComputesComponentAndModulePoints()
    {
        var findings = new[]
        {
            new Finding { RuleId = "R1", Weight = 25, Status = RuleStatus.Met },
            new Finding { RuleId = "R2", Weight = 20, Status = RuleStatus.Partial },
            new Finding { RuleId = "R3", Weight = 10, Status = RuleStatus.Met },
            new Finding { RuleId = "R4", Weight = 15, Status = RuleStatus.Missing },
        };
        var (component, module) = GradeCalculator.Points(findings, 30);
        Assert.Equal(25, component, 6);
        Assert.Equal(7.5, module, 6);
        Assert.Equal("7.5", GradeCalculator.Format(module));
        Assert.Equal("25", GradeCalculator.Format(component));
    }
}
