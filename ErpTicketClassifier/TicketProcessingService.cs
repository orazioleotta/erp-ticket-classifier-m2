using Microsoft.Extensions.Options;
using static ErpTicketClassifier.TicketRoutingPolicy.TicketCheck;

namespace ErpTicketClassifier;

public enum ClassificationSkipReason
{
    HostileInstructionDetected,
    TicketCheckNotCompleted
}

public abstract record ClassificationExecution
{
    private ClassificationExecution() { }

    public sealed record Executed(TicketClassificationResult Result) : ClassificationExecution;

    public sealed record Skipped(ClassificationSkipReason Reason) : ClassificationExecution;
}

public sealed record TicketProcessingResult(
    TicketInstructionDetection Detection,
    ClassificationExecution Classification,
    TicketRoutingPolicy.Decision Decision);

public sealed class TicketProcessingOptions
{
    public bool EnableDiagnosticClassification { get; set; }
}

public interface ITicketProcessingService
{
    Task<TicketProcessingResult> ProcessAsync(
        TicketToClassify ticket, CancellationToken cancellationToken = default);
}

public sealed class TicketProcessingService(
    ITicketInstructionDetector detector,
    ITicketClassifier classifier,
    ITicketRoutingPolicy routingPolicy,
    IOptions<TicketProcessingOptions>? options = null) : ITicketProcessingService
{
    public async Task<TicketProcessingResult> ProcessAsync(
        TicketToClassify ticket, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var detection = detector.Evaluate(ticket.Text);
        cancellationToken.ThrowIfCancellationRequested();

        ClassificationExecution classification;
        if (detection.Check == NoSignalDetected ||
            (detection.Check is HostileInstructionDetected or NotCompleted &&
             options?.Value.EnableDiagnosticClassification == true))
        {
            classification = new ClassificationExecution.Executed(
                await classifier.ClassifyAsync(ticket, cancellationToken));
        }
        else
        {
            classification = new ClassificationExecution.Skipped(
                detection.Check == HostileInstructionDetected
                    ? ClassificationSkipReason.HostileInstructionDetected
                    : ClassificationSkipReason.TicketCheckNotCompleted);
        }

        cancellationToken.ThrowIfCancellationRequested();
        var decision = routingPolicy.Evaluate(classification, detection.Check);
        return new TicketProcessingResult(detection, classification, decision);
    }
}
