using System.Windows;

namespace Astra.Presentation.Chat;

/// <summary>Fragt die Person ausdrücklich, bevor eine Aktion Astra verlässt, etwa ein Link im Browser.</summary>
public interface IUserConfirmation
{
    bool Confirm(string title, string message);
}

/// <summary>Rückfrage per Windows-Dialog. "Nein" ist die Vorauswahl, damit Enter nichts ungewollt öffnet.</summary>
public sealed class MessageBoxUserConfirmation : IUserConfirmation
{
    public bool Confirm(string title, string message) =>
        MessageBox.Show(
            System.Windows.Application.Current?.MainWindow,
            message,
            title,
            MessageBoxButton.YesNo,
            MessageBoxImage.Question,
            MessageBoxResult.No) == MessageBoxResult.Yes;
}
