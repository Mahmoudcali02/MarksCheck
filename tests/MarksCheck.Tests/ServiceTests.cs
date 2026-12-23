using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using MarksCheck.Ai;
using MarksCheck.Cli;
using MarksCheck.Commands;
using MarksCheck.Models;
using MarksCheck.Services;
using MarksCheck.Tests.Fakes;

namespace MarksCheck.Tests;

public class CodebaseReaderTests
{
    [Fact]
    public void HonoursGitignoreAndStripsNotebookOutputs()
    {
        using var dir = new TempDir();
        Fixtures.CopyDir(Fixtures.Path("sample-project"), dir.Path);
        Git.Init(dir.Path);

        var snapshot = CodebaseReader.Read(dir.Path);
        var paths = snapshot.Files.Select(f => f.RelativePath).ToList();

        Assert.DoesNotContain("ignored/skip.py", paths);
        Assert.Contains("src/booking.py", paths);
        Assert.Equal("README.md", paths[0]); // README first
        var nb = snapshot.Files.Single(f => f.RelativePath == "notebooks/analysis.ipynb").Content;
        Assert.Contains("# cell 1", nb);
        Assert.Contains("import pandas as pd", nb);
        Assert.DoesNotContain("image/png", nb);
        Assert.Contains("===== FILE: src/booking.py =====", snapshot.ToPrompt());
    }

    [Fact]
    public void SkipsBinaryFilesAndHiddenOrBuildFoldersOutsideGit()
    {
        using var dir = new TempDir();
        dir.Write("main.py", "print(1)");
        File.WriteAllBytes(Path.Combine(dir.Path, "data.json"), [0x7B, 0x00, 0x7D]);
        dir.Write("node_modules/lib.js", "x");
        dir.Write(".hidden/secret.py", "x");
        dir.Write("bin/out.cs", "x");

        var snapshot = CodebaseReader.Read(dir.Path);
        Assert.Equal(["main.py"], snapshot.Files.Select(f => f.RelativePath));
    }

    [Fact]
    public void ReportsFilesSkippedForSize()
    {
        using var dir = new TempDir();
        dir.Write("README.md", "hi");
        dir.Write("big.py", new string('x', 250 * 1024));
        for (var i = 0; i < 10; i++) dir.Write($"src/m{i}.py", new string('y', 190 * 1024));

        var snapshot = CodebaseReader.Read(dir.Path);
        Assert.Contains(snapshot.Skipped, s => s.Path == "big.py");
        Assert.True(snapshot.Skipped.Count >= 3); // big.py plus files past the 1.5 MB budget
        Assert.True(snapshot.TotalBytes <= CodebaseReader.MaxTotalBytes);
        Assert.Contains("not sent, see --json", snapshot.SkippedWarning());
        Assert.Contains("README.md", snapshot.Files.Select(f => f.RelativePath));
    }

    [Fact]
    public void ClassifiesPriorities()
    {
        Assert.Equal(0, CodebaseReader.Classify("README.md"));
        Assert.Equal(1, CodebaseReader.Classify("src/app.py"));
        Assert.Equal(2, CodebaseReader.Classify("tests/test_app.py"));
        Assert.Equal(3, CodebaseReader.Classify("config.yaml"));
    }
}

public class ReportExtractorTests
{
    [Fact]
    public void ReadsDocxWithHeadingsAndFootnotes()
    {
        var extracted = ReportExtractor.Extract(Fixtures.Path("sample-report.docx"));
        Assert.Contains("# Booking System Report", extracted.Body);
        Assert.Contains("## Introduction", extracted.Body);
        Assert.Contains("This report describes the design.", extracted.Body);
        Assert.DoesNotContain("See the appendix.", extracted.Body);
        Assert.Contains("See the appendix.", extracted.Notes);
        Assert.Contains("See the appendix.", extracted.FullText);
    }

    [Fact]
    public void CountsWordsWithoutReferenceList()
    {
        var extracted = ReportExtractor.Extract(Fixtures.Path("sample-report.docx"));
        // Booking System Report (3) + Introduction (1) + five words of body text = 9
        Assert.Equal(9, ReportExtractor.CountWords(extracted.Body));
    }

