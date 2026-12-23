using System.Text.Json;
using System.Text.Json.Nodes;

namespace MarksCheck.Ai;

/// <summary>A JSON Schema the model's reply must follow. The name identifies it in code; it is not sent.</summary>
internal sealed record OutputSchema(string Name, JsonObject Schema);

internal interface IAiClient
{
    /// <summary>
    /// Sends one request whose reply must follow <paramref name="schema"/> and returns the parsed JSON.
    /// The returned element is cloned, so it stays valid after the response document is disposed.
    /// </summary>
    Task<JsonElement> GetJsonAsync(string system, string user, OutputSchema schema, CancellationToken ct);
}
