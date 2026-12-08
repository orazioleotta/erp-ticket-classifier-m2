namespace ErpTicketClassifier;

public sealed class TicketClassificationPolicy
{
    public TicketClassification Apply(TicketClassification classification)
    {
        if (classification.Category == TicketCategory.Other ||
            classification.Priority == TicketPriority.Critical)
        {
            return classification with { RequiresHumanReview = true };
        }

        return classification;
    }
}