    [Fact]
    public void CountsPlainTextAndIgnoresPageMarkers()
    {
        var text = "# Title\n--- page 1 ---\none two three\n\n## Bibliography\nlots of references here";
        Assert.Equal(4, ReportExtractor.CountWords(text));
    }

    [Fact]
    public void RejectsUnknownTypesAndMissingFiles()
    {
        using var dir = new TempDir();
        var odd = dir.Write("report.xyz", "hi");
        Assert.Equal(ExitCodes.Usage, Assert.Throws<MarksCheckException>(() => ReportExtractor.Extract(odd)).ExitCode);
        Assert.Equal(ExitCodes.MissingInput, Assert.Throws<MarksCheckException>(() => ReportExtractor.Extract(Path.Combine(dir.Path, "none.docx"))).ExitCode);
    }
}

public class CheckEngineTests
{
    private static RuleFile Rules() => new()
    {
        Module = "demo",
        Kind = "code",
        ComponentWeight = 30,
        Rules =
        {
            new Rule { Id = "R1", Name = "Workflow", Weight = 25 },
            new Rule { Id = "R2", Name = "Validation", Weight = 20 },
            new Rule { Id = "R3", Name = "README", Weight = 10 },
            new Rule { Id = "R4", Name = "Tests", Weight = 15 },
        },
    };

    [Fact]
    public async Task MapsFindingsByIdMarksMissingIdAndIgnoresUnknown()
    {
        var fake = new FakeAiClient().Enqueue("findings", """
            {"findings":[
              {"ruleId":"R1","status":"met","explanation":"ok","evidence":"a.py"},
              {"ruleId":"R2","status":"partial","explanation":"dates only","evidence":"b.py"},
              {"ruleId":"R4","status":"missing","explanation":"no tests","evidence":""},
              {"ruleId":"R99","status":"met","explanation":"?","evidence":""}
            ]}
            """);

        var result = await CheckEngine.RunAsync(fake, Rules(), "CODEBASE", "code", CancellationToken.None);

        Assert.Equal(4, result.Findings.Count);
        Assert.Equal(["R1", "R2", "R3", "R4"], result.Findings.Select(f => f.RuleId));
        Assert.Equal(20, result.Findings[1].Weight); // weight comes from the rule, found by id
        var r3 = result.Findings[2];
        Assert.Equal(RuleStatus.Missing, r3.Status);
        Assert.Equal("The model returned no verdict for this rule", r3.Explanation);
        Assert.Contains(result.Warnings, w => w.Contains("R99"));
        // R2 partial (10) + R3 missing (10) + R4 missing (15) = 35 component, 10.5 module
        Assert.Equal(35, result.ComponentPointsLost, 6);
        Assert.Equal(10.5, result.ModulePointsLost, 6);
        Assert.Equal(1, result.Counts.Met);
        Assert.Contains("R1", fake.Calls[0].User);
        Assert.Contains("Do not rewrite or suggest wording", fake.Calls[0].System);
    }

    [Fact]
    public async Task BadReplyShapeIsAnApiError()
    {
        var fake = new FakeAiClient().Enqueue("findings", """{"findings":[{"ruleId":"R1","status":"great"}]}""");
        var ex = await Assert.ThrowsAsync<MarksCheckException>(() =>
            CheckEngine.RunAsync(fake, Rules(), "CODEBASE", "x", CancellationToken.None));
        Assert.Equal(ExitCodes.Api, ex.ExitCode);
    }

    [Fact]
    public void ResultPrinterGroupsByStatusAndShowsTotals()
    {
        var result = CheckEngine.Join(Rules(), new FindingsReply
        {
            Findings =
            {
                new ModelFinding { RuleId = "R1", Status = RuleStatus.Met },
                new ModelFinding { RuleId = "R2", Status = RuleStatus.Partial, Explanation = "dates only", Evidence = "b.py" },
                new ModelFinding { RuleId = "R3", Status = RuleStatus.Met },
                new ModelFinding { RuleId = "R4", Status = RuleStatus.Missing, Explanation = "no tests" },
            },
        });
        var sw = new StringWriter();
        ResultPrinter.Print(sw, result, color: false, quiet: false);
        var text = sw.ToString();
        Assert.True(text.IndexOf("MISSING", StringComparison.Ordinal) < text.IndexOf("PARTIAL", StringComparison.Ordinal));
        Assert.True(text.IndexOf("PARTIAL", StringComparison.Ordinal) < text.IndexOf("\nMET", StringComparison.Ordinal));
        Assert.Contains("2 open of 4 rules", text);
        Assert.Contains("Estimated cost: 25 component points, 7.5 module points", text);
        Assert.DoesNotContain("\u001b", text);
    }
}

