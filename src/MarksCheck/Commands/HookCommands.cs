using System.Text;
using MarksCheck.Cli;
using MarksCheck.Services;

namespace MarksCheck.Commands;

internal static class HookCommands
{
    public const string StartMarker = "# >>> markscheck >>>";
    public const string EndMarker = "# <<< markscheck <<<";

    public static string Block(string module) =>
        StartMarker + "\n"
        + "if command -v markscheck >/dev/null 2>&1 && [ -n \"${ANTHROPIC_API_KEY:-}\" ]; then\n"
        + $"  markscheck check-code --module {module} --path \"$(git rev-parse --show-toplevel)\" --quiet </dev/null || true\n"
        + "fi\n"
        + EndMarker + "\n";

    public static int Install(CommandContext ctx, ParsedArgs args)
    {
        var module = Storage.NormaliseModule(args.Get("module")!);
        var hookPath = FindHookPath(ctx);
        Directory.CreateDirectory(Path.GetDirectoryName(hookPath)!);

        string content;
        if (!File.Exists(hookPath))
        {
            content = "#!/bin/sh\n" + Block(module) + "exit 0\n";
        }
        else
        {
            var existing = File.ReadAllText(hookPath).Replace("\r\n", "\n");
            content = existing.Contains(StartMarker, StringComparison.Ordinal)
                ? ReplaceBlock(existing, Block(module))
                : (existing.EndsWith('\n') ? existing : existing + "\n") + "\n" + Block(module);
        }

        File.WriteAllText(hookPath, content, new UTF8Encoding(false));
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(hookPath,
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute
                | UnixFileMode.GroupRead | UnixFileMode.GroupExecute
                | UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
        }

        ctx.Out.WriteLine($"Installed the MarksCheck block in {hookPath}");
        ctx.Out.WriteLine("The hook never blocks a push. It runs only when markscheck is on the PATH and ANTHROPIC_API_KEY is set.");
        return ExitCodes.Success;
    }

    public static int Uninstall(CommandContext ctx)
    {
        var hookPath = FindHookPath(ctx);
        if (!File.Exists(hookPath) || !File.ReadAllText(hookPath).Contains(StartMarker, StringComparison.Ordinal))
        {
            ctx.Out.WriteLine("No MarksCheck hook found in this repository. Nothing to remove.");
            return ExitCodes.Success;
        }

        var remaining = ReplaceBlock(File.ReadAllText(hookPath).Replace("\r\n", "\n"), "");
        var meaningful = remaining.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
        if (meaningful.Count == 0 || meaningful.SequenceEqual(["#!/bin/sh", "exit 0"]))
        {
            File.Delete(hookPath);
            ctx.Out.WriteLine($"Removed {hookPath} (it contained only the MarksCheck block).");
        }
        else
        {
            File.WriteAllText(hookPath, remaining, new UTF8Encoding(false));
            ctx.Out.WriteLine($"Removed the MarksCheck block from {hookPath}; the rest of the hook was left alone.");
        }
        return ExitCodes.Success;
    }

    /// <summary>Replaces the lines from the start marker to the end marker (inclusive) with <paramref name="replacement"/>.</summary>
    internal static string ReplaceBlock(string text, string replacement)
    {
        var lines = text.Split('\n').ToList();
        var start = lines.FindIndex(l => l.Trim() == StartMarker);
        if (start < 0) return text;
        var end = lines.FindIndex(start, l => l.Trim() == EndMarker);
        if (end < 0) end = lines.Count - 1;

        var before = string.Join("\n", lines.Take(start));
        var after = string.Join("\n", lines.Skip(end + 1));
        var sb = new StringBuilder();
        if (before.Length > 0) sb.Append(before).Append('\n');
        sb.Append(replacement);
        sb.Append(after);
        return sb.ToString();
    }

    private static string FindHookPath(CommandContext ctx)
    {
        var inside = GitRunner.Run(ctx.Cwd, "rev-parse", "--is-inside-work-tree")?.Trim();
        if (inside != "true")
            throw MarksCheckException.MissingInput("this folder is not inside a Git repository. Run the command from your project folder.");

        var hooks = GitRunner.Run(ctx.Cwd, "rev-parse", "--git-path", "hooks")?.Trim();
        if (string.IsNullOrEmpty(hooks))
            throw MarksCheckException.MissingInput("could not find the Git hooks folder. Is git installed and on the PATH?");

        return Path.Combine(Path.GetFullPath(hooks, ctx.Cwd), "pre-push");
    }
}
