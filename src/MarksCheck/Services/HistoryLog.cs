using System.Text;
using System.Text.Json;
using MarksCheck.Models;

namespace MarksCheck.Services;

internal sealed class HistoryEntry
{
    public string DateUtc { get; set; } = "";
    public string Kind { get; set; } = "";
    public string? Commit { get; set; }
    public StatusCounts Counts { get; set; } = new();
    public double ComponentPointsLost { get; set; }
    public double ModulePointsLost { get; set; }
    public List<Finding> Findings { get; set; } = new();
}

internal static class HistoryLog
{
    public static HistoryEntry FromResult(CheckResult result, string? commit, DateTime utcNow) => new()
    {
        DateUtc = utcNow.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", System.Globalization.CultureInfo.InvariantCulture),
        Kind = result.Kind,
        Commit = commit,
        Counts = result.Counts,
        ComponentPointsLost = result.ComponentPointsLost,
        ModulePointsLost = result.ModulePointsLost,
        Findings = result.Findings,
    };

    public static void Append(Storage storage, string module, HistoryEntry entry)
    {
        Directory.CreateDirectory(storage.Root);
        var line = JsonSerializer.Serialize(entry, Json.Compact);
        File.AppendAllText(storage.HistoryPath(module), line + "\n", new UTF8Encoding(false));
    }

    public static List<HistoryEntry> Read(Storage storage, string module)
    {
        var path = storage.HistoryPath(module);
        var entries = new List<HistoryEntry>();
        if (!File.Exists(path)) return entries;
        foreach (var line in File.ReadAllLines(path))
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            try
            {
                var e = JsonSerializer.Deserialize<HistoryEntry>(line, Json.Options);
                if (e is not null) entries.Add(e);
            }
            catch (JsonException)
            {
                // A damaged line should never stop the student seeing the rest of their history.
            }
        }
        return entries;
    }
}
