using System.Text;
using MarksCheck.Models;

namespace MarksCheck.Services;

internal static class ResultPrinter
{
    private const string Red = "\u001b[31m";
    private const string Yellow = "\u001b[33m";
    private const string Green = "\u001b[32m";
    private const string Reset = "\u001b[0m";
    private static readonly string Rule = new('-', 60);

    public static void Print(TextWriter output, CheckResult result, bool color, bool quiet)
    {
        if (quiet)
        {
            PrintQuiet(output, result);
            return;
        }

        string Paint(string text, string code) => color ? code + text + Reset : text;

        output.WriteLine($"MarksCheck  {result.Module}  {result.Kind}  ({GradeCalculator.Format(result.ComponentWeight)}% of module)");
        output.WriteLine(Rule);

        var groups = new (RuleStatus Status, string Title, string Code)[]
        {
            (RuleStatus.Missing, "MISSING", Red),
            (RuleStatus.Partial, "PARTIAL", Yellow),
            (RuleStatus.Met, "MET", Green),
        };

        var first = true;
        foreach (var (status, title, code) in groups)
        {
            var items = result.Findings.Where(f => f.Status == status)
                .OrderByDescending(f => f.Weight)
                .ToList();
            if (items.Count == 0) continue;

            if (!first) output.WriteLine();
            first = false;
            output.WriteLine(Paint(title, code));

            foreach (var f in items)
            {
                var head = $"  {f.RuleId,-3} [{GradeCalculator.Format(f.Weight)}%]  {f.RuleName}";
                output.WriteLine(head);
                if (status == RuleStatus.Met) continue;

                var indent = new string(' ', 13);
                if (!string.IsNullOrWhiteSpace(f.Explanation)) output.WriteLine(indent + f.Explanation.Trim());
                if (!string.IsNullOrWhiteSpace(f.Evidence)) output.WriteLine(indent + "Evidence: " + f.Evidence.Trim());
            }
        }

        output.WriteLine(Rule);
        output.WriteLine(Summary(result));
        output.WriteLine(Cost(result));
        if (result.WordCount is { } words)
        {
            output.WriteLine($"Word count: {words}");
            output.WriteLine($"Counted as: {result.WordCountRule}.");
        }
        foreach (var w in result.Warnings) output.WriteLine("Warning: " + w);
        if (result.SkippedFiles.Count > 0)
        {
            var kb = (long)Math.Round(result.SkippedFiles.Sum(s => s.Bytes) / 1024.0);
            output.WriteLine($"Warning: {result.SkippedFiles.Count} {(result.SkippedFiles.Count == 1 ? "file" : "files")} ({kb} KB) {(result.SkippedFiles.Count == 1 ? "was" : "were")} not sent. Run with --json for the list.");
        }
    }

    public static string Summary(CheckResult r) => $"{r.OpenCount} open of {r.Findings.Count} rules";

    public static string Cost(CheckResult r) =>
        $"Estimated cost: {GradeCalculator.Format(r.ComponentPointsLost)} component points, {GradeCalculator.Format(r.ModulePointsLost)} module points";

    private static void PrintQuiet(TextWriter output, CheckResult result)
    {
        output.WriteLine($"markscheck {result.Module} {result.Kind}: {Summary(result)}, estimated cost {GradeCalculator.Format(result.ModulePointsLost)} module points");
        foreach (var f in result.Findings.Where(f => f.Status != RuleStatus.Met)
                     .OrderByDescending(f => f.Status).ThenByDescending(f => f.Weight))
        {
            output.WriteLine($"  {f.Status.ToString().ToUpperInvariant()} {f.RuleId} {f.RuleName}");
        }
    }

    public static string ToJson(CheckResult result) =>
        System.Text.Json.JsonSerializer.Serialize(result, Json.Options);
}