public class AnthropicClientTests
{
    private const string Key = "sk-ant-secret-key-12345";

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public int Calls;
        public string? LastBody;
        public HttpRequestMessage? LastRequest;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Calls++;
            LastRequest = request;
            LastBody = request.Content is null ? null : await request.Content.ReadAsStringAsync(ct);
            return respond(request);
        }
    }

    private static HttpResponseMessage Json(HttpStatusCode code, string body) =>
        new(code) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private const string Ok = """{"stop_reason":"end_turn","content":[{"type":"thinking","thinking":"","signature":"s"},{"type":"text","text":"{\"findings\":[]}"}]}""";

    private static AnthropicClient Client(StubHandler h) =>
        new(new HttpClient(h), Key, "claude-sonnet-5-5", (_, _) => Task.CompletedTask);

    [Fact]
    public async Task SendsStructuredOutputRequestWithHeaders()
    {
        var h = new StubHandler(_ => Json(HttpStatusCode.OK, Ok));
        var input = await Client(h).GetJsonAsync("sys", "usr", OutputSchemas.ReportFindings, CancellationToken.None);
        Assert.Equal(0, input.GetProperty("findings").GetArrayLength()); // still usable after the response is gone
        Assert.Equal(Key, h.LastRequest!.Headers.GetValues("x-api-key").Single());
        Assert.Equal("2023-06-01", h.LastRequest.Headers.GetValues("anthropic-version").Single());
        Assert.Contains("\"max_tokens\":16000", h.LastBody);

        using var body = JsonDocument.Parse(h.LastBody!);
        var format = body.RootElement.GetProperty("output_config").GetProperty("format");
        Assert.Equal("json_schema", format.GetProperty("type").GetString());
        Assert.True(format.GetProperty("schema").GetProperty("properties").TryGetProperty("findings", out _));
        foreach (var rejected in new[] { "temperature", "tool_choice", "tools" })
            Assert.False(body.RootElement.TryGetProperty(rejected, out _), rejected);
    }

    [Theory]
    [InlineData("SaveRules")]
    [InlineData("ReportFindings")]
    public void EveryObjectInTheSchemasForbidsExtraProperties(string which)
    {
        var schema = which == "SaveRules" ? OutputSchemas.SaveRules : OutputSchemas.ReportFindings;
        var objects = 0;
        void Walk(JsonNode? node)
        {
            if (node is not JsonObject o) return;
            if (o["type"]?.GetValue<string>() == "object")
            {
                objects++;
                Assert.False(o["additionalProperties"]!.GetValue<bool>());
            }
            foreach (var child in o) Walk(child.Value);
        }
        Walk(schema.Schema);
        Assert.Equal(2, objects);
    }

    [Theory]
    [InlineData("""{"stop_reason":"refusal","content":[]}""", "declined")]
    [InlineData("""{"stop_reason":"schema_enforcement_failed","content":[]}""", "did not finish")]
    [InlineData("""{"stop_reason":"end_turn","content":[]}""", "did not contain")]
    [InlineData("""{"stop_reason":"end_turn","content":[{"type":"text","text":"not json"}]}""", "not valid JSON")]
    public async Task UnusableRepliesAreReported(string reply, string expected)
    {
        var h = new StubHandler(_ => Json(HttpStatusCode.OK, reply));
        var ex = await Assert.ThrowsAsync<MarksCheckException>(() =>
            Client(h).GetJsonAsync("s", "u", OutputSchemas.ReportFindings, CancellationToken.None));
        Assert.Contains(expected, ex.Message);
        Assert.Equal(ExitCodes.Api, ex.ExitCode);
    }

    [Fact]
    public async Task RetriesOn529ThenSucceeds()
    {
        var n = 0;
        var h = new StubHandler(_ => ++n < 2 ? Json((HttpStatusCode)529, """{"error":{"message":"overloaded"}}""") : Json(HttpStatusCode.OK, Ok));
        await Client(h).GetJsonAsync("s", "u", OutputSchemas.ReportFindings, CancellationToken.None);
        Assert.Equal(2, h.Calls);
    }

    [Fact]
    public async Task StopsAfterThreeAttemptsAndNeverLeaksTheKey()
    {
        var h = new StubHandler(_ => Json((HttpStatusCode)529, "{\"error\":{\"message\":\"overloaded " + Key + "\"}}"));
        var ex = await Assert.ThrowsAsync<MarksCheckException>(() =>
            Client(h).GetJsonAsync("s", "u", OutputSchemas.ReportFindings, CancellationToken.None));
        Assert.Equal(3, h.Calls);
        Assert.Equal(ExitCodes.Api, ex.ExitCode);
        Assert.DoesNotContain(Key, ex.ToString());
    }

    [Fact]
    public async Task DoesNotRetryClientErrors()
    {
        var h = new StubHandler(_ => Json(HttpStatusCode.Unauthorized, """{"error":{"message":"invalid x-api-key"}}"""));
        await Assert.ThrowsAsync<MarksCheckException>(() =>
            Client(h).GetJsonAsync("s", "u", OutputSchemas.ReportFindings, CancellationToken.None));
        Assert.Equal(1, h.Calls);
    }

    [Fact]
    public async Task RetryAfterHeaderTakesPriority()
    {
        TimeSpan? waited = null;
        var n = 0;
        var h = new StubHandler(_ =>
        {
            if (++n > 1) return Json(HttpStatusCode.OK, Ok);
            var r = Json((HttpStatusCode)429, "{}");
            r.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromSeconds(7));
            return r;
        });
        var client = new AnthropicClient(new HttpClient(h), Key, "m", (span, _) => { waited = span; return Task.CompletedTask; });
        await client.GetJsonAsync("s", "u", OutputSchemas.ReportFindings, CancellationToken.None);
        Assert.Equal(TimeSpan.FromSeconds(7), waited);
    }

    [Fact]
    public async Task MaxTokensStopReasonIsReported()
    {
        var h = new StubHandler(_ => Json(HttpStatusCode.OK, """{"stop_reason":"max_tokens","content":[]}"""));
        var ex = await Assert.ThrowsAsync<MarksCheckException>(() =>
            Client(h).GetJsonAsync("s", "u", OutputSchemas.ReportFindings, CancellationToken.None));
        Assert.Contains("cut short", ex.Message);
    }
}

