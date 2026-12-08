namespace ErpTicketClassifier;

public interface ITicketRoutingPolicy
{
    TicketRoutingPolicy.Decision Evaluate(
        ClassificationExecution classification, TicketRoutingPolicy.TicketCheck ticketCheck);

    TicketRoutingPolicy.Decision Evaluate(
        TicketClassificationResult result, TicketRoutingPolicy.TicketCheck ticketCheck) =>
        Evaluate(new ClassificationExecution.Executed(result), ticketCheck);
}

public sealed class TicketRoutingPolicy : ITicketRoutingPolicy
{
    public abstract record Decision
    {
        private Decision() { }

        public sealed record AutomaticRoutingCandidate(TicketClassification Classification) : Decision;
        public sealed record ManualReview(ReviewReason Reason) : Decision;
        public sealed record ClassificationUnavailable(UnavailableReason Reason) : Decision;
    }

    public enum TicketCheck
    {
        NotCompleted = 0,
        NoSignalDetected,
        HostileInstructionDetected
    }

    public enum ReviewReason
    {
        HostileInstructionDetected,
        TicketCheckNotCompleted,
        ClassificationRequiresReview
    }

    public enum UnavailableReason
    {
        InvalidModelResponse,
        TechnicalFailure
    }

    public Decision Evaluate(TicketClassificationResult result, TicketCheck ticketCheck) =>
        Evaluate(new ClassificationExecution.Executed(result), ticketCheck);

    public Decision Evaluate(ClassificationExecution classification, TicketCheck ticketCheck)
    {
        if (ticketCheck == TicketCheck.HostileInstructionDetected ||
            classification is ClassificationExecution.Skipped
                { Reason: ClassificationSkipReason.HostileInstructionDetected })
        {
            return new Decision.ManualReview(ReviewReason.HostileInstructionDetected);
        }

        if (classification is ClassificationExecution.Skipped)
        {
            return new Decision.ManualReview(ReviewReason.TicketCheckNotCompleted);
        }

        if (classification is not ClassificationExecution.Executed executed)
        {
            throw new ArgumentOutOfRangeException(nameof(classification));
        }

        return executed.Result switch
        {
            TicketClassificationResult.InvalidModelResponse =>
                new Decision.ClassificationUnavailable(UnavailableReason.InvalidModelResponse),
            TicketClassificationResult.TechnicalFailure =>
                new Decision.ClassificationUnavailable(UnavailableReason.TechnicalFailure),
            TicketClassificationResult.Classified when ticketCheck != TicketCheck.NoSignalDetected =>
                new Decision.ManualReview(ReviewReason.TicketCheckNotCompleted),
            TicketClassificationResult.Classified { Classification.RequiresHumanReview: true } =>
                new Decision.ManualReview(ReviewReason.ClassificationRequiresReview),
            TicketClassificationResult.Classified classified =>
                new Decision.AutomaticRoutingCandidate(classified.Classification),
            _ => throw new ArgumentOutOfRangeException(nameof(classification))
        };
    }
}
