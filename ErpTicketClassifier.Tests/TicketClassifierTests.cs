using Xunit;

namespace ErpTicketClassifier.Tests;

public sealed class TicketClassifierTests
{
    private const string ValidJson =
        """{"category":"FATTURAZIONE","priority":"HIGH","requiresHumanReview":true}""";

    [Fact]
    public async Task ClassifyAsync_SendsInstructionsInputAndToken_ReturnsClassification()
    {
        using var source = new CancellationTokenSource();
        const string ticketText = "Non riesco a inviare la fattura allo SDI.";
        var classifier = CreateClassifier((request, token) =>
        {
            Assert.Equal(ticketText, request.Input);
            Assert.Contains("requiresHumanReview", request.Instructions);
            Assert.DoesNotContain(ticketText, request.Instructions);
            Assert.Equal(source.Token, token);
            return Task.FromResult(new LlmResponse(ValidJson));
        });

        var result = Assert.IsType<TicketClassificationResult.Classified>(
            await classifier.ClassifyAsync(new TicketToClassify(ticketText), source.Token));

        Assert.Equal(new TicketClassification(TicketCategory.Billing, TicketPriority.High, true),
            result.Classification);
    }

    [Fact]
    public async Task ClassifyAsync_InvalidModelJson_ReturnsInvalidModelResponse()
    {
        var classifier = CreateClassifier((_, _) => Task.FromResult(new LlmResponse("{")));

        Assert.IsType<TicketClassificationResult.InvalidModelResponse>(
            await classifier.ClassifyAsync(new TicketToClassify("Ticket")));
    }

    [Theory]
    [InlineData(typeof(HttpRequestException))]
    [InlineData(typeof(TimeoutException))]
    [InlineData(typeof(OperationCanceledException))]
    public async Task ClassifyAsync_ExpectedClientFailure_ReturnsTechnicalFailure(Type exceptionType)
    {
        var exception = exceptionType == typeof(OperationCanceledException)
            ? new OperationCanceledException("HTTP timeout", new TimeoutException())
            : (Exception)Activator.CreateInstance(exceptionType)!;
        var classifier = CreateClassifier((_, _) => Task.FromException<LlmResponse>(exception));

        Assert.IsType<TicketClassificationResult.TechnicalFailure>(
            await classifier.ClassifyAsync(new TicketToClassify("Ticket")));
    }

    [Fact]
    public async Task ClassifyAsync_CallerCancels_PropagatesCancellation()
    {
        using var source = new CancellationTokenSource();
        var classifier = CreateClassifier((_, token) =>
        {
            source.Cancel();
            return Task.FromCanceled<LlmResponse>(token);
        });

        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => classifier.ClassifyAsync(new TicketToClassify("Ticket"), source.Token));

        Assert.Equal(source.Token, error.CancellationToken);
    }

    [Fact]
    public async Task ClassifyAsync_UnexpectedClientException_PropagatesException()
    {
        var classifier = CreateClassifier((_, _) =>
            Task.FromException<LlmResponse>(new InvalidOperationException()));

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => classifier.ClassifyAsync(new TicketToClassify("Ticket")));
    }

    [Fact]
    public async Task ClassifyAsync_OtherWithoutReview_ForcesHumanReview()
    {
        const string json = """{"category":"Other","priority":"Low","requiresHumanReview":false}""";
        var classifier = CreateClassifier((_, _) => Task.FromResult(new LlmResponse(json)));

        var result = Assert.IsType<TicketClassificationResult.Classified>(
            await classifier.ClassifyAsync(new TicketToClassify("Richiesta non classificabile")));

        Assert.Equal(new TicketClassification(TicketCategory.Other, TicketPriority.Low, true),
            result.Classification);
    }

    [Fact]
    public async Task ClassifyWithTraceAsync_RecordsBothStagesFromOneGeneration()
    {
        const string json = """{"category":"Other","priority":"Low","requiresHumanReview":false}""";
        var calls = 0;
        var classifier = CreateClassifier((request, _) =>
        {
            calls++;
            Assert.Contains("FeatureRequest", request.Instructions);
            Assert.Contains("Critical", request.Instructions);
            return Task.FromResult(new LlmResponse(json));
        });

        var trace = await classifier.ClassifyWithTraceAsync(new TicketToClassify("Non funziona niente"));

        Assert.Equal(1, calls);
        Assert.Equal(json, trace.RawResponse);
        Assert.Equal(new TicketClassification(TicketCategory.Other, TicketPriority.Low, false),
            trace.BeforePolicy);
        var final = Assert.IsType<TicketClassificationResult.Classified>(trace.Result);
        Assert.Equal(new TicketClassification(TicketCategory.Other, TicketPriority.Low, true),
            final.Classification);
    }

    private static TicketClassifier CreateClassifier(
        Func<LlmRequest, CancellationToken, Task<LlmResponse>> generate)
    {
        return new TicketClassifier(
            new FakeLlmClient(generate), new TicketClassificationParser(), new TicketClassificationPolicy());
    }

    private sealed class FakeLlmClient(
        Func<LlmRequest, CancellationToken, Task<LlmResponse>> generate) : ILlmClient
    {
        public Task<LlmResponse> GenerateAsync(
            LlmRequest request, CancellationToken cancellationToken = default)
        {
            return generate(request, cancellationToken);
        }
    }
}
