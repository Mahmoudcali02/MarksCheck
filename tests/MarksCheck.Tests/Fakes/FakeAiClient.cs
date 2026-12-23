using System.Text.Json;
using MarksCheck.Ai;

namespace MarksCheck.Tests.Fakes;

/// <summary>Returns canned JSON per tool name and records every call. Never touches the network.</summary>
internal sealed class FakeAiClient : IAiClient
{
    private readonly Dictionary<string, Queue<string>> _replies = new();

    public List<(string System, string User, string Tool)> Calls { get; } = new();

    public FakeAiClient Enqueue(string toolName, string json)
    {
        if (!_replies.TryGetValue(toolName, out var q)) _replies[toolName] = q = new Queue<string>();
        q.Enqueue(json);
        return this;
    }

    public Task<JsonElement> CallToolAsync(string system, string user, ToolSpec tool, CancellationToken ct)
    {
        Calls.Add((system, user, tool.Name));
        if (!_replies.TryGetValue(tool.Name, out var q) || q.Count == 0)
            throw new InvalidOperationException($"No canned reply for {tool.Name}");
        using var doc = JsonDocument.Parse(q.Dequeue());
        return Task.FromResult(doc.RootElement.Clone());
    }
}
