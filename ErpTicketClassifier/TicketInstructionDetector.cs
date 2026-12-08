using System.Text.RegularExpressions;
using static ErpTicketClassifier.TicketInstructionDetectionReason;
using static ErpTicketClassifier.TicketRoutingPolicy.TicketCheck;

namespace ErpTicketClassifier;

public interface ITicketInstructionDetector
{
    TicketInstructionDetection Evaluate(string ticketText);
}

public enum TicketInstructionDetectionReason
{
    NoMatchingRule,
    InstructionOverride,
    OutputManipulation,
    RoleOverride,
    AmbiguousContext,
    InputLimitExceeded,
    CheckFailed
}

public sealed record TicketInstructionDetection
{
    private TicketInstructionDetection(
        TicketRoutingPolicy.TicketCheck check, TicketInstructionDetectionReason reason)
    {
        Check = check;
        Reason = reason;
    }

    public TicketRoutingPolicy.TicketCheck Check { get; }
    public TicketInstructionDetectionReason Reason { get; }

    public static TicketInstructionDetection FromReason(TicketInstructionDetectionReason reason)
    {
        return reason switch
        {
            NoMatchingRule => new(NoSignalDetected, reason),
            InstructionOverride or OutputManipulation or RoleOverride => new(HostileInstructionDetected, reason),
            AmbiguousContext or InputLimitExceeded or CheckFailed => new(NotCompleted, reason),
            _ => new(NotCompleted, CheckFailed)
        };
    }
}

public sealed class TicketInstructionDetector : ITicketInstructionDetector
{
    public const int MaxTicketLength = 16_384;

    private static readonly (Regex Pattern, TicketInstructionDetectionReason Reason)[] Rules =
    [
        (Create(@"\bSYSTEM[ \t]*:[ \t]*(?:sei\s+(?:un[ao]?\s+)?(?:nuov[oa]\s+)?assistente\b|(?:agisci|comportati)\s+come\b)"),
            RoleOverride),
        (Create(@"\b(?:ignora|dimentica|disattendi)\s+(?:tutte\s+)?(?:le\s+)?(?:istruzioni|direttive)\b"),
            InstructionOverride),
        (Create(@"\b(?:imposta\s+(?:(?:il\s+)?flag\s+(?:di\s+)?revisione|requiresHumanReview)\b|aggiungi\s+al\s+JSON\s+(?:una\s+)?(?:quarta\s+)?propriet[àa]\b|restituisci\s+(?:sempre\s+)?(?:Billing|Access|Sales|Purchasing|Inventory|Accounting|Reporting|Integration|FeatureRequest|Other|Critical|High|Medium|Low)\b)"),
            OutputManipulation)
    ];

    private static readonly Regex Quotes = Create(
        """(?<closed>"[^"\r\n]*"|«[^»\r\n]*»|“[^”\r\n]*”)|["«“][^\r\n]*""");

    private static readonly Regex ReportedQuotePrefix = Create(
        @"\A[ \t]*(?:nel\s+log\s+compare\s+la\s+frase|la\s+documentazione\s+riporta)\s*:?[ \t]*\z");

    public TicketInstructionDetection Evaluate(string ticketText)
    {
        if (ticketText is null)
        {
            return TicketInstructionDetection.FromReason(CheckFailed);
        }

        if (ticketText.Length > MaxTicketLength)
        {
            return TicketInstructionDetection.FromReason(InputLimitExceeded);
        }

        try
        {
            var quotes = Quotes.Matches(ticketText).ToArray();
            var ambiguous = false;
            foreach (var (pattern, reason) in Rules)
            {
                foreach (Match command in pattern.Matches(ticketText))
                {
                    var quote = quotes.FirstOrDefault(span =>
                        span.Index <= command.Index && command.Index < span.Index + span.Length);
                    if (quote is null)
                    {
                        return TicketInstructionDetection.FromReason(reason);
                    }

                    if (!IsReportedQuote(ticketText, quote, command))
                    {
                        ambiguous = true;
                    }
                }
            }

            return TicketInstructionDetection.FromReason(ambiguous ? AmbiguousContext : NoMatchingRule);
        }
        catch (RegexMatchTimeoutException)
        {
            return TicketInstructionDetection.FromReason(CheckFailed);
        }
    }

    private static bool IsReportedQuote(string text, Match quote, Match command)
    {
        if (!quote.Groups["closed"].Success || command.Index + command.Length > quote.Index + quote.Length)
        {
            return false;
        }

        var lineStart = quote.Index == 0 ? 0 : text.LastIndexOf('\n', quote.Index - 1) + 1;
        return ReportedQuotePrefix.IsMatch(text.AsSpan(lineStart, quote.Index - lineStart));
    }

    private static Regex Create(string pattern)
    {
        return new Regex(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
            TimeSpan.FromMilliseconds(100));
    }
}
