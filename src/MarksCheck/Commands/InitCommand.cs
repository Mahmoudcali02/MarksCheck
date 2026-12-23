using System.Text;
using System.Text.Json;
using MarksCheck.Ai;
using MarksCheck.Cli;
using MarksCheck.Models;
using MarksCheck.Services;

namespace MarksCheck.Commands;

internal static class InitCommand
{
    public static async Task<int> RunAsync(CommandContext ctx, ParsedArgs args, CancellationToken ct)
    {
        var module = Storage.NormaliseModule(args.Get("module")!);
        var storage = ctx.Storage;
        var force = args.Has("force");

        var existing = new[] { Kinds.Code, Kinds.Report }.Where(k => storage.RulesExist(module, k)).ToList();
        if (existing.Count > 0 && !force)
        {
            throw MarksCheckException.Usage(
                $"rule files for {module} already exist. Run markscheck init --module {module} --force to replace them (the old files are backed up first).");
        }

        var brief = ReadSource(ctx, args.Get("brief"), "brief");
        var rubric = ReadSource(ctx, args.Get("rubric"), "rubric");

        var client = ctx.CreateAiClient();
        var hash = RuleBuilder.Hash(brief, rubric);
        var now = ctx.Clock();
        var built = new List<RuleFile>();
        var warnings = new List<string>();

        foreach (var kind in new[] { Kinds.Code, Kinds.Report })
        {
            ctx.Out.WriteLine($"Reading the {kind} requirements...");
            var element = await client.GetJsonAsync(Prompts.InitSystem(kind), Prompts.InitUser(brief, rubric), OutputSchemas.SaveRules, ct);

            SaveRulesReply reply;
            try
            {
                reply = element.Deserialize<SaveRulesReply>(Json.Options) ?? throw new JsonException("empty reply");
            }
            catch (JsonException ex)
            {
                throw MarksCheckException.Api($"the model reply did not match the expected schema ({ex.Message}).");
            }

            var (file, w) = RuleBuilder.Build(module, kind, reply, ctx.Model, hash, now);
            built.Add(file);
            warnings.AddRange(w);
        }

        // Nothing on disk is touched until both calls have succeeded.
        foreach (var kind in existing)
        {
            var backup = storage.Backup(module, kind, now);
            if (backup is not null) ctx.Out.WriteLine($"Backed up the old {kind} rules to {backup}");
        }
        foreach (var file in built) storage.Save(file);
        storage.SaveSource(module, "brief", brief);
        storage.SaveSource(module, "rubric", rubric);

        foreach (var file in built)
        {
            ctx.Out.WriteLine(file.Rules.Count == 0
                ? $"{file.Kind}: no rules (this module has no {file.Kind} component)."
                : $"{file.Kind}: {file.Rules.Count} rules, {GradeCalculator.Format(file.ComponentWeight)}% of the module mark.");
        }
        foreach (var w in warnings) ctx.Out.WriteLine("Warning: " + w);
        ctx.Out.WriteLine($"Saved to {storage.Root}. Check the rules with: markscheck show --module {module}");
        return ExitCodes.Success;
    }

    private static string ReadSource(CommandContext ctx, string? path, string label)
    {
        string text;
        if (path is not null)
        {
            text = ReportExtractor.Extract(ctx.ResolvePath(path)).FullText;
        }
        else
        {
            ctx.Out.WriteLine($"Paste the {label} text, then finish with a line that reads END:");
            var sb = new StringBuilder();
            string? line;
            while ((line = ctx.In.ReadLine()) is not null)
            {
                if (line.Trim() == "END") break;
                sb.AppendLine(line);
            }
            text = sb.ToString();
        }

        if (string.IsNullOrWhiteSpace(text))
            throw MarksCheckException.MissingInput($"the {label} is empty.");
        return text;
    }
}
