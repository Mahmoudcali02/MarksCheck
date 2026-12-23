using MarksCheck.Models;

namespace MarksCheck.Ai;

internal static class Prompts
{
    public static string InitSystem(string kind)
    {
        var component = kind == Kinds.Code
            ? "the coded project, judged from its source code"
            : "the written report, judged from its text";
        return "You turn a university module’s assessment brief and marking rubric into a checklist for one component of the assessment: "
               + component
               + ". Extract every distinct requirement that a marker could check in the submitted work, such as required methods, features, tests, sections, word limits, referencing style and presentation rules. "
               + "Give each rule a weight equal to its share of this component’s marks, based on the rubric, so that the weights add up to 100. "
               + "Also report this component’s share of the whole module mark as componentWeight. "
               + "Quote the rubric phrase that supports each rule. "
               + "Do not invent requirements that the brief and rubric do not state. "
               + "If the module has no such component, call the tool with componentWeight 0 and an empty rules list. "
               + "Call the save_rules tool with the result.";
    }

    public static string InitUser(string brief, string rubric) =>
        $"===== BRIEF =====\n{brief.Trim()}\n\n===== RUBRIC =====\n{rubric.Trim()}\n";

    public static string CheckSystem(string kind)
    {
        var subject = kind == Kinds.Code ? "codebase" : "report";
        return $"You are a strict but fair marker checking a student’s {subject} against a checklist taken from the module’s brief and rubric. "
               + "For each rule, decide whether the work meets it in full, meets it in part, or does not address it. "
               + "Base every decision only on what is present in the work shown. "
               + "In the explanation, say in one or two plain sentences what is there or what is missing. "
               + "In evidence, name the file and function, or the report section, that supports the decision. "
               + "Do not rewrite or suggest wording for the student’s work. "
               + "Call the report_findings tool with one finding for every rule id.";
    }

    public static string CheckUser(RuleFile rules, string workLabel, string work)
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine("RULES (return exactly one finding for each id):");
        foreach (var r in rules.Rules)
        {
            sb.AppendLine($"[{r.Id}] {r.Name}");
            sb.AppendLine($"  Requirement: {r.Description}");
            if (!string.IsNullOrWhiteSpace(r.EvidenceHint)) sb.AppendLine($"  Evidence hint: {r.EvidenceHint}");
            if (!string.IsNullOrWhiteSpace(r.RubricQuote)) sb.AppendLine($"  Rubric: {r.RubricQuote}");
        }
        sb.AppendLine();
        sb.AppendLine($"===== {workLabel} =====");
        sb.AppendLine(work);
        return sb.ToString();
    }
}
