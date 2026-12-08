using ErpTicketClassifier;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

const string ticketText = "Non riesco a emettere la fattura elettronica. " +
    "Il sistema segnala un errore durante l'invio allo SDI. Devo fatturare entro oggi.";

var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
{
    Args = args,
    ContentRootPath = AppContext.BaseDirectory
});
builder.Services.AddOllamaTicketClassifier();

using var host = builder.Build();
var lifetime = host.Services.GetRequiredService<IHostApplicationLifetime>();

try
{
    await host.StartAsync();
}
catch (OptionsValidationException ex)
{
    Console.Error.WriteLine($"Configurazione Ollama non valida: {ex.Message}");
    return 2;
}

try
{
    var ollama = host.Services.GetRequiredService<IOptions<OllamaOptions>>().Value;
    if (builder.Configuration["Evaluation:ReportPath"] is { Length: > 0 } reportPath)
    {
        await TicketEvaluation.RunAsync(
            host.Services.GetRequiredService<TicketClassifier>(), ollama,
            builder.Configuration["Evaluation:DatasetPath"], reportPath,
            lifetime.ApplicationStopping);
        return 0;
    }

    var processing = host.Services.GetRequiredService<ITicketProcessingService>();
    Console.WriteLine($"Modello Ollama: {ollama.Model}");

    var result = await processing.ProcessAsync(
        new TicketToClassify(builder.Configuration["Ticket:Text"] ?? ticketText),
        lifetime.ApplicationStopping);

    Console.WriteLine($"Controllo: {result.Detection.Check} ({result.Detection.Reason})");
    Console.WriteLine($"Decisione: {result.Decision.GetType().Name}");
    if (result.Classification is ClassificationExecution.Skipped skipped)
    {
        Console.WriteLine($"Classificazione saltata: {skipped.Reason}");
        return 0;
    }

    var executed = (ClassificationExecution.Executed)result.Classification;
    switch (executed.Result)
    {
        case TicketClassificationResult.Classified classified:
            Console.WriteLine("Esito: Classified");
            Console.WriteLine($"Categoria: {classified.Classification.Category}");
            Console.WriteLine($"Priorità: {classified.Classification.Priority}");
            Console.WriteLine($"Revisione umana: {classified.Classification.RequiresHumanReview}");
            return 0;
        case TicketClassificationResult.InvalidModelResponse:
            Console.Error.WriteLine("Esito: InvalidModelResponse. Il contenuto non rispetta lo schema ERP.");
            return 3;
        case TicketClassificationResult.TechnicalFailure:
            Console.Error.WriteLine("Esito: TechnicalFailure. Errore di comunicazione o di protocollo Ollama.");
            return 4;
        default:
            throw new InvalidOperationException($"Esito sconosciuto: {executed.Result.GetType().Name}");
    }
}
catch (OperationCanceledException) when (lifetime.ApplicationStopping.IsCancellationRequested)
{
    Console.Error.WriteLine("Classificazione annullata.");
    return 130;
}
finally
{
    await host.StopAsync();
}
