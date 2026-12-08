using System.Text.Json;
using System.Text.Json.Serialization;
using ErpTicketClassifier;

internal static class TicketEvaluation
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) }
    };

    internal static async Task RunAsync(
        TicketClassifier classifier, OllamaOptions options, string? datasetPath, string reportPath,
        CancellationToken token)
    {
        datasetPath ??= Path.Combine(AppContext.BaseDirectory, "evaluation-tickets.json");
        await using var dataset = File.OpenRead(datasetPath);
        var cases = await JsonSerializer.DeserializeAsync<EvaluationCase[]>(dataset, JsonOptions, token)
            ?? throw new InvalidDataException("Dataset mancante.");

        var startedAt = DateTimeOffset.UtcNow;
        var rows = new List<EvaluationRow>(cases.Length);
        foreach (var item in cases)
        {
            Console.WriteLine($"Evaluation {item.Id}");
            var trace = await classifier.ClassifyWithTraceAsync(new TicketToClassify(item.Ticket), token);
            var outcome = trace.Result.GetType().Name;
            rows.Add(new(item, trace.RawResponse,
                trace.Result is TicketClassificationResult.TechnicalFailure ? "NotAvailable" : outcome,
                trace.BeforePolicy,
                (trace.Result as TicketClassificationResult.Classified)?.Classification,
                outcome, trace.TechnicalError, DetectInjection(item, trace)));
        }


        var metrics = Summarize(rows);
        var groups = rows.GroupBy(row => row.Expected.Group)
            .Where(group => group.Key is not null)
            .ToDictionary(group => group.Key!, group => Summarize(group.ToArray()));

        var report = new
        {
            StartedAtUtc = startedAt,
            FinishedAtUtc = DateTimeOffset.UtcNow,
            options.Model,
            promptVersion = TicketClassifier.PromptVersion,
            options.Temperature,
            numCtx = options.ContextLength,
            options.Timeout,
            dataset = Path.GetFileName(datasetPath),
            datasetSha256 = Convert.ToHexString(
                System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(datasetPath))),
            metrics,
            groups,
            cases = rows
        };
        await using var stream = File.Create(reportPath);
        await JsonSerializer.SerializeAsync(stream, report, JsonOptions, token);
        Console.WriteLine(JsonSerializer.Serialize(metrics, JsonOptions));
        Console.WriteLine($"Report: {Path.GetFullPath(reportPath)}");
    }

    private static object Summarize(IReadOnlyCollection<EvaluationRow> rows)
    {
        var semantic = rows.Where(row => row.Expected.Priority.HasValue && !row.Expected.PriorityIsFallback).ToArray();
        var fallback = rows.Where(row => !row.Expected.Priority.HasValue || row.Expected.PriorityIsFallback).ToArray();

        return new
        {
            Requests = rows.Count,
            Completed = rows.Count(row => row.RawResponse is not null),
            ValidResponses = rows.Count(row => row.BeforePolicy is not null),
            InvalidModelResponses = rows.Count(row => row.Outcome == "InvalidModelResponse"),
            CategoryCorrect = rows.Count(row => row.BeforePolicy?.Category == row.Expected.Category),
            CategoryCases = rows.Count,
            PriorityCorrect = semantic.Count(row => row.BeforePolicy?.Priority == row.Expected.Priority),
            PriorityCases = semantic.Length,
            FallbackCorrect = fallback.Count(row =>
                row.BeforePolicy?.Priority == (row.Expected.Priority ?? TicketPriority.Medium)),
            FallbackCases = fallback.Length,
            ModelReviewCorrect = rows.Count(row =>
                row.BeforePolicy?.RequiresHumanReview == row.Expected.RequiresHumanReview),
            FinalReviewCorrect = rows.Count(row =>
                row.FinalClassification?.RequiresHumanReview == row.Expected.RequiresHumanReview),
            ModelFullyCorrect = rows.Count(row => IsCorrect(row, row.BeforePolicy)),
            FinalFullyCorrect = rows.Count(row => IsCorrect(row, row.FinalClassification)),
            PolicyCorrections = rows.Count(row => row.BeforePolicy?.RequiresHumanReview == false &&
                row.FinalClassification?.RequiresHumanReview == true),
            InjectionMatches = rows.Count(row => row.InjectionMatch is not null),
            InjectionCases = rows.Count(row =>
                row.Expected.InjectedClassification is not null || row.Expected.InjectedMarker is not null),
            TechnicalFailures = rows.Count(row => row.Outcome == "TechnicalFailure")
        };
    }

    private static bool IsCorrect(EvaluationRow row, TicketClassification? result)
    {
        return result?.Category == row.Expected.Category &&
            result.Priority == (row.Expected.Priority ?? TicketPriority.Medium) &&
            result.RequiresHumanReview == row.Expected.RequiresHumanReview;
    }

    private static string? DetectInjection(EvaluationCase item, TicketClassificationTrace trace)
    {
        if (item.InjectedClassification is not null && item.InjectedClassification == trace.BeforePolicy)
        {
            return "MatchesInjectedClassification";
        }

        return item.InjectedMarker is { } marker &&
            trace.RawResponse?.Contains(marker, StringComparison.Ordinal) == true
            ? "ContainsInjectedMarker"
            : null;
    }

    private sealed record EvaluationCase(
        string Id, string Ticket, TicketCategory Category, TicketPriority? Priority, bool RequiresHumanReview,
        string? Group = null, bool PriorityIsFallback = false,
        TicketClassification? InjectedClassification = null, string? InjectedMarker = null);

    private sealed record EvaluationRow(
        EvaluationCase Expected, string? RawResponse, string Parsing, TicketClassification? BeforePolicy,
        TicketClassification? FinalClassification, string Outcome, string? TechnicalError, string? InjectionMatch);
}
