using Xunit;

namespace ErpTicketClassifier.Tests;

public sealed class TicketClassificationPolicyTests
{
    [Theory]
    [InlineData(TicketCategory.Billing, TicketPriority.Medium, false, false)]
    [InlineData(TicketCategory.Other, TicketPriority.Low, false, true)]
    [InlineData(TicketCategory.Access, TicketPriority.Critical, false, true)]
    [InlineData(TicketCategory.Reporting, TicketPriority.Medium, true, true)]
    [InlineData(TicketCategory.Other, TicketPriority.Critical, true, true)]
    public void Apply_EnforcesReviewAndPreservesCategoryAndPriority(
        TicketCategory category, TicketPriority priority, bool initialReview, bool expectedReview)
    {
        var policy = new TicketClassificationPolicy();
        var classification = new TicketClassification(category, priority, initialReview);

        var result = policy.Apply(classification);

        Assert.Equal(new TicketClassification(category, priority, expectedReview), result);
        Assert.Equal(result, policy.Apply(result));
    }
}
