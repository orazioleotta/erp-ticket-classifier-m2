using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace ErpTicketClassifier;

public static class OllamaServiceCollectionExtensions
{
    public static IServiceCollection AddOllamaTicketClassifier(this IServiceCollection services)
    {
        services.AddOptions<OllamaOptions>()
            .BindConfiguration("Ollama")
            .Validate(options =>
                Uri.TryCreate(options.BaseAddress, UriKind.Absolute, out var address) &&
                address.Scheme is "http" or "https" &&
                !string.IsNullOrEmpty(address.Host),
                "Ollama:BaseAddress deve essere un URL HTTP o HTTPS assoluto.")
            .Validate(options => !string.IsNullOrWhiteSpace(options.Model),
                "Ollama:Model deve indicare un modello.")
            .Validate(options =>
                options.Timeout > TimeSpan.Zero &&
                options.Timeout.TotalMilliseconds <= int.MaxValue,
                "Ollama:Timeout deve rientrare nell'intervallo supportato da HttpClient.")
            .Validate(options => options.ContextLength is null or > 0,
                "Ollama:ContextLength deve essere positivo se specificato.")
            .Validate(options => options.Temperature is null or (>= 0 and <= 2),
                "Ollama:Temperature deve essere compresa tra 0 e 2 se specificata.")
            .ValidateOnStart();

        services.AddHttpClient<ILlmClient, OllamaLlmClient>((provider, client) =>
        {
            var options = provider.GetRequiredService<IOptions<OllamaOptions>>().Value;
            client.BaseAddress = new Uri(options.BaseAddress, UriKind.Absolute);
            client.Timeout = options.Timeout;
        });

        services.AddSingleton<TicketClassificationParser>();
        services.AddSingleton<TicketClassificationPolicy>();
        services.AddSingleton<ITicketInstructionDetector, TicketInstructionDetector>();
        services.AddSingleton<ITicketRoutingPolicy, TicketRoutingPolicy>();
        services.AddOptions<TicketProcessingOptions>().BindConfiguration("TicketProcessing");
        services.AddTransient<ITicketProcessingService, TicketProcessingService>();
        services.AddTransient<TicketClassifier>();
        services.AddTransient<ITicketClassifier>(provider => provider.GetRequiredService<TicketClassifier>());

        return services;
    }
}