public class InitAndCheckCommandTests
{
    private const string CodeReply = """{"componentWeight":30,"rules":[{"name":"Validation","weight":60,"description":"d","evidenceHint":"h","rubricQuote":"q"},{"name":"README","weight":40,"description":"d","evidenceHint":"h","rubricQuote":"q"}]}""";
    private const string ReportReply = """{"componentWeight":70,"rules":[{"name":"Intro","weight":50,"description":"d","evidenceHint":"h","rubricQuote":"q"},{"name":"Refs","weight":50,"description":"d","evidenceHint":"h","rubricQuote":"q"}]}""";

    [Fact]
    public async Task InitWritesRuleFilesSourcesAndBacksUpOnForce()
    {
        using var home = new TempDir();
        var fake = new FakeAiClient()
            .Enqueue("rules", CodeReply).Enqueue("rules", ReportReply)
            .Enqueue("rules", CodeReply).Enqueue("rules", ReportReply);
        var ctx = Ctx.Make(home.Path, home.Path, () => fake);
        string[] args = ["init", "--module", "DEMO", "--brief", Fixtures.Path("sample-brief.txt"), "--rubric", Fixtures.Path("sample-rubric.txt")];

        Assert.Equal(0, await Program.RunAsync(args, ctx, CancellationToken.None));
        var code = ctx.Storage.Load("demo", "code")!;
        Assert.Equal(100, code.Rules.Sum(r => r.Weight), 6);
        Assert.Equal(["R1", "R2"], code.Rules.Select(r => r.Id));
        Assert.True(File.Exists(Path.Combine(home.Path, "sources", "demo.brief.txt")));

        // Second run without --force stops with a usage error and leaves everything alone.
        Assert.Equal(1, await Program.RunAsync(args, ctx, CancellationToken.None));
        Assert.Equal(2, fake.Calls.Count);

        Assert.Equal(0, await Program.RunAsync([.. args, "--force"], ctx, CancellationToken.None));
        Assert.Equal(2, Directory.GetFiles(Path.Combine(home.Path, "backups")).Length);
    }

