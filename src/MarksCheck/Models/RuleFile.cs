using System.Text.Json;
using System.Text.Json.Serialization;

namespace MarksCheck.Models;

internal static class Kinds
{
    public const string Code = "code";
    public const string Report = "report";

    public static bool IsValid(string? kind) => kind is Code or Report;
}

internal static class Json
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    public static readonly JsonSerializerOptions Compact = new(Options) { WriteIndented = false };
}

internal sealed class Rule
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public double Weight { get; set; }
    public string Description { get; set; } = "";
    public string EvidenceHint { get; set; } = "";
    public string RubricQuote { get; set; } = "";
}

internal sealed class RuleFile
{
    public int SchemaVersion { get; set; } = 1;
    public string Module { get; set; } = "";
    public string Kind { get; set; } = "";
    public double ComponentWeight { get; set; }
    public string GeneratedUtc { get; set; } = "";
    public string Model { get; set; } = "";
    public string SourceHash { get; set; } = "";
    public List<Rule> Rules { get; set; } = new();
}

/// <summary>What the model returns from the save_rules tool call (no ids yet).</summary>
internal sealed class SaveRulesReply
{
    public double ComponentWeight { get; set; }
    public List<RuleDraft> Rules { get; set; } = new();
}

internal sealed class RuleDraft
{
    public string Name { get; set; } = "";
    public double Weight { get; set; }
    public string Description { get; set; } = "";
    public string EvidenceHint { get; set; } = "";
    public string RubricQuote { get; set; } = "";
}
