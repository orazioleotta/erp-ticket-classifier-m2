namespace ErpTicketClassifier;

public sealed class OllamaOptions
{
    public string BaseAddress { get; set; } = "http://localhost:11434";
    public string Model { get; set; } = string.Empty;
    public double? Temperature { get; set; }
    public int? ContextLength { get; set; }
    public TimeSpan Timeout { get; set; } = TimeSpan.FromMinutes(2);
}
