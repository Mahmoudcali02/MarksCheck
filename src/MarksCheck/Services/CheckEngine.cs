using System.Text.Json;
using MarksCheck.Ai;
using MarksCheck.Cli;
using MarksCheck.Models;

namespace MarksCheck.Services;

internal static class CheckEngine
{
    public const string NoVerdict = "The model returned no verdict for this rule";

    /// <summary>
    /// Sends the work and rules to the model and joins the findings back to the rules by id.
    /// Every rule appears exactly once in the result, in rule order.
    /// </summary>
    public static async Task<CheckResult> RunAsync(
        IAiClient client, RuleFile rules, string workLabel, string work, CancellationToken ct)
    {
        var system = Prompts.CheckSystem(rules.Kind);
        var user = Prompts.CheckUser(rules, workLabel, work);

        // Deserialise straight away: the element is only read here, never kept.
        var element = await client.GetJsonAsync(system, user, OutputSchemas.ReportFindings, ct).ConfigureAwait(false);
        FindingsReply reply;
        try
        {
            reply = element.Deserialize<FindingsReply>(Json.Options)
                    ?? throw new JsonException("empty reply");
        }
        catch (JsonException ex)
        {
            throw MarksCheckException.Api($"the model reply did not match the expected schema ({ex.Message}).");
        }

        return Join(rules, reply);
    }

    public static CheckResult Join(RuleFile rules, FindingsReply reply)
    {
        var result = new CheckResult
        {
            Module = rules.Module,
            Kind = rules.Kind,
            ComponentWeight = rules.ComponentWeight,
        };

        var known = new Dictionary<string, Rule>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in rules.Rules) known[r.Id] = r;

        var byId = new Dictionary<string, ModelFinding>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in reply.Findings)
        {
            var id = (f.RuleId ?? "").Trim();
            if (!known.ContainsKey(id))
            {
                result.Warnings.Add($"The model returned a finding for unknown rule id '{id}', which was ignored.");
                continue;
            }
            if (!byId.TryAdd(id, f))
                result.Warnings.Add($"The model returned more than one finding for {id}; the first was used.");
        }

        foreach (var rule in rules.Rules)
        {
            if (byId.TryGetValue(rule.Id, out var f))
            {
                result.Findings.Add(new Finding
                {
                    RuleId = rule.Id,
                    RuleName = rule.Name,
                    Weight = rule.Weight,
                    Status = f.Status,
                    Explanation = f.Explanation ?? "",
                    Evidence = f.Evidence ?? "",
                });
            }
            else
            {
                result.Findings.Add(new Finding
                {
                    RuleId = rule.Id,
                    RuleName = rule.Name,
                    Weight = rule.Weight,
                    Status = RuleStatus.Missing,
                    Explanation = NoVerdict,
                });
            }
        }

        result.Counts = GradeCalculator.Count(result.Findings);
        (result.ComponentPointsLost, result.ModulePointsLost) =
            GradeCalculator.Points(result.Findings, rules.ComponentWeight);
        return result;
    }
}
