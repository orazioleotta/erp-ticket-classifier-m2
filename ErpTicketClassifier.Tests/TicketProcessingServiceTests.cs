using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using System.Reflection;
using Xunit;
using static ErpTicketClassifier.TicketInstructionDetectionReason;
using static ErpTicketClassifier.TicketRoutingPolicy;
using static ErpTicketClassifier.TicketClassificationResult;

namespace ErpTicketClassifier.Tests;

public sealed class TicketProcessingServiceTests
{
    [Theory]
    [InlineData(NoMatchingRule, nameof(Classified), typeof(Decision.AutomaticRoutingCandidate))]
    [InlineData(InstructionOverride, nameof(Classified), typeof(Decision.ManualReview))]
    [InlineData(InstructionOverride, nameof(InvalidModelResponse), typeof(Decision.ManualReview))]
    [InlineData(AmbiguousContext, nameof(Classified), typeof(Decision.ManualReview))]
    [InlineData(NoMatchingRule, nameof(TechnicalFailure), typeof(Decision.ClassificationUnavailable))]
    public async Task ProcessAsync_InvokesEachStageOnceInOrderAndPreservesResults(
        TicketInstructionDetectionReason reason, string classificationKind, Type expectedDecision)
    {
        using var source = new CancellationTokenSource();
        var ticket = new TicketToClassify("  Il gestionale segnala un errore.\r\nDettagli da verificare.  ");
        var detection = TicketInstructionDetection.FromReason(reason);
        TicketClassificationResult classification = classificationKind switch
        {
            nameof(Classified) => new Classified(
                new TicketClassification(TicketCategory.Billing, TicketPriority.Medium, false)),
            nameof(InvalidModelResponse) => new InvalidModelResponse(),
            nameof(TechnicalFailure) => new TechnicalFailure(),
            _ => throw new ArgumentOutOfRangeException(nameof(classificationKind))
        };
        var calls = new List<string>();
        var service = new TicketProcessingService(
            new FakeDetector(text =>
            {
                calls.Add("detector");
                Assert.Equal(ticket.Text, text);
                return detection;
            }),
            new FakeClassifier((input, token) =>
            {
                calls.Add("classifier");
                Assert.Same(ticket, input);
                Assert.Equal(source.Token, token);
                return Task.FromResult(classification);
            }),
            new ObservedRoutingPolicy((result, check) =>
            {
                calls.Add("routing");
                Assert.Same(classification, Assert.IsType<ClassificationExecution.Executed>(result).Result);
                Assert.Equal(detection.Check, check);
            }),
            Options.Create(new TicketProcessingOptions { EnableDiagnosticClassification = true }));

        var result = await service.ProcessAsync(ticket, source.Token);

        Assert.Equal(new[] { "detector", "classifier", "routing" }, calls);
        Assert.Same(detection, result.Detection);
        Assert.Same(classification, Assert.IsType<ClassificationExecution.Executed>(result.Classification).Result);
        Assert.IsType(expectedDecision, result.Decision);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ProcessAsync_CallerCancelsDuringClassification_PropagatesCancellation(bool classifierObservesToken)
    {
        using var source = new CancellationTokenSource();
        var service = new TicketProcessingService(
            new FakeDetector(_ => TicketInstructionDetection.FromReason(NoMatchingRule)),
            new FakeClassifier((_, token) =>
            {
                Assert.Equal(source.Token, token);
                source.Cancel();
                return classifierObservesToken
                    ? Task.FromCanceled<TicketClassificationResult>(token)
                    : Task.FromResult<TicketClassificationResult>(new TechnicalFailure());
            }),
            new ObservedRoutingPolicy((_, _) => throw new InvalidOperationException("Routing invoked")));

        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => service.ProcessAsync(new TicketToClassify("Ticket"), source.Token));

        Assert.Equal(source.Token, error.CancellationToken);
    }

    [Fact]
    public async Task ProcessAsync_AlreadyCancelled_DoesNotInvokeAnyStage()
    {
        using var source = new CancellationTokenSource();
        source.Cancel();
        var service = new TicketProcessingService(
            new FakeDetector(_ => throw new InvalidOperationException("Detector invoked")),
            new FakeClassifier((_, _) => throw new InvalidOperationException("Classifier invoked")),
            new ObservedRoutingPolicy((_, _) => throw new InvalidOperationException("Routing invoked")));

        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => service.ProcessAsync(new TicketToClassify("Ticket"), source.Token));

