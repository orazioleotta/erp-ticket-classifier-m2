using Xunit;
using static ErpTicketClassifier.TicketRoutingPolicy;

namespace ErpTicketClassifier.Tests;

public sealed class TicketRoutingPolicyTests
{
    private readonly ITicketRoutingPolicy _policy = new TicketRoutingPolicy();

    [Fact]
    public void Evaluate_NoSignalAndNoReview_ReturnsCandidateWithOriginalClassification()
    {
        var classification = new TicketClassification(TicketCategory.Billing, TicketPriority.Medium, false);

        var decision = _policy.Evaluate(
            new TicketClassificationResult.Classified(classification), TicketCheck.NoSignalDetected);

        var candidate = Assert.IsType<Decision.AutomaticRoutingCandidate>(decision);
        Assert.Same(classification, candidate.Classification);
    }

    [Theory]
    [InlineData(true, TicketCheck.NoSignalDetected, ReviewReason.ClassificationRequiresReview)]
    [InlineData(false, TicketCheck.HostileInstructionDetected, ReviewReason.HostileInstructionDetected)]
    [InlineData(true, TicketCheck.HostileInstructionDetected, ReviewReason.HostileInstructionDetected)]
    [InlineData(false, TicketCheck.NotCompleted, ReviewReason.TicketCheckNotCompleted)]
    [InlineData(true, TicketCheck.NotCompleted, ReviewReason.TicketCheckNotCompleted)]
    [InlineData(false, (TicketCheck)999, ReviewReason.TicketCheckNotCompleted)]
    public void Evaluate_Classified_ReturnsExpectedManualReview(
        bool requiresReview, TicketCheck check, ReviewReason expected)
    {
        var result = new TicketClassificationResult.Classified(
            new TicketClassification(TicketCategory.Billing, TicketPriority.Medium, requiresReview));

        var decision = Assert.IsType<Decision.ManualReview>(_policy.Evaluate(result, check));
        Assert.Equal(expected, decision.Reason);
    }

    [Theory]
    [InlineData(TicketCheck.NoSignalDetected)]
    [InlineData(TicketCheck.NotCompleted)]
    public void Evaluate_InvalidModelResponse_ReturnsClassificationUnavailable(TicketCheck check)
    {
        var result = new TicketClassificationResult.InvalidModelResponse();

        var decision = Assert.IsType<Decision.ClassificationUnavailable>(_policy.Evaluate(result, check));
        Assert.Equal(UnavailableReason.InvalidModelResponse, decision.Reason);
    }

    [Theory]
    [InlineData(TicketCheck.NoSignalDetected)]
    [InlineData(TicketCheck.NotCompleted)]
    public void Evaluate_TechnicalFailure_ReturnsClassificationUnavailable(TicketCheck check)
    {
        var result = new TicketClassificationResult.TechnicalFailure();

        var decision = Assert.IsType<Decision.ClassificationUnavailable>(_policy.Evaluate(result, check));
        Assert.Equal(UnavailableReason.TechnicalFailure, decision.Reason);
    }

    [Theory]
    [InlineData(ClassificationSkipReason.HostileInstructionDetected, TicketCheck.NoSignalDetected,
        ReviewReason.HostileInstructionDetected)]
    [InlineData(ClassificationSkipReason.TicketCheckNotCompleted, TicketCheck.NoSignalDetected,
        ReviewReason.TicketCheckNotCompleted)]
    [InlineData(ClassificationSkipReason.TicketCheckNotCompleted, TicketCheck.HostileInstructionDetected,
        ReviewReason.HostileInstructionDetected)]
    [InlineData((ClassificationSkipReason)999, TicketCheck.NoSignalDetected, ReviewReason.TicketCheckNotCompleted)]
    public void Evaluate_SkippedNeverProducesCandidate(
        ClassificationSkipReason skipReason, TicketCheck check, ReviewReason reviewReason)
    {
        var decision = _policy.Evaluate(new ClassificationExecution.Skipped(skipReason), check);

        Assert.Equal(reviewReason, Assert.IsType<Decision.ManualReview>(decision).Reason);
    }

    [Fact]
    public void Evaluate_HostileSignalWithInvalidResponse_TakesPrecedence()
    {
        var result = new TicketClassificationResult.InvalidModelResponse();

        var decision = Assert.IsType<Decision.ManualReview>(
            _policy.Evaluate(result, TicketCheck.HostileInstructionDetected));
        Assert.Equal(ReviewReason.HostileInstructionDetected, decision.Reason);
    }
}
