using MarksCheck.Ai;
using MarksCheck.Cli;
using MarksCheck.Services;

namespace MarksCheck.Commands;

/// <summary>Everything a command needs from its surroundings, so tests can swap the pieces.</summary>
internal sealed class CommandContext
{
    public const string DefaultModel = "claude-sonnet-5-5";

    public required TextWriter Out { get; init; }
    public required TextWriter Err { get; init; }
    public required TextReader In { get; init; }
    public required Func<string, string?> Env { get; init; }
    public required string Cwd { get; init; }
    public required Storage Storage { get; init; }
    public Func<DateTime> Clock { get; init; } = () => DateTime.UtcNow;
    public bool Interactive { get; init; }

    /// <summary>Builds the AI client. Tests replace this with a fake.</summary>
    public Func<double?, IAiClient>? AiFactory { get; init; }

    public string Model => Env("MARKSCHECK_MODEL") is { Length: > 0 } m ? m : DefaultModel;

    public bool UseColor =>
        Interactive && string.IsNullOrEmpty(Env("NO_COLOR"));

    public IAiClient CreateAiClient(double? temperature)
    {
        if (AiFactory is not null) return AiFactory(temperature);
        var key = Env("ANTHROPIC_API_KEY");
        if (string.IsNullOrWhiteSpace(key))
            throw MarksCheckException.Config("ANTHROPIC_API_KEY is not set. Set it in your shell profile or Windows environment variables, then try again.");
        return new AnthropicClient(AnthropicClient.CreateHttpClient(), key.Trim(), Model, temperature);
    }

    public string ResolvePath(string path) => Path.GetFullPath(path, Cwd);
}
