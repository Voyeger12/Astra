using System.Collections.ObjectModel;
using Astra.Application.Agents;
using Astra.Application.Chat;
using Astra.Application.Errors;
using Astra.Application.Providers;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Astra.Presentation.Chat;

/// <summary>
/// UI-Zustand des Chatfensters. Enthält keine Fachlogik: Läufe, IDs und Fehlerverträge kommen aus
/// <see cref="LocalChatSession"/> und <see cref="IAstraProviderStatusService"/>.
/// Alle Methoden laufen auf dem UI-Thread; <c>ConfigureAwait(true)</c> hält die Fortsetzungen dort.
/// </summary>
public sealed partial class ChatViewModel : ObservableObject, IDisposable
{
    private readonly LocalChatSession session;
    private readonly IAstraProviderStatusService providerStatusService;
    private CancellationTokenSource? runCancellation;

    public ChatViewModel(LocalChatSession session, IAstraProviderStatusService providerStatusService)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(providerStatusService);

        this.session = session;
        this.providerStatusService = providerStatusService;
    }

    public static int MaximumInputLength => AstraAgentRequest.MaximumUserTextLength;

    public ObservableCollection<ChatMessageViewModel> Messages { get; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SendCommand))]
    public partial string Input { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SendCommand))]
    [NotifyCanExecuteChangedFor(nameof(CancelCommand))]
    public partial bool IsRunning { get; set; }

    [ObservableProperty]
    public partial string RunStatusText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ProviderStatusText { get; set; } = "Ollama-Status wird geprüft …";

    [ObservableProperty]
    public partial bool IsProviderAvailable { get; set; }

    [RelayCommand]
    private async Task RefreshStatusAsync(CancellationToken cancellationToken)
    {
        ProviderStatusText = "Ollama-Status wird geprüft …";
        var status = await providerStatusService.GetStatusAsync(cancellationToken).ConfigureAwait(true);

        IsProviderAvailable = status.State == AstraProviderState.Available;
        ProviderStatusText = status.State switch
        {
            AstraProviderState.Available => $"{status.ProviderDisplayName} bereit · Modell {status.ModelDisplayName}",
            _ when status.Error is not null => $"{status.ProviderDisplayName}: {Describe(status.Error, includeCodes: false)}",
            _ => $"{status.ProviderDisplayName}: {status.State}"
        };
    }

    private bool CanSend() => !IsRunning && !string.IsNullOrWhiteSpace(Input) && Input.Length <= MaximumInputLength;

    [RelayCommand(CanExecute = nameof(CanSend))]
    private async Task SendAsync()
    {
        var userText = Input;
        Input = string.Empty;

        Messages.Add(new ChatMessageViewModel("Du", isFromUser: true, userText));
        var answer = new ChatMessageViewModel("Astra", isFromUser: false) { IsPending = true };
        Messages.Add(answer);

        using var cancellation = new CancellationTokenSource();
        runCancellation = cancellation;
        IsRunning = true;
        var failed = false;
        try
        {
            await foreach (var item in session.SendAsync(userText, cancellation.Token).ConfigureAwait(true))
            {
                failed |= item is AstraAgentFailedEvent;
                Apply(item, answer);
            }
        }
        finally
        {
            answer.IsPending = false;
            RunStatusText = string.Empty;
            IsRunning = false;
            runCancellation = null;
        }

        if (failed)
        {
            // Nach einem Fehler zeigt die Statuszeile, ob Ollama oder das Modell fehlt.
            await RefreshStatusAsync(CancellationToken.None).ConfigureAwait(true);
        }
    }

    [RelayCommand(CanExecute = nameof(IsRunning))]
    private void Cancel()
    {
        if (runCancellation is null || runCancellation.IsCancellationRequested)
        {
            return;
        }

        RunStatusText = "Wird abgebrochen …";
        runCancellation.Cancel();
    }

    /// <summary>Bricht einen noch laufenden Lauf ab, wenn der Host beim Beenden das ViewModel freigibt.</summary>
    public void Dispose()
    {
        var cancellation = runCancellation;
        runCancellation = null;
        cancellation?.Cancel();
        cancellation?.Dispose();
    }

    private void Apply(AstraAgentEvent item, ChatMessageViewModel answer)
    {
        switch (item)
        {
            case AstraAgentStatusChangedEvent statusChanged:
                RunStatusText = statusChanged.Status switch
                {
                    AstraAgentRunStatus.Connecting => "Verbinde mit dem Modell …",
                    AstraAgentRunStatus.Generating => "Astra denkt nach und antwortet …",
                    AstraAgentRunStatus.Cancelling => "Wird abgebrochen …",
                    _ => "Bereite vor …"
                };
                break;
            case AstraAgentTextDeltaEvent delta:
                answer.AppendText(delta.Delta);
                break;
            case AstraAgentCancelledEvent:
                answer.Note = $"Abgebrochen. {NotInContextHint}";
                break;
            case AstraAgentFailedEvent failure:
                answer.Note = $"{Describe(failure.Error, includeCodes: true)}{Environment.NewLine}{NotInContextHint}";
                break;
            case AstraAgentCompletedEvent when answer.Text.Length == 0:
                answer.Note = "Das Modell hat keine Antwort geliefert.";
                break;
        }
    }

    /// <summary>
    /// Nicht abgeschlossene Wechsel übernimmt der Agent nicht in den Gesprächsverlauf
    /// (abgesichert durch einen Agent Contract Test). Die Oberfläche sagt das offen.
    /// </summary>
    private const string NotInContextHint = "Diese Frage ist nicht Teil des Gesprächsverlaufs.";

    private static string Describe(AstraError error, bool includeCodes)
    {
        var text = error.SuggestedAction is null ? error.Message : $"{error.Message} {error.SuggestedAction}";
        if (!includeCodes)
        {
            return text;
        }

        var diagnosis = error.OperationId is { } operationId ? $" · Diagnose-ID: {operationId}" : string.Empty;
        return $"{text}{Environment.NewLine}Fehlercode: {error.Code}{diagnosis}";
    }
}
