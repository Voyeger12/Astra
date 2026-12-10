using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Astra.Presentation.Chat;

/// <summary>Eine Nachricht im sichtbaren Verlauf. Antworten von Astra wachsen beim Streaming Stück für Stück.</summary>
public sealed partial class ChatMessageViewModel : ObservableObject
{
    private readonly StringBuilder text = new();

    public ChatMessageViewModel(string author, bool isFromUser, string initialText = "")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(author);
        Author = author;
        IsFromUser = isFromUser;
        text.Append(initialText);
    }

    public string Author { get; }

    public bool IsFromUser { get; }

    public string Text => text.ToString();

    /// <summary>Zusatzhinweis unter der Nachricht, etwa "Abgebrochen" oder eine sichere Fehlermeldung.</summary>
    [ObservableProperty]
    public partial string? Note { get; set; }

    /// <summary>True, solange die Antwort noch gestreamt wird.</summary>
    [ObservableProperty]
    public partial bool IsPending { get; set; }

    public void AppendText(string delta)
    {
        ArgumentNullException.ThrowIfNull(delta);
        text.Append(delta);
        OnPropertyChanged(nameof(Text));
    }
}
