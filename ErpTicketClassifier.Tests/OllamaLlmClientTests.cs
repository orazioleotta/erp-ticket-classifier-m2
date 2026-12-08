using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using Xunit;

namespace ErpTicketClassifier.Tests;

public sealed class OllamaLlmClientTests
{
    private const string Model = "m2-test-model";

    [Fact]
    public async Task GenerateAsync_PostsChatPayloadAndReturnsMessageContent()
    {
        const string instructions = "Classifica il ticket ERP.";
        const string ticket = "  Fattura n. 42\r\nInvio allo SDI fallito.  ";
        const string generatedText =
            """{"category":"FATTURAZIONE","priority":"HIGH","requiresHumanReview":true}""";

        using var http = CreateHttpClient(async (request, token) =>
        {
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Equal(new Uri("http://localhost:11434/api/chat"), request.RequestUri);
            Assert.NotNull(request.Content);
            Assert.Equal("application/json", request.Content.Headers.ContentType?.MediaType);

            var requestJson = await request.Content.ReadAsStringAsync(token);
            using var payload = JsonDocument.Parse(requestJson);
            var root = payload.RootElement;

            Assert.Equal(Model, root.GetProperty("model").GetString());
            Assert.False(root.GetProperty("stream").GetBoolean());
            Assert.Equal("json", root.GetProperty("format").GetString());
            Assert.Equal(4096, root.GetProperty("options").GetProperty("num_ctx").GetInt32());

            var messages = root.GetProperty("messages");
            Assert.Equal(2, messages.GetArrayLength());
            Assert.Equal("system", messages[0].GetProperty("role").GetString());
            Assert.Equal(instructions, messages[0].GetProperty("content").GetString());
            Assert.Equal("user", messages[1].GetProperty("role").GetString());
            Assert.Equal(ticket, messages[1].GetProperty("content").GetString());

            var envelope = JsonSerializer.Serialize(new
            {
                message = new { role = "assistant", content = generatedText },
                done = true
            });
            return JsonResponse(envelope);
        });

        var client = new OllamaLlmClient(http, Options.Create(new OllamaOptions
        {
            Model = Model,
            ContextLength = 4096
        }));

        var result = await client.GenerateAsync(new LlmRequest(instructions, ticket));

        Assert.Equal(generatedText, result.Text);
    }

    [Fact]
    public async Task GenerateAsync_SuccessResponseWithoutMessageContent_ThrowsHttpRequestException()
    {
        using var http = CreateHttpClient((_, _) => Task.FromResult(
            JsonResponse("""{"message":{"role":"assistant"},"done":true}""")));
        var client = new OllamaLlmClient(http, Options.Create(new OllamaOptions { Model = Model }));

        var error = await Assert.ThrowsAsync<HttpRequestException>(
            () => client.GenerateAsync(new LlmRequest("Classifica il ticket ERP.", "Ticket")));

        Assert.Contains("message.content", error.Message);
    }

    [Fact]
    public async Task GenerateAsync_ServiceUnavailable_ThrowsHttpRequestExceptionWithStatusCode()
    {
        using var http = CreateHttpClient((_, _) => Task.FromResult(
            new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)));
        var client = new OllamaLlmClient(http, Options.Create(new OllamaOptions { Model = Model }));

        var error = await Assert.ThrowsAsync<HttpRequestException>(
            () => client.GenerateAsync(new LlmRequest("Classifica il ticket ERP.", "Ticket")));

        Assert.Equal(HttpStatusCode.ServiceUnavailable, error.StatusCode);
    }

    [Fact]
    public async Task GenerateAsync_MalformedResponseJson_ThrowsHttpRequestException()
    {
        using var http = CreateHttpClient((_, _) => Task.FromResult(JsonResponse("{")));
        var client = new OllamaLlmClient(http, Options.Create(new OllamaOptions { Model = Model }));

        var error = await Assert.ThrowsAsync<HttpRequestException>(
            () => client.GenerateAsync(new LlmRequest("Classifica il ticket ERP.", "Ticket")));

        Assert.IsAssignableFrom<JsonException>(error.InnerException);
    }

    [Fact]
    public async Task GenerateAsync_ContentViolatesErpSchema_ReturnsContentUnchanged()
    {
        const string generatedText = "  {\r\n  \"category\": \"ASTROLOGIA\"\r\n}  ";
        var envelope = JsonSerializer.Serialize(new
        {
            message = new { role = "assistant", content = generatedText },
            done = true
        });
        using var http = CreateHttpClient((_, _) => Task.FromResult(JsonResponse(envelope)));
        var client = new OllamaLlmClient(http, Options.Create(new OllamaOptions { Model = Model }));

        var result = await client.GenerateAsync(new LlmRequest("Classifica il ticket ERP.", "Ticket"));

        Assert.Equal(generatedText, result.Text);
    }

    private static HttpClient CreateHttpClient(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send)
    {
        return new HttpClient(new FakeHttpMessageHandler(send))
        {
            BaseAddress = new Uri("http://localhost:11434/")
        };
    }

    private static HttpResponseMessage JsonResponse(string json)
    {
        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };
    }
}

internal sealed class FakeHttpMessageHandler(
    Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send)
    : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request, CancellationToken cancellationToken)
    {
        return send(request, cancellationToken);
    }
}
