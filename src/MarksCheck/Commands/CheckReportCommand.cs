using MarksCheck.Cli;
using MarksCheck.Models;
using MarksCheck.Services;

namespace MarksCheck.Commands;

internal static class CheckReportCommand
{
    public static async Task<int> RunAsync(CommandContext ctx, ParsedArgs args, CancellationToken ct)
    {
        var module = Storage.NormaliseModule(args.Get("module")!);
        var rules = ctx.Storage.LoadRequired(module, Kinds.Report);

        if (rules.Rules.Count == 0)
        {
            ctx.Out.WriteLine($"markscheck: {module} has no report rules, so there is nothing to check.");
            return ExitCodes.Success;
        }

        var extracted = ReportExtractor.Extract(ctx.ResolvePath(args.Get("file")!));
        if (string.IsNullOrWhiteSpace(extracted.FullText))
            throw MarksCheckException.MissingInput("the report has no text to check.");

        var client = ctx.CreateAiClient(0);
        var result = await CheckEngine.RunAsync(client, rules, "REPORT", extracted.FullText, ct);
        result.Warnings.AddRange(extracted.Warnings);
        result.WordCount = ReportExtractor.CountWords(extracted.Body);
        result.WordCountRule = ReportExtractor.WordCountRule;

        HistoryLog.Append(ctx.Storage, module, HistoryLog.FromResult(result, null, ctx.Clock()));

        if (args.Has("json"))
            ctx.Out.WriteLine(ResultPrinter.ToJson(result));
        else
            ResultPrinter.Print(ctx.Out, result, ctx.UseColor, quiet: false);
        return ExitCodes.Success;
    }
}
