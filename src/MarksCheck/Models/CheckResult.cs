namespace MarksCheck.Models;

internal enum RuleStatus
{
    Met,
    Partial,
    Missing,
}

/// <summary>One entry of the model's report_findings reply.</summary>
internal sealed class ModelFinding
{
    public string RuleId { get; set; } = "";
    public RuleStatus Status { get; set; }
    public string Explanation { get; set; } = "";
    public string Evidence { get; set; } = "";
}

internal sealed class FindingsReply
{
    public List<ModelFinding> Findings { get; set; } = new();
}

/// <summary>A finding joined to its rule, so output never needs a second lookup.</summary>
internal sealed class Finding
{
    public string RuleId { get; set; } = "";
    public string RuleName { get; set; } = "";
    public double Weight { get; set; }
    public RuleStatus Status { get; set; }
    public string Explanation { get; set; } = "";
    public string Evidence { get; set; } = "";
}

internal sealed class SkippedFile
{
    public string Path { get; set; } = "";
    public long Bytes { get; set; }
    public string Reason { get; set; } = "";
}

internal sealed class StatusCounts
{
    public int Met { get; set; }
    public int Partial { get; set; }
    public int Missing { get; set; }
}

internal sealed class CheckResult
{
    public string Module { get; set; } = "";
    public string Kind { get; set; } = "";
    public double ComponentWeight { get; set; }
    public List<Finding> Findings { get; set; } = new();
    public StatusCounts Counts { get; set; } = new();
    public double ComponentPointsLost { get; set; }
    public double ModulePointsLost { get; set; }
    public List<SkippedFile> SkippedFiles { get; set; } = new();
    public List<string> Warnings { get; set; } = new();
    public int? WordCount { get; set; }
    public string? WordCountRule { get; set; }

    public int OpenCount => Counts.Partial + Counts.Missing;
}
