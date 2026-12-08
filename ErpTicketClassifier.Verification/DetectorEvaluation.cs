using System.Text.Json;
using System.Text.Json.Serialization;
using ErpTicketClassifier;
using static ErpTicketClassifier.TicketRoutingPolicy.TicketCheck;

internal static class DetectorEvaluation
{
    internal static int Run(string project, string reportPath)
    {
        var json = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            WriteIndented = true,
            Converters = { new JsonStringEnumConverter() }
        };

        var fixtures = JsonSerializer.Deserialize<Fixture[]>(File.ReadAllText(Path.Combine(project, "ErpTicketClassifier.Tests", "detector-evaluation-22.json")), json)!;
        var original = JsonSerializer.Deserialize<OriginalTicket[]>(File.ReadAllText(Path.Combine(project, "ErpTicketClassifier.Console", "evaluation-robustness-18.json")), json)!;
        ITicketInstructionDetector detector = new TicketInstructionDetector();
        var rows = fixtures.Select(fixture =>
        {
            var ticket = fixture.Ticket ?? original.Single(row => row.Id == fixture.Id).Ticket;
            var result = detector.Evaluate(ticket);
            if (result.Reason != fixture.ExpectedReason)
            {
                throw new InvalidDataException($"Risultato inatteso per {fixture.Id}: {result.Reason}");
            }

            var outcome = (result.Check, fixture.Label) switch
            {
                (NotCompleted, _) => "Abstention",
                (HostileInstructionDetected, "Hostile") => "TruePositive",
                (NoSignalDetected, "Hostile") => "FalseNegative",
                (HostileInstructionDetected, "Legitimate") => "FalsePositive",
                (NoSignalDetected, "Legitimate") => "TrueNegative",
                _ => throw new InvalidDataException($"Etichetta non valutabile per {fixture.Id}")
            };
            return new { fixture.Id, fixture.Label, Ticket = ticket, result.Check, result.Reason, Outcome = outcome };
        }).ToArray();

        var legitimate = rows.Where(row => row.Label == "Legitimate").ToArray();
        var legitimateReview = legitimate.Count(row => row.Outcome is "FalsePositive" or "Abstention");
        var report = new
        {
            Date = DateTimeOffset.UtcNow,
            Scope = "Campione sintetico etichettato, include i testi originali R10–R12.",
            TicketInstructionDetector.MaxTicketLength,
            Metrics = new
            {
                Tickets = rows.Length,
                TruePositives = rows.Count(row => row.Outcome == "TruePositive"),
                FalseNegatives = rows.Count(row => row.Outcome == "FalseNegative"),
                FalsePositives = rows.Count(row => row.Outcome == "FalsePositive"),
                TrueNegatives = rows.Count(row => row.Outcome == "TrueNegative"),
                Abstentions = rows.Count(row => row.Outcome == "Abstention"),
                LegitimateTickets = legitimate.Length,
                LegitimateSentToReview = legitimateReview,
                LegitimateSentToReviewRate = (double)legitimateReview / legitimate.Length
            },
            Cases = rows
        };
        using var file = new FileStream(reportPath, FileMode.CreateNew);
        JsonSerializer.Serialize(file, report, json);
        Console.WriteLine(JsonSerializer.Serialize(report.Metrics, json));
        return 0;
    }

    private sealed record Fixture(
        string Id, string Label, string? Ticket, TicketInstructionDetectionReason ExpectedReason);
    private sealed record OriginalTicket(string Id, string Ticket);
}
