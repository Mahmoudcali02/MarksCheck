using System.Globalization;
using MarksCheck.Cli;
using MarksCheck.Models;
using MarksCheck.Services;

namespace MarksCheck.Commands;

internal static class ListCommand
{
    public static int Run(CommandContext ctx)
    {
        var modules = ctx.Storage.ListModules();
        if (modules.Count == 0)
        {
            ctx.Out.WriteLine("No modules yet. Run markscheck init --module <code> to add one.");
            return ExitCodes.Success;
        }

        ctx.Out.WriteLine($"{"MODULE",-12}{"CODE RULES",-12}{"REPORT RULES",-14}LAST INIT");
        foreach (var m in modules)
        {
            var code = ctx.Storage.Load(m, Kinds.Code);
            var report = ctx.Storage.Load(m, Kinds.Report);
            var generated = new[] { code?.GeneratedUtc, report?.GeneratedUtc }
                .Where(s => !string.IsNullOrEmpty(s)).OrderDescending().FirstOrDefault() ?? "-";
            ctx.Out.WriteLine($"{m,-12}{(code?.Rules.Count.ToString(CultureInfo.InvariantCulture) ?? "-"),-12}{(report?.Rules.Count.ToString(CultureInfo.InvariantCulture) ?? "-"),-14}{generated}");
        }
        return ExitCodes.Success;
    }
}

internal static class ShowCommand
{
    public static int Run(CommandContext ctx, ParsedArgs args)
    {
        var module = Storage.NormaliseModule(args.Get("module")!);
        var kinds = KindsFrom(args.Get("kind"));

        var any = false;
        foreach (var kind in kinds)
        {
            var file = ctx.Storage.Load(module, kind);
            if (file is null) continue;
            any = true;
            ctx.Out.WriteLine($"{module}  {kind}  ({GradeCalculator.Format(file.ComponentWeight)}% of module, {file.Rules.Count} rules, made {file.GeneratedUtc} by {file.Model})");
            if (file.Rules.Count == 0)
            {
                ctx.Out.WriteLine("  No rules.");
                ctx.Out.WriteLine();
                continue;
            }
            ctx.Out.WriteLine($"  {"ID",-4}{"WEIGHT",-8}RULE");
            foreach (var r in file.Rules)
            {
                ctx.Out.WriteLine($"  {r.Id,-4}{GradeCalculator.Format(r.Weight) + "%",-8}{r.Name}");
                if (r.Description.Length > 0) ctx.Out.WriteLine($"  {"",-12}{r.Description}");
                if (r.RubricQuote.Length > 0) ctx.Out.WriteLine($"  {"",-12}Rubric: \"{r.RubricQuote}\"");
            }
            ctx.Out.WriteLine();
        }

        if (!any)
            throw MarksCheckException.MissingInput($"no rule files for {module}. Run markscheck init --module {module} first.");
        return ExitCodes.Success;
    }

    internal static string[] KindsFrom(string? kind)
    {
        if (kind is null) return [Kinds.Code, Kinds.Report];
        if (!Kinds.IsValid(kind)) throw MarksCheckException.Usage("--kind must be code or report.");
        return [kind];
    }
}

internal static class HistoryCommand
{
    public static int Run(CommandContext ctx, ParsedArgs args)
    {
        var module = Storage.NormaliseModule(args.Get("module")!);
        var kinds = ShowCommand.KindsFrom(args.Get("kind"));

        var entries = HistoryLog.Read(ctx.Storage, module).Where(e => kinds.Contains(e.Kind)).ToList();
        if (entries.Count == 0)
        {
            ctx.Out.WriteLine($"No checks recorded for {module} yet.");
            return ExitCodes.Success;
        }

        ctx.Out.WriteLine($"{"DATE (UTC)",-22}{"KIND",-8}{"COMMIT",-10}{"MISSING",-9}{"PARTIAL",-9}{"MET",-6}COST (MODULE POINTS)");
        var previous = new Dictionary<string, HistoryEntry>();
        foreach (var e in entries)
        {
            ctx.Out.WriteLine($"{e.DateUtc,-22}{e.Kind,-8}{e.Commit ?? "-",-10}{e.Counts.Missing,-9}{e.Counts.Partial,-9}{e.Counts.Met,-6}{GradeCalculator.Format(e.ModulePointsLost)}");

            if (previous.TryGetValue(e.Kind, out var before))
            {
                var changes = Changes(before, e);
                foreach (var c in changes) ctx.Out.WriteLine($"{"",-22}{c}");
            }
            previous[e.Kind] = e;
        }
        return ExitCodes.Success;
    }

    private static List<string> Changes(HistoryEntry before, HistoryEntry after)
    {
        var old = before.Findings.ToDictionary(f => f.RuleId, f => f.Status, StringComparer.OrdinalIgnoreCase);
        var list = new List<string>();
        foreach (var f in after.Findings)
        {
            if (old.TryGetValue(f.RuleId, out var was) && was != f.Status)
                list.Add($"{f.RuleId} {f.RuleName}: {was.ToString().ToLowerInvariant()} -> {f.Status.ToString().ToLowerInvariant()}");
        }
        return list;
    }
}
