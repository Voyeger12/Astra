using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using Astra.Presentation.Chat;

namespace Astra.Presentation;

/// <summary>
/// Hauptfenster. Der Code-Behind enthält nur reine Ansichtslogik (Startprüfung, Scrollen, Abbruch beim Schließen).
/// </summary>
public partial class MainWindow : Window
{
    private readonly ChatViewModel viewModel;

    public MainWindow(ChatViewModel viewModel)
    {
        ArgumentNullException.ThrowIfNull(viewModel);

        this.viewModel = viewModel;
        DataContext = viewModel;
        InitializeComponent();
        Loaded += OnLoaded;
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (viewModel.CancelCommand.CanExecute(null))
        {
            viewModel.CancelCommand.Execute(null);
        }

        viewModel.RefreshStatusCommand.Cancel();
        base.OnClosing(e);
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        InputBox.Focus();
        viewModel.RefreshStatusCommand.Execute(null);
    }

    private void OnMessagesScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        // Nur automatisch mitscrollen, wenn die Ansicht vorher schon am Ende stand.
        var wasAtBottom = e.VerticalOffset + e.ViewportHeight >= e.ExtentHeight - e.ExtentHeightChange - 1;
        if (e.ExtentHeightChange > 0 && wasAtBottom)
        {
            MessagesScrollViewer.ScrollToEnd();
        }
    }
}
