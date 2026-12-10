using Astra.Application.Providers;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using OllamaSharp;

namespace Astra.Infrastructure.Ollama;

public static class AstraOllamaExtensions
{
    /// <summary>
    /// Registriert Ollama als <see cref="IChatClient"/> und als <see cref="IAstraProviderStatusService"/>.
    /// Beide nutzen dieselbe <see cref="OllamaApiClient"/>-Instanz, die der DI-Container freigibt.
    /// Der Chat-Client ist in <see cref="CancellationConformingChatClient"/> eingewickelt, damit ein Abbruch
    /// immer als <see cref="OperationCanceledException"/> ankommt.
    /// Ist die Konfiguration ungültig, wird stattdessen <see cref="InvalidOllamaConfiguration"/> registriert:
    /// Astra startet und meldet den Fehler in der Oberfläche, statt sich beim Start zu beenden.
    /// </summary>
    public static IHostApplicationBuilder AddAstraOllama(this IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        var section = builder.Configuration.GetSection(OllamaSettings.ConfigurationSection);
        OllamaSettings settings;
        try
        {
            settings = OllamaSettings.FromConfiguration(section["Endpoint"], section["Model"]);
        }
        catch (ArgumentException exception)
        {
            var configuredModel = section["Model"];
            builder.Services.AddSingleton(services => new InvalidOllamaConfiguration(
                configuredModel,
                exception.Message,
                services.GetRequiredService<TimeProvider>(),
                services.GetRequiredService<ILogger<InvalidOllamaConfiguration>>()));
            builder.Services.AddSingleton<IChatClient>(services => services.GetRequiredService<InvalidOllamaConfiguration>());
            builder.Services.AddSingleton<IAstraProviderStatusService>(services => services.GetRequiredService<InvalidOllamaConfiguration>());
            return builder;
        }

        builder.Services.AddSingleton(settings);
        builder.Services.AddSingleton(_ => new OllamaApiClient(settings.Endpoint, settings.Model));
        builder.Services.AddSingleton<IChatClient>(services =>
            new CancellationConformingChatClient(services.GetRequiredService<OllamaApiClient>()));
        builder.Services.AddSingleton<IAstraProviderStatusService, OllamaProviderStatusService>();
        return builder;
    }
}
