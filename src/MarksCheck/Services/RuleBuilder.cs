using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using MarksCheck.Models;

namespace MarksCheck.Services;

internal static class RuleBuilder
{
    public static string Hash(string brief, string rubric)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(brief + rubric));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }

    /// <summary>
    /// Turns the model's draft into a rule file. Ids are assigned here (R1, R2, ...), never by the model.
    /// Weights are rescaled to add up to exactly 100; a warning is returned when they were far off.
    /// </summary>
    public static (RuleFile File, List<string> Warnings) Build(
        string module, string kind, SaveRulesReply reply, string model, string sourceHash, DateTime utcNow)
    {
        var warnings = new List<string>();
        var file = new RuleFile
        {
            Module = module,
            Kind = kind,
            ComponentWeight = Math.Clamp(reply.ComponentWeight, 0, 100),
            GeneratedUtc = utcNow.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture),
            Model = model,
            SourceHash = sourceHash,
        };

        var i = 0;
        foreach (var d in reply.Rules)
        {
            i++;
            file.Rules.Add(new Rule
            {
                Id = "R" + i.ToString(CultureInfo.InvariantCulture),
                Name = d.Name.Trim(),
                Weight = Math.Max(0, d.Weight),
                Description = d.Description.Trim(),
                EvidenceHint = d.EvidenceHint.Trim(),
                RubricQuote = d.RubricQuote.Trim(),
            });
        }

        if (file.Rules.Count == 0) return (file, warnings);

        var sum = file.Rules.Sum(r => r.Weight);
        if (sum <= 0)
        {
            var even = Math.Round(100.0 / file.Rules.Count, 1);
            foreach (var r in file.Rules) r.Weight = even;
            warnings.Add($"The {kind} rule weights were all zero, so they were shared out equally.");
            sum = even * file.Rules.Count;
        }
        else if (sum < 95 || sum > 105)
        {
            warnings.Add($"The {kind} rule weights added up to {GradeCalculator.Format(sum)}, not 100, so they were rescaled. Check them with markscheck show --module {module} --kind {kind}.");
        }

        if (Math.Abs(sum - 100) > 1e-9) Rescale(file.Rules);
        return (file, warnings);
    }

    /// <summary>Scales weights to one decimal place so they add up to exactly 100.</summary>
    internal static void Rescale(List<Rule> rules)
    {
        var sum = rules.Sum(r => r.Weight);
        foreach (var r in rules) r.Weight = Math.Round(r.Weight * 100.0 / sum, 1, MidpointRounding.AwayFromZero);

        var drift = Math.Round(100.0 - rules.Sum(r => r.Weight), 1);
        if (Math.Abs(drift) > 1e-9)
        {
            var biggest = rules.OrderByDescending(r => r.Weight).First();
            biggest.Weight = Math.Round(biggest.Weight + drift, 1);
        }
    }
}
