using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;

namespace ErpTicketClassifier;

public sealed class OllamaLlmClient(
    HttpClient httpClient,
    IOptions<OllamaOptions> options) : ILlmClient
{
    private static readonly JsonSerializerOptions RequestJsonOptions = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public async Task<LlmResponse> GenerateAsync(
        LlmRequest request,
        CancellationToken cancellationToken = default)
    {
        var payload = new
        {
            model = options.Value.Model,
            stream = false,
            format = "json",
            options = options.Value.ContextLength is not null || options.Value.Temperature is not null
                ? new { num_ctx = options.Value.ContextLength, temperature = options.Value.Temperature }
                : null,
            messages = new[]
            {
                new { role = "system", content = request.Instructions },
                new { role = "user", content = request.Input }
            }
        };

        using var response = await httpClient.PostAsJsonAsync(
            "/api/chat", payload, RequestJsonOptions, cancellationToken);
        response.EnsureSuccessStatusCode();

        using var body = await response.Content.ReadAsStreamAsync(cancellationToken);

        JsonDocument envelope;
        try
        {
            envelope = await JsonDocument.ParseAsync(
                body, cancellationToken: cancellationToken);
        }
        catch (JsonException ex)
        {
            throw new HttpRequestException(
                "Ollama ha restituito una risposta HTTP con JSON malformato.", ex);
        }

        using (envelope)
        {
            if (envelope.RootElement.ValueKind != JsonValueKind.Object ||
                !envelope.RootElement.TryGetProperty("message", out var message) ||
                message.ValueKind != JsonValueKind.Object ||
                !message.TryGetProperty("content", out var content) ||
                content.ValueKind != JsonValueKind.String)
            {
                throw new HttpRequestException(
                    "La risposta di Ollama non contiene message.content come stringa.");
            }

            return new LlmResponse(content.GetString()!);
        }
    }
}
