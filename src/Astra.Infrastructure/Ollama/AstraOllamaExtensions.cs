using Astra.Application.Providers;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using OllamaSharp;

namespace Astra.Infrastructure.Ollama;

public static class AstraOllamaExtensions
{
    /// <summary>
    /// Registriert Ollama als <see cref="IChatClient"/> und als <see cref="IAstraProviderStatusService"/>.
    /// Beide nutzen dieselbe <see cref="OllamaApiClient"/>-Instanz, die der DI-Container freigibt.
    /// Der Chat-Client ist in <see cref="CancellationConformingChatClient"/> eingewickelt, damit ein Abbruch
    /// immer als <see cref="OperationCanceledException"/> ankommt.
    /// </summary>
    /// <remarks>
    /// Der Container gibt Wrapper und <see cref="OllamaApiClient"/> beim Beenden frei; der innere Client wird
    /// dabei zweimal freigegeben. Das ist unkritisch, weil das Freigeben des internen HttpClient idempotent ist.
    /// </remarks>
    public static IHostApplicationBuilder AddAstraOllama(this IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        var section = builder.Configuration.GetSection(OllamaSettings.ConfigurationSection);
        var settings = OllamaSettings.FromConfiguration(section["Endpoint"], section["Model"]);

        builder.Services.AddSingleton(settings);
        builder.Services.AddSingleton(_ => new OllamaApiClient(settings.Endpoint, settings.Model));
        builder.Services.AddSingleton<IChatClient>(services =>
            new CancellationConformingChatClient(services.GetRequiredService<OllamaApiClient>()));
        builder.Services.AddSingleton<IAstraProviderStatusService, OllamaProviderStatusService>();
        return builder;
    }
}
