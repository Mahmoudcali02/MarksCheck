using MarksCheck.Cli;
using MarksCheck.Commands;
using MarksCheck.Services;

namespace MarksCheck;

internal static class Program
{
    public static async Task<int> Main(string[] args)
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        var ctx = new CommandContext
        {
            Out = Console.Out,
            Err = Console.Error,
            In = Console.In,
            Env = Environment.GetEnvironmentVariable,
            Cwd = Directory.GetCurrentDirectory(),
            Storage = new Storage(Storage.ResolveRoot(Environment.GetEnvironmentVariable)),
            Interactive = !Console.IsOutputRedirected,
        };

        using var cts = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) => { e.Cancel = true; cts.Cancel(); };
        return await RunAsync(args, ctx, cts.Token);
    }

    internal static async Task<int> RunAsync(string[] args, CommandContext ctx, CancellationToken ct)
    {
        try
        {
            if (ArgParser.IsHelp(args))
            {
                ctx.Out.WriteLine(ArgParser.HelpText);
                return ExitCodes.Success;
            }

            var parsed = ArgParser.Parse(args);
            return parsed.Command switch
            {
                "init" => await InitCommand.RunAsync(ctx, parsed, ct),
                "check-code" => await CheckCodeCommand.RunAsync(ctx, parsed, ct),
                "check-report" => await CheckReportCommand.RunAsync(ctx, parsed, ct),
                "install-hook" => HookCommands.Install(ctx, parsed),
                "uninstall-hook" => HookCommands.Uninstall(ctx),
                "list" => ListCommand.Run(ctx),
                "show" => ShowCommand.Run(ctx, parsed),
                "history" => HistoryCommand.Run(ctx, parsed),
                _ => throw MarksCheckException.Usage($"unknown command '{parsed.Command}'."),
            };
        }
        catch (MarksCheckException ex)
        {
            ctx.Err.WriteLine("markscheck: " + ex.Message);
            if (ctx.Env("MARKSCHECK_DEBUG") == "1") ctx.Err.WriteLine(ex.ToString());
            return ex.ExitCode;
        }
        catch (OperationCanceledException)
        {
            ctx.Err.WriteLine("markscheck: cancelled.");
            return ExitCodes.Api;
        }
        catch (Exception ex)
        {
            ctx.Err.WriteLine("markscheck: something went wrong (" + ex.Message + "). Set MARKSCHECK_DEBUG=1 for details.");
            if (ctx.Env("MARKSCHECK_DEBUG") == "1") ctx.Err.WriteLine(ex.ToString());
            return ExitCodes.Usage;
        }
    }
}
