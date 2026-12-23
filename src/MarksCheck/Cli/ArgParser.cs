namespace MarksCheck.Cli;

/// <summary>Exit codes used by every command.</summary>
internal static class ExitCodes
{
    public const int Success = 0;
    public const int Usage = 1;
    public const int MissingInput = 2;
    public const int Configuration = 3;
    public const int Api = 4;
}

/// <summary>An expected failure. The message is printed as "markscheck: message" and the exit code returned.</summary>
internal sealed class MarksCheckException : Exception
{
    public int ExitCode { get; }

    public MarksCheckException(int exitCode, string message, Exception? inner = null) : base(message, inner)
    {
        ExitCode = exitCode;
    }

    public static MarksCheckException Usage(string message) => new(ExitCodes.Usage, message);
    public static MarksCheckException MissingInput(string message) => new(ExitCodes.MissingInput, message);
    public static MarksCheckException Config(string message) => new(ExitCodes.Configuration, message);
    public static MarksCheckException Api(string message, Exception? inner = null) => new(ExitCodes.Api, message, inner);
}

internal sealed class ParsedArgs
{
    public string Command { get; }
    public IReadOnlyDictionary<string, string> Options { get; }
    public IReadOnlySet<string> Flags { get; }

    public ParsedArgs(string command, IReadOnlyDictionary<string, string> options, IReadOnlySet<string> flags)
    {
        Command = command;
        Options = options;
        Flags = flags;
    }

    public string? Get(string name) => Options.TryGetValue(name, out var v) ? v : null;
    public bool Has(string flag) => Flags.Contains(flag);
}

internal sealed record CommandSpec(string[] ValueOptions, string[] Flags, string[] Required);

internal static class ArgParser
{
    public static readonly IReadOnlyDictionary<string, CommandSpec> Commands = new Dictionary<string, CommandSpec>
    {
        ["init"] = new(["module", "brief", "rubric"], ["force"], ["module"]),
        ["check-code"] = new(["module", "path"], ["json", "quiet"], ["module"]),
        ["check-report"] = new(["module", "file"], ["json"], ["module", "file"]),
        ["install-hook"] = new(["module"], [], ["module"]),
        ["uninstall-hook"] = new([], [], []),
        ["list"] = new([], [], []),
        ["show"] = new(["module", "kind"], [], ["module"]),
        ["history"] = new(["module", "kind"], [], ["module"]),
    };

    public static bool IsHelp(string[] args) =>
        args.Length > 0 && args[0] is "help" or "--help" or "-h";

    /// <summary>Parses the command line. Throws a usage error (exit code 1) for anything malformed.</summary>
    public static ParsedArgs Parse(string[] args)
    {
        if (args.Length == 0)
            throw MarksCheckException.Usage("no command given. Run markscheck --help to see the commands.");

        var command = args[0];
        if (!Commands.TryGetValue(command, out var spec))
            throw MarksCheckException.Usage($"unknown command '{command}'. Run markscheck --help to see the commands.");

        var options = new Dictionary<string, string>(StringComparer.Ordinal);
        var flags = new HashSet<string>(StringComparer.Ordinal);

        for (var i = 1; i < args.Length; i++)
        {
            var arg = args[i];
            if (!arg.StartsWith("--", StringComparison.Ordinal) || arg.Length == 2)
                throw MarksCheckException.Usage($"unexpected argument '{arg}'. Options look like --name value.");

            var name = arg[2..];
            if (spec.Flags.Contains(name))
            {
                flags.Add(name);
            }
            else if (spec.ValueOptions.Contains(name))
            {
                if (i + 1 >= args.Length || args[i + 1].StartsWith("--", StringComparison.Ordinal))
                    throw MarksCheckException.Usage($"option --{name} needs a value.");
                if (options.ContainsKey(name))
                    throw MarksCheckException.Usage($"option --{name} was given more than once.");
                options[name] = args[++i];
            }
            else
            {
                throw MarksCheckException.Usage($"unknown option --{name} for {command}.");
            }
        }

        foreach (var required in spec.Required)
        {
            if (!options.ContainsKey(required))
                throw MarksCheckException.Usage($"{command} needs --{required}.");
        }

        return new ParsedArgs(command, options, flags);
    }

    public const string HelpText = """
        MarksCheck - checks coursework against a module's brief and marking rubric.
        It only reports. It never edits your files or writes coursework content.

        Usage: markscheck <command> [options]

        Commands:
          init            Turn a brief and rubric into cached rule files
                          --module <code> (required) --brief <file> --rubric <file> --force
          check-code      Check a codebase against the code rules
                          --module <code> (required) --path <folder> --json --quiet
          check-report    Check a report against the report rules
                          --module <code> (required) --file <report> (required) --json
          install-hook    Add a Git pre-push hook that runs check-code
                          --module <code> (required)
          uninstall-hook  Remove the hook MarksCheck installed
          list            List every module that has rule files
          show            Print one module's rules with weights
                          --module <code> (required) --kind code|report
          history         Show past check scores for a module
                          --module <code> (required) --kind code|report

        Briefs, rubrics and reports can be .txt, .md, .docx or .pdf files.

        Environment:
          ANTHROPIC_API_KEY   Your Anthropic API key (never stored or printed)
          MARKSCHECK_MODEL    Override the model (default claude-sonnet-5-5)
          MARKSCHECK_HOME     Override the storage folder (default ~/MarksCheck)
          MARKSCHECK_DEBUG=1  Show stack traces

        Exit codes: 0 success, 1 usage error, 2 missing input, 3 configuration error, 4 API error.
        """;
}