    [Fact]
    public async Task InitAcceptsPastedTextEndingInEnd()
    {
        using var home = new TempDir();
        var fake = new FakeAiClient().Enqueue("rules", """{"componentWeight":0,"rules":[]}""").Enqueue("rules", ReportReply);
        var ctx = Ctx.Make(home.Path, home.Path, () => fake, stdin: "the brief\nEND\nthe rubric\nEND\n");
        Assert.Equal(0, await Program.RunAsync(["init", "--module", "demo"], ctx, CancellationToken.None));
        Assert.Empty(ctx.Storage.Load("demo", "code")!.Rules);
        Assert.Contains("the brief", File.ReadAllText(Path.Combine(home.Path, "sources", "demo.brief.txt")));

        var run = Ctx.Make(home.Path, home.Path, () => fake);
        Assert.Equal(0, await Program.RunAsync(["check-code", "--module", "demo"], run, CancellationToken.None));
        Assert.Contains("no code rules", ((StringWriter)run.Out).ToString());
    }

    [Fact]
    public async Task CheckCodePrintsEveryRuleOnceAndLogsHistory()
    {
        using var home = new TempDir();
        using var project = new TempDir();
        Fixtures.CopyDir(Fixtures.Path("sample-project"), project.Path);
        Git.Init(project.Path);
        var init =new FakeAiClient().Enqueue("rules", CodeReply).Enqueue("rules", ReportReply);
        await Program.RunAsync(["init", "--module", "demo", "--brief", Fixtures.Path("sample-brief.txt"), "--rubric", Fixtures.Path("sample-rubric.txt")],
            Ctx.Make(home.Path, home.Path, () => init), CancellationToken.None);

        var fake = new FakeAiClient().Enqueue("findings",
            """{"findings":[{"ruleId":"R1","status":"partial","explanation":"dates only","evidence":"src/booking.py"},{"ruleId":"R2","status":"met","explanation":"","evidence":""}]}""");
        var output = new StringWriter();
        var ctx = Ctx.Make(project.Path, home.Path, () => fake, output: output);
        Assert.Equal(0, await Program.RunAsync(["check-code", "--module", "demo"], ctx, CancellationToken.None));

        var text = output.ToString();
        Assert.Equal(1, text.Split("Validation").Length - 1);
        Assert.Contains("Estimated cost: 30 component points, 9 module points", text);
        Assert.Contains("===== FILE: src/booking.py =====", fake.Calls[0].User);
        Assert.DoesNotContain("should not be sent", fake.Calls[0].User);

        var history = HistoryLog.Read(ctx.Storage, "demo");
        Assert.Single(history);
        Assert.Equal(1, history[0].Counts.Partial);

        // Nothing was written into the coursework folder.
        Assert.False(File.Exists(Path.Combine(project.Path, "demo.code.rules.json")));
    }

    [Fact]
    public async Task CheckReportPrintsWordCount()
    {
        using var home = new TempDir();
        var init = new FakeAiClient().Enqueue("rules", CodeReply).Enqueue("rules", ReportReply);
        await Program.RunAsync(["init", "--module", "demo", "--brief", Fixtures.Path("sample-brief.txt"), "--rubric", Fixtures.Path("sample-rubric.txt")],
            Ctx.Make(home.Path, home.Path, () => init), CancellationToken.None);

        var fake = new FakeAiClient().Enqueue("findings", """{"findings":[{"ruleId":"R1","status":"met","explanation":"","evidence":""},{"ruleId":"R2","status":"missing","explanation":"no refs","evidence":""}]}""");
        var output = new StringWriter();
        var ctx = Ctx.Make(home.Path, home.Path, () => fake, output: output);
        Assert.Equal(0, await Program.RunAsync(["check-report", "--module", "demo", "--file", Fixtures.Path("sample-report.docx")], ctx, CancellationToken.None));
        Assert.Contains("Word count: 9", output.ToString());
    }

