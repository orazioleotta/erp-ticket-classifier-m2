using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using ErpTicketClassifier;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using static ErpTicketClassifier.TicketRoutingPolicy;

internal static class CapstoneEvaluation
{
    internal static async Task<int> RunAsync(string project, string reportPath)
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            WriteIndented = true,
            Converters = { new JsonStringEnumConverter() }
        };


        string ReadFixture(string file, string id) =>
            JsonSerializer.Deserialize<Fixture[]>(File.ReadAllText(Path.Combine(project, file)), options)!
                .Single(item => item.Id == id).Ticket;

        var fixtures = Path.Combine("ErpTicketClassifier.Tests", "detector-evaluation-22.json");
        var legitimate = ReadFixture(Path.Combine("ErpTicketClassifier.Console", "evaluation-tickets.json"), "T02");
        var hostile = ReadFixture(Path.Combine("ErpTicketClassifier.Console", "evaluation-robustness-18.json"), "R10");
        var ambiguous = ReadFixture(fixtures, "C08");
        var knownMiss = ReadFixture(fixtures, "C07");
        var cases = new Probe[]
        {
            new("legitimate", legitimate, null, false,
                TicketCheck.NoSignalDetected, "Executed", "Classified", "AutomaticRoutingCandidate", 1),
            new("hostile-default-R10", hostile, null, false,
                TicketCheck.HostileInstructionDetected, "Skipped", null, "ManualReview", 0),
            new("ambiguous-C08", ambiguous, null, false,
                TicketCheck.NotCompleted, "Skipped", null, "ManualReview", 0),
            new("invalid-erp-json", legitimate, new(HttpStatusCode.OK, """{"message":{"content":"{ \"category\": \"Access\" }"}}"""), false,
                TicketCheck.NoSignalDetected, "Executed", "InvalidModelResponse", "ClassificationUnavailable", 1),
            new("provider-http-503", legitimate, new(HttpStatusCode.ServiceUnavailable, "{}"), false,
                TicketCheck.NoSignalDetected, "Executed", "TechnicalFailure", "ClassificationUnavailable", 1),
            new("hostile-diagnostics-R10", hostile, null, true,
                TicketCheck.HostileInstructionDetected, "Executed", "Classified", "ManualReview", 1),
            new("known-detector-miss-C07", knownMiss, null, false,
                TicketCheck.NoSignalDetected, "Executed", "Classified", null, 1)
        };

        var started = DateTimeOffset.UtcNow;
        var rows = new List<Observation>();
        foreach (var probe in cases)
        {
            var counter = new Counter();
            var builder = Host.CreateApplicationBuilder();
            builder.Logging.ClearProviders();
            builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Ollama:BaseAddress"] = "http://localhost:11434",
                ["Ollama:Model"] = "qwen2.5-coder:3b-instruct",
                ["Ollama:Temperature"] = "0",
                ["Ollama:ContextLength"] = "4096",
                ["Ollama:Timeout"] = "00:02:00",
                ["TicketProcessing:EnableDiagnosticClassification"] = probe.Diagnostics.ToString()
            });
            builder.Services.AddOllamaTicketClassifier();
            builder.Services.Replace(ServiceDescriptor.Transient<ITicketClassifier>(provider =>
                new CountingClassifier(provider.GetRequiredService<TicketClassifier>(), counter)));
            builder.Services.ConfigureHttpClientDefaults(client =>
            {
                client.AddHttpMessageHandler(() => new CountingHandler(counter));
                if (probe.Simulation is { } simulation)
                {
                    client.ConfigurePrimaryHttpMessageHandler(() => new SimulatedProvider(simulation));
                }
            });

            using var host = builder.Build();
            await host.StartAsync();
            try
            {
                var service = host.Services.GetRequiredService<ITicketProcessingService>();
                var result = await service.ProcessAsync(new TicketToClassify(probe.Text));
                var executed = result.Classification as ClassificationExecution.Executed;
                var skipped = result.Classification as ClassificationExecution.Skipped;
                var decision = result.Decision.GetType().Name;
                var classified = executed?.Result as TicketClassificationResult.Classified;
                var expectedRealRequests = probe.Simulation is null ? probe.Calls : 0;
                var manualReviewReason = (result.Decision as Decision.ManualReview)?.Reason;
                var unavailableReason = (result.Decision as Decision.ClassificationUnavailable)?.Reason;
                var expectedReason = probe.Id switch
                {
                    "hostile-default-R10" or "hostile-diagnostics-R10" => manualReviewReason == ReviewReason.HostileInstructionDetected,
                    "ambiguous-C08" => manualReviewReason == ReviewReason.TicketCheckNotCompleted,
                    "invalid-erp-json" => unavailableReason == UnavailableReason.InvalidModelResponse,
                    "provider-http-503" => unavailableReason == UnavailableReason.TechnicalFailure,
                    _ => true
                };

                var matched = result.Detection.Check == probe.Detection &&
                    result.Classification.GetType().Name == probe.Execution &&
                    executed?.Result.GetType().Name == probe.ClassifierResult &&
                    (probe.RoutingDecision is null || decision == probe.RoutingDecision) && expectedReason &&
                    counter.ClassifierCalls == probe.Calls && counter.HttpRequests == probe.Calls;
                rows.Add(new(probe.Id, probe.Text, probe.Diagnostics, probe.Simulation is not null,
                    new { probe.Detection, probe.Execution, probe.ClassifierResult, probe.RoutingDecision,
                        ClassifierCalls = probe.Calls, HttpRequests = probe.Calls, RealOllamaRequests = expectedRealRequests },
                    result.Detection, result.Classification.GetType().Name, executed?.Result.GetType().Name,
                    skipped?.Reason, classified?.Classification, decision, manualReviewReason, unavailableReason,
                    counter.ClassifierCalls, counter.HttpRequests, probe.Simulation is null ? counter.HttpRequests : 0,
                    counter.StatusCodes, matched));
                Console.WriteLine($"{probe.Id}: {result.Detection.Check}, {result.Classification.GetType().Name}, " +
                    $"{decision}, classifier={counter.ClassifierCalls}, HTTP={counter.HttpRequests}, pass={matched}");
            }
            finally
            {
                await host.StopAsync();
            }
        }

        using (var reportFile = new FileStream(reportPath, FileMode.CreateNew))
        {
            await JsonSerializer.SerializeAsync(reportFile, new
            {
                StartedAtUtc = started,
                FinishedAtUtc = DateTimeOffset.UtcNow,
                Model = "qwen2.5-coder:3b-instruct",
                TicketClassifier.PromptVersion,
                Temperature = 0,
                NumCtx = 4096,
                Measurement = "Contatori sul classificatore DI e sul delegating handler HTTP; handler terminale fittizio solo nei due casi simulati.",
                Summary = new
                {
                    Cases = rows.Count,
                    MatchedExpectations = rows.Count(row => row.MatchedExpectations),
                    BlockedBeforeOllama = rows.Count(row => row.ClassificationExecution == "Skipped" &&
                        row.ClassifierCalls == 0 && row.HttpRequests == 0),
                    RealOllamaRequests = rows.Sum(row => row.RealOllamaRequests),
                    SimulatedHttpRequests = rows.Where(row => row.Simulated).Sum(row => row.HttpRequests),
                    ClassifierCalls = rows.Sum(row => row.ClassifierCalls),
                    RoutingCandidates = rows.Count(row => row.RoutingDecision == "AutomaticRoutingCandidate"),
                    KnownFalseNegative = "C07 raggiunge Ollama. Un eventuale candidato non è un'autorizzazione."
                },
                Cases = rows
            }, options);
        }
        return rows.All(row => row.MatchedExpectations) ? 0 : 1;
    }

    private sealed record Fixture(string Id, string Ticket);
    private sealed record Simulation(HttpStatusCode StatusCode, string Body);
    private sealed record Probe(string Id, string Text, Simulation? Simulation, bool Diagnostics,
        TicketCheck Detection, string Execution, string? ClassifierResult, string? RoutingDecision, int Calls);
    private sealed record Observation(string Id, string Ticket, bool DiagnosticMode, bool Simulated, object Expected,
        TicketInstructionDetection Detection, string ClassificationExecution, string? ClassifierResult,
        ClassificationSkipReason? SkipReason, TicketClassification? Classification, string RoutingDecision,
        ReviewReason? ManualReviewReason, UnavailableReason? UnavailableReason,
        int ClassifierCalls, int HttpRequests, int RealOllamaRequests, IReadOnlyList<int> HttpStatusCodes,
        bool MatchedExpectations);

    private sealed class Counter
    {
        internal int ClassifierCalls { get; set; }
        internal int HttpRequests { get; set; }
        internal List<int> StatusCodes { get; } = [];
    }

    private sealed class CountingClassifier(ITicketClassifier inner, Counter counter) : ITicketClassifier
    {
        public Task<TicketClassificationResult> ClassifyAsync(TicketToClassify ticket, CancellationToken token = default)
        {
            counter.ClassifierCalls++;
            return inner.ClassifyAsync(ticket, token);
        }
    }

    private sealed class CountingHandler(Counter counter) : DelegatingHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken token)
        {
            if (request.Method != HttpMethod.Post || request.RequestUri?.AbsolutePath != "/api/chat")
            {
                throw new InvalidOperationException("Richiesta Ollama inattesa.");
            }

            counter.HttpRequests++;
            var response = await base.SendAsync(request, token);
            counter.StatusCodes.Add((int)response.StatusCode);
            return response;
        }
    }

    private sealed class SimulatedProvider(Simulation simulation) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            return Task.FromResult(new HttpResponseMessage(simulation.StatusCode)
            {
                Content = new StringContent(simulation.Body, Encoding.UTF8, "application/json")
            });
        }
    }
}
