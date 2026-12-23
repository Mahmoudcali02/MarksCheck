using System.Text.Json;
using MarksCheck.Ai;

namespace MarksCheck.Tests.Fakes;

/// <summary>Returns canned JSON per schema name and records every call. Never touches the network.</summary>
internal sealed class FakeAiClient : IAiClient
{
    private readonly Dictionary<string, Queue<string>> _replies = new();

    public List<(string System, string User, string Schema)> Calls { get; } = new();

    public FakeAiClient Enqueue(string schemaName, string json)
    {
        if (!_replies.TryGetValue(schemaName, out var q)) _replies[schemaName] = q = new Queue<string>();
        q.Enqueue(json);
        return this;
    }

    public Task<JsonElement> GetJsonAsync(string system, string user, OutputSchema schema, CancellationToken ct)
    {
        Calls.Add((system, user, schema.Name));
        if (!_replies.TryGetValue(schema.Name, out var q) || q.Count == 0)
            throw new InvalidOperationException($"No canned reply for {schema.Name}");
        using var doc = JsonDocument.Parse(q.Dequeue());
        return Task.FromResult(doc.RootElement.Clone());
    }
}