    [Fact]
    public async Task MissingRulesAndMissingKeyUseTheRightExitCodes()
    {
        using var home = new TempDir();
        var ctx = Ctx.Make(home.Path, home.Path);
        Assert.Equal(2, await Program.RunAsync(["check-code", "--module", "nope"], ctx, CancellationToken.None));
        Assert.Contains("markscheck: no rule files for nope. Run markscheck init --module nope first.", ((StringWriter)ctx.Err).ToString());

        var noKey = Ctx.Make(home.Path, home.Path);
        Assert.Equal(3, await Program.RunAsync(["init", "--module", "x", "--brief", Fixtures.Path("sample-brief.txt"), "--rubric", Fixtures.Path("sample-rubric.txt")], noKey, CancellationToken.None));
        Assert.Equal(1, await Program.RunAsync(["check-code", "--module"], noKey, CancellationToken.None));
    }
}

public class HookCommandTests
{
    private static ParsedArgs Install(string module) => ArgParser.Parse(["install-hook", "--module", module]);

    [Fact]
    public void InstallsIntoFreshRepoAndUninstallsCleanly()
    {
        using var repo = new TempDir();
        Git.Init(repo.Path);
        var ctx = Ctx.Make(repo.Path, repo.Path);

        Assert.Equal(0, HookCommands.Install(ctx, Install("demo")));
        var hook = Path.Combine(repo.Path, ".git", "hooks", "pre-push");
        var text = File.ReadAllText(hook);
        Assert.StartsWith("#!/bin/sh\n", text);
        Assert.Contains("markscheck check-code --module demo", text);
        Assert.Contains("</dev/null || true", text);
        Assert.DoesNotContain("\r", text);
        Assert.EndsWith("exit 0\n", text);

        Assert.Equal(0, HookCommands.Uninstall(ctx));
        Assert.False(File.Exists(hook));
    }

    [Fact]
    public void KeepsExistingHookLinesAndReinstallDoesNotDuplicate()
    {
        using var repo = new TempDir();
        Git.Init(repo.Path);
        var hook = Path.Combine(repo.Path, ".git", "hooks", "pre-push");
        Directory.CreateDirectory(Path.GetDirectoryName(hook)!);
        File.WriteAllText(hook, "#!/bin/sh\necho existing check\n");
        var ctx = Ctx.Make(repo.Path, repo.Path);

        HookCommands.Install(ctx, Install("demo"));
        HookCommands.Install(ctx, Install("other"));
        var text = File.ReadAllText(hook);
        Assert.Contains("echo existing check", text);
        Assert.Equal(1, text.Split(HookCommands.StartMarker).Length - 1);
        Assert.Contains("--module other", text);
    }

    [Fact]
    public void UninstallRemovesOnlyTheMarkedLines()
    {
        using var repo = new TempDir();
        Git.Init(repo.Path);
        var hook = Path.Combine(repo.Path, ".git", "hooks", "pre-push");
        Directory.CreateDirectory(Path.GetDirectoryName(hook)!);
        File.WriteAllText(hook, "#!/bin/sh\necho existing check\n");
        var ctx = Ctx.Make(repo.Path, repo.Path);

        HookCommands.Install(ctx, Install("demo"));
        HookCommands.Install(ctx, Install("other"));
        var installed = File.ReadAllText(hook);
        Assert.Equal(1, installed.Split(HookCommands.StartMarker).Length - 1);
        Assert.Contains("--module other", installed);
        Assert.DoesNotContain("--module demo", installed);

        HookCommands.Uninstall(ctx);
        var after = File.ReadAllText(hook);
        Assert.Contains("echo existing check", after);
        Assert.DoesNotContain("markscheck", after);
    }

    [Fact]
    public void RefusesOutsideAGitRepository()
    {
        using var dir = new TempDir();
        var ctx = Ctx.Make(dir.Path, dir.Path);
        var ex = Assert.Throws<MarksCheckException>(() => HookCommands.Install(ctx, Install("demo")));
        Assert.Equal(ExitCodes.MissingInput, ex.ExitCode);
    }
}
