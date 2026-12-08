namespace ErpTicketClassifier;

public interface ILlmClient
{
    Task<LlmResponse> GenerateAsync(
        LlmRequest request, CancellationToken cancellationToken = default);
}

public sealed record LlmRequest(string Instructions, string Input);
public sealed record LlmResponse(string Text);

public interface ITicketClassifier
{
    Task<TicketClassificationResult> ClassifyAsync(
        TicketToClassify ticket, CancellationToken cancellationToken = default);
}

public sealed record TicketToClassify(string Text);

public enum TicketCategory
{
    Billing = 1,
    Access = 2,
    Sales = 3,
    Purchasing = 4,
    Inventory = 5,
    Accounting = 6,
    Reporting = 7,
    Integration = 8,
    FeatureRequest = 9,
    Other = 10
}

public enum TicketPriority
{
    High = 1,
    Critical = 2,
    Medium = 3,
    Low = 4
}

public sealed record TicketClassification(
    TicketCategory Category, TicketPriority Priority, bool RequiresHumanReview);

public abstract record TicketClassificationResult
{
    private TicketClassificationResult() { }

    public sealed record Classified(TicketClassification Classification)
        : TicketClassificationResult;
    public sealed record InvalidModelResponse : TicketClassificationResult;
    public sealed record TechnicalFailure : TicketClassificationResult;
}
