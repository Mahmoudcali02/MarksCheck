using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using MarksCheck.Cli;

namespace MarksCheck.Ai;

internal sealed class AnthropicClient : IAiClient
{
    public const string Endpoint = "https://api.anthropic.com/v1/messages";
    public const string ApiVersion = "2023-06-01";
    public const int MaxTokens = 16000; // thinking counts toward this limit too
    public const int MaxAttempts = 3;
    public static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(600);
    private static readonly int[] BackoffSeconds = [2, 4, 8];
    private static readonly HashSet<int> RetryableStatuses = [429, 500, 502, 503, 529];

    private readonly HttpClient _http;
    private readonly string _apiKey;
    private readonly string _model;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;

    public AnthropicClient(HttpClient http, string apiKey, string model,
        Func<TimeSpan, CancellationToken, Task>? delay = null)
    {
        _http = http;
        _apiKey = apiKey;
        _model = model;
        _delay = delay ?? ((span, ct) => Task.Delay(span, ct));
    }

    public static HttpClient CreateHttpClient() => new() { Timeout = RequestTimeout };

    public async Task<JsonElement> GetJsonAsync(string system, string user, OutputSchema schema, CancellationToken ct)
    {
        var body = BuildBody(system, user, schema);

        for (var attempt = 1; ; attempt++)
        {
            TimeSpan? retryAfter = null;
            string failure;

            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Post, Endpoint);
                request.Headers.Add("x-api-key", _apiKey);
                request.Headers.Add("anthropic-version", ApiVersion);
                request.Content = new StringContent(body, Encoding.UTF8, "application/json");

                using var response = await _http.SendAsync(request, ct).ConfigureAwait(false);
                var text = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);

                if (response.IsSuccessStatusCode)
                    return ExtractJson(text);

                var status = (int)response.StatusCode;
                failure = $"the API returned status {status}: {Redact(ErrorMessage(text))}";
                if (!RetryableStatuses.Contains(status))
                    throw MarksCheckException.Api(failure);

                retryAfter = ReadRetryAfter(response);
            }
            catch (HttpRequestException ex)
            {
                failure = $"could not reach the API: {Redact(ex.Message)}";
            }
            catch (TaskCanceledException) when (!ct.IsCancellationRequested)
            {
                failure = "the API request timed out";
            }

            if (attempt >= MaxAttempts)
                throw MarksCheckException.Api($"{failure} (gave up after {MaxAttempts} attempts).");

            var wait = retryAfter ?? TimeSpan.FromSeconds(BackoffSeconds[Math.Min(attempt - 1, BackoffSeconds.Length - 1)]);
            await _delay(wait, ct).ConfigureAwait(false);
        }
    }

    private string BuildBody(string system, string user, OutputSchema schema) =>
        new JsonObject
        {
            ["model"] = _model,
            ["max_tokens"] = MaxTokens,
            ["system"] = system,
            ["messages"] = new JsonArray(new JsonObject { ["role"] = "user", ["content"] = user }),
            ["output_config"] = new JsonObject
            {
                ["format"] = new JsonObject { ["type"] = "json_schema", ["schema"] = schema.Schema.DeepClone() },
            },
        }.ToJsonString();

    private static JsonElement ExtractJson(string responseText)
    {
        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(responseText);
        }
        catch (JsonException)
        {
            throw MarksCheckException.Api("the API reply was not valid JSON.");
        }

        using (doc)
        {
            var root = doc.RootElement;
            var stop = root.TryGetProperty("stop_reason", out var reason) ? reason.GetString() : null;
            if (stop == "max_tokens")
                throw MarksCheckException.Api("the reply was cut short because it hit the length limit. Try a smaller codebase or report.");
            if (stop == "refusal")
                throw MarksCheckException.Api("the model declined to answer this request.");
            // Only a completed turn is guaranteed to match the schema.
            if (stop != "end_turn")
                throw MarksCheckException.Api($"the model did not finish its reply (stop reason: {stop ?? "none"}).");

            // Thinking blocks can come first, so look for the text block rather than taking the first one.
            if (root.TryGetProperty("content", out var content) && content.ValueKind == JsonValueKind.Array)
            {
                foreach (var block in content.EnumerateArray())
                {
                    if (block.TryGetProperty("type", out var type) && type.GetString() == "text"
                        && block.TryGetProperty("text", out var text))
                    {
                        try
                        {
                            using var reply = JsonDocument.Parse(text.GetString() ?? "");
                            return reply.RootElement.Clone();
                        }
                        catch (JsonException)
                        {
                            throw MarksCheckException.Api("the model reply was not valid JSON.");
                        }
                    }
                }
            }
        }

        throw MarksCheckException.Api("the API reply did not contain any output.");
    }

    private static string ErrorMessage(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("error", out var err) && err.TryGetProperty("message", out var msg))
                return msg.GetString() ?? "unknown error";
        }
        catch (JsonException)
        {
        }
        return body.Length > 200 ? body[..200] : body;
    }

    private static TimeSpan? ReadRetryAfter(HttpResponseMessage response)
    {
        var header = response.Headers.RetryAfter;
        if (header?.Delta is { } delta) return delta;
        if (header?.Date is { } date)
        {
            var wait = date - DateTimeOffset.UtcNow;
            return wait > TimeSpan.Zero ? wait : TimeSpan.Zero;
        }
        if (response.Headers.TryGetValues("retry-after", out var values)
            && double.TryParse(values.FirstOrDefault(), NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds))
            return TimeSpan.FromSeconds(seconds);
        return null;
    }

    /// <summary>Makes sure the API key can never end up in an error message.</summary>
    private string Redact(string text) =>
        string.IsNullOrEmpty(_apiKey) ? text : text.Replace(_apiKey, "[redacted]", StringComparison.Ordinal);
}
