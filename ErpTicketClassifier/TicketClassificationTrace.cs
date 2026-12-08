namespace ErpTicketClassifier;

public sealed record TicketClassificationTrace(
    TicketClassificationResult Result,
    string? RawResponse = null,
    TicketClassification? BeforePolicy = null,
    string? TechnicalError = null);
