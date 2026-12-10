using Astra.Application.Agents;
using Microsoft.Extensions.DependencyInjection;

namespace Astra.AgentFramework;

public static class AstraAgentFrameworkExtensions
{
    /// <summary>
    /// Registriert den Astra-Agenten als Singleton, damit der Gesprächskontext für die Laufzeit der
    /// Anwendung erhalten bleibt. Erwartet einen registrierten <c>IChatClient</c> und <see cref="TimeProvider"/>.
    /// </summary>
    public static IServiceCollection AddAstraAgent(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddSingleton<IAstraAgent, AgentFrameworkAstraAgent>();
        return services;
    }
}
