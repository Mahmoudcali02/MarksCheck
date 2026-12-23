using MarksCheck.Cli;
using MarksCheck.Models;
using MarksCheck.Services;

namespace MarksCheck.Commands;

internal static class CheckCodeCommand
{
    public static async Task<int> RunAsync(CommandContext ctx, ParsedArgs args, CancellationToken ct)
    {
        var module = Storage.NormaliseModule(args.Get("module")!);
        var rules = ctx.Storage.LoadRequired(module, Kinds.Code);

        if (rules.Rules.Count == 0)
        {
            ctx.Out.WriteLine($"markscheck: {module} has no code rules, so there is nothing to check.");
            return ExitCodes.Success;
        }

        var root = ctx.ResolvePath(args.Get("path") ?? ".");
        if (!Directory.Exists(root))
            throw MarksCheckException.MissingInput($"folder not found: {root}");

        var snapshot = CodebaseReader.Read(root);
        if (snapshot.Files.Count == 0)
            throw MarksCheckException.MissingInput($"no source files found in {root}. Use --path to point at the project folder.");

        var client = ctx.CreateAiClient(0);
        var result = await CheckEngine.RunAsync(client, rules, "CODEBASE", snapshot.ToPrompt(), ct);
        result.SkippedFiles = snapshot.Skipped;

        HistoryLog.Append(ctx.Storage, module, HistoryLog.FromResult(result, GitRunner.CurrentCommit(root), ctx.Clock()));

        if (args.Has("json"))
            ctx.Out.WriteLine(ResultPrinter.ToJson(result));
        else
            ResultPrinter.Print(ctx.Out, result, ctx.UseColor && !args.Has("quiet"), args.Has("quiet"));
        return ExitCodes.Success;
    }
}