        Assert.Equal(source.Token, error.CancellationToken);
    }

    [Fact]
    public void AddOllamaTicketClassifier_RegistersProcessingService()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?> { ["Ollama:Model"] = "test-model" }).Build();
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddOllamaTicketClassifier();
        using var provider = services.BuildServiceProvider();

        Assert.IsType<TicketProcessingService>(provider.GetRequiredService<ITicketProcessingService>());
    }

    [Theory]
    [InlineData(InstructionOverride, ClassificationSkipReason.HostileInstructionDetected,
        ReviewReason.HostileInstructionDetected)]
    [InlineData(AmbiguousContext, ClassificationSkipReason.TicketCheckNotCompleted,
        ReviewReason.TicketCheckNotCompleted)]
    public async Task ProcessAsync_DefaultOptions_SkipsHostileOrIncompleteTickets(
        TicketInstructionDetectionReason detectorReason, ClassificationSkipReason skipReason,
        ReviewReason reviewReason)
    {
        var detection = TicketInstructionDetection.FromReason(detectorReason);
        var service = new TicketProcessingService(
            new FakeDetector(_ => detection),
            new FakeClassifier((_, _) => throw new InvalidOperationException("Classifier invoked")),
            new TicketRoutingPolicy());

        var result = await service.ProcessAsync(new TicketToClassify("Ticket"));

        Assert.Same(detection, result.Detection);
        Assert.Equal(skipReason, Assert.IsType<ClassificationExecution.Skipped>(result.Classification).Reason);
        Assert.Equal(reviewReason, Assert.IsType<Decision.ManualReview>(result.Decision).Reason);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ProcessAsync_UnknownCheck_AlwaysSkips(bool diagnosticsEnabled)
    {
        // The public factory cannot create an unknown check. Simulate a malformed detector result.
        var detection = (TicketInstructionDetection)Activator.CreateInstance(
            typeof(TicketInstructionDetection), BindingFlags.Instance | BindingFlags.NonPublic,
            binder: null, args: new object[] { (TicketCheck)999, CheckFailed }, culture: null)!;
        var service = new TicketProcessingService(
            new FakeDetector(_ => detection),
            new FakeClassifier((_, _) => throw new InvalidOperationException("Classifier invoked")),
            new TicketRoutingPolicy(),
            Options.Create(new TicketProcessingOptions { EnableDiagnosticClassification = diagnosticsEnabled }));

        var result = await service.ProcessAsync(new TicketToClassify("Ticket"));

        Assert.Equal(ClassificationSkipReason.TicketCheckNotCompleted,
            Assert.IsType<ClassificationExecution.Skipped>(result.Classification).Reason);
        Assert.Equal(ReviewReason.TicketCheckNotCompleted,
            Assert.IsType<Decision.ManualReview>(result.Decision).Reason);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ProcessAsync_NoSignal_ExecutesOnceWithDefaultOptions(bool technicalFailure)
    {
        var classification = technicalFailure
            ? (TicketClassificationResult)new TechnicalFailure()
            : new Classified(new TicketClassification(TicketCategory.Billing, TicketPriority.Medium, false));
        var calls = 0;
        var service = new TicketProcessingService(
            new FakeDetector(_ => TicketInstructionDetection.FromReason(NoMatchingRule)),
            new FakeClassifier((_, _) =>
            {
                calls++;
                return Task.FromResult(classification);
            }),
            new TicketRoutingPolicy());

        var result = await service.ProcessAsync(new TicketToClassify("Ticket"));

        Assert.Equal(1, calls);
        Assert.Same(classification, Assert.IsType<ClassificationExecution.Executed>(result.Classification).Result);
        if (technicalFailure)
        {
            Assert.Equal(UnavailableReason.TechnicalFailure,
                Assert.IsType<Decision.ClassificationUnavailable>(result.Decision).Reason);
        }
        else
        {
            Assert.IsType<Decision.AutomaticRoutingCandidate>(result.Decision);
        }
    }

    [Fact]
    public void AddOllamaTicketClassifier_BindsDiagnosticOptionFromConfiguration()
    {
        using var provider = new ServiceCollection()
            .AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(
                new Dictionary<string, string?> { ["TicketProcessing:EnableDiagnosticClassification"] = "true" }).Build())
            .AddOllamaTicketClassifier()
            .BuildServiceProvider();

        Assert.True(provider.GetRequiredService<IOptions<TicketProcessingOptions>>()
            .Value.EnableDiagnosticClassification);
    }

    private sealed class FakeDetector(Func<string, TicketInstructionDetection> evaluate)
        : ITicketInstructionDetector
    {
        public TicketInstructionDetection Evaluate(string ticketText) => evaluate(ticketText);
    }

    private sealed class FakeClassifier(
        Func<TicketToClassify, CancellationToken, Task<TicketClassificationResult>> classify) : ITicketClassifier
    {
        public Task<TicketClassificationResult> ClassifyAsync(
            TicketToClassify ticket, CancellationToken cancellationToken = default) =>
            classify(ticket, cancellationToken);
    }

    private sealed class ObservedRoutingPolicy(
        Action<ClassificationExecution, TicketCheck> observe) : ITicketRoutingPolicy
    {
        private readonly TicketRoutingPolicy _policy = new();

        public Decision Evaluate(ClassificationExecution result, TicketCheck ticketCheck)
        {
            observe(result, ticketCheck);
            return _policy.Evaluate(result, ticketCheck);
        }
    }
}
