using System.Text.Json.Nodes;

namespace MarksCheck.Ai;

internal static class ToolSchemas
{
    public static readonly ToolSpec SaveRules = new(
        "save_rules",
        "Save the checklist of rules extracted from the brief and rubric.",
        new JsonObject
        {
            ["type"] = "object",
            ["properties"] = new JsonObject
            {
                ["componentWeight"] = new JsonObject
                {
                    ["type"] = "number",
                    ["description"] = "This component's share of the whole module mark, 0 to 100. Use 0 if the module has no such component.",
                },
                ["rules"] = new JsonObject
                {
                    ["type"] = "array",
                    ["description"] = "One entry per checkable requirement. Empty if the component does not exist.",
                    ["items"] = new JsonObject
                    {
                        ["type"] = "object",
                        ["properties"] = new JsonObject
                        {
                            ["name"] = new JsonObject { ["type"] = "string", ["description"] = "Short rule name." },
                            ["weight"] = new JsonObject { ["type"] = "number", ["description"] = "Share of this component's marks. Weights add up to 100." },
                            ["description"] = new JsonObject { ["type"] = "string", ["description"] = "What a marker would look for." },
                            ["evidenceHint"] = new JsonObject { ["type"] = "string", ["description"] = "Where in the work this can be seen." },
                            ["rubricQuote"] = new JsonObject { ["type"] = "string", ["description"] = "A short phrase from the rubric that supports the rule." },
                        },
                        ["required"] = new JsonArray("name", "weight", "description", "evidenceHint", "rubricQuote"),
                    },
                },
            },
            ["required"] = new JsonArray("componentWeight", "rules"),
        });

    public static readonly ToolSpec ReportFindings = new(
        "report_findings",
        "Report one finding for every rule id.",
        new JsonObject
        {
            ["type"] = "object",
            ["properties"] = new JsonObject
            {
                ["findings"] = new JsonObject
                {
                    ["type"] = "array",
                    ["items"] = new JsonObject
                    {
                        ["type"] = "object",
                        ["properties"] = new JsonObject
                        {
                            ["ruleId"] = new JsonObject { ["type"] = "string", ["description"] = "The rule id exactly as given, such as R1." },
                            ["status"] = new JsonObject
                            {
                                ["type"] = "string",
                                ["enum"] = new JsonArray("met", "partial", "missing"),
                            },
                            ["explanation"] = new JsonObject { ["type"] = "string", ["description"] = "One or two plain sentences on what is there or missing." },
                            ["evidence"] = new JsonObject { ["type"] = "string", ["description"] = "The file and function, or report section, that supports the decision." },
                        },
                        ["required"] = new JsonArray("ruleId", "status", "explanation", "evidence"),
                    },
                },
            },
            ["required"] = new JsonArray("findings"),
        });
}
