using System.Globalization;
using MarksCheck.Models;

namespace MarksCheck.Services;

internal static class GradeCalculator
{
    /// <summary>Share of a rule's weight lost: 1 for missing, 0.5 for partial, 0 for met.</summary>
    public static double Factor(RuleStatus status) => status switch
    {
        RuleStatus.Missing => 1.0,
        RuleStatus.Partial => 0.5,
        _ => 0.0,
    };

    public static (double Component, double Module) Points(IEnumerable<Finding> findings, double componentWeight)
    {
        var component = findings.Sum(f => f.Weight * Factor(f.Status));
        return (component, component * componentWeight / 100.0);
    }

    public static StatusCounts Count(IEnumerable<Finding> findings)
    {
        var counts = new StatusCounts();
        foreach (var f in findings)
        {
            switch (f.Status)
            {
                case RuleStatus.Met: counts.Met++; break;
                case RuleStatus.Partial: counts.Partial++; break;
                default: counts.Missing++; break;
            }
        }
        return counts;
    }

    /// <summary>Formats points with at most one decimal place, using the invariant culture.</summary>
    public static string Format(double value) =>
        Math.Round(value, 1, MidpointRounding.AwayFromZero).ToString("0.#", CultureInfo.InvariantCulture);
}
