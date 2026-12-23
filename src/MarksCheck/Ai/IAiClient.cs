using System.Text.Json;
using System.Text.Json.Nodes;

namespace MarksCheck.Ai;

/// <summary>A tool the model is forced to call, so its reply always matches a schema.</summary>
internal sealed record ToolSpec(string Name, string Description, JsonObject InputSchema);

internal interface IAiClient
{
    /// <summary>
    /// Sends one request that forces a call to <paramref name="tool"/> and returns that call's input.
    /// The returned element is cloned, so it stays valid after the response document is disposed.
    /// </summary>
    Task<JsonElement> CallToolAsync(string system, string user, ToolSpec tool, CancellationToken ct);
}
