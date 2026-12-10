using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Astra.Presentation.Markdown;

/// <summary>
/// Schreibgeschützte Anzeige für Markdown-Text. Text bleibt markier- und kopierbar.
/// </summary>
/// <remarks>
/// Beim Streaming ändert sich <see cref="Markdown"/> sehr oft. Statt bei jedem Textstück neu zu rendern,
/// wird höchstens einmal pro Leerlauf des UI-Threads gerendert; dazwischen eingehende Änderungen werden zusammengefasst.
/// </remarks>
public sealed class MarkdownView : RichTextBox
{
    public static readonly DependencyProperty MarkdownProperty = DependencyProperty.Register(
        nameof(Markdown),
        typeof(string),
        typeof(MarkdownView),
        new PropertyMetadata(string.Empty, OnMarkdownChanged));

    /// <summary>Befehl für erlaubte Links (mit <see cref="System.Uri"/> als Parameter). Ohne Befehl sind Links nicht anklickbar.</summary>
    public static readonly DependencyProperty OpenLinkCommandProperty = DependencyProperty.Register(
        nameof(OpenLinkCommand),
        typeof(ICommand),
        typeof(MarkdownView),
        new PropertyMetadata(null, OnMarkdownChanged));

    private bool renderPending;

    public MarkdownView()
    {
        IsReadOnly = true;
        IsReadOnlyCaretVisible = false;

        // Nur so reagieren Hyperlinks im Dokument auf Klicks. Sie navigieren nie selbst, sondern rufen OpenLinkCommand.
        IsDocumentEnabled = true;
        BorderThickness = new Thickness(0);
        Background = Brushes.Transparent;
        Padding = new Thickness(0);
        VerticalScrollBarVisibility = ScrollBarVisibility.Disabled;
        Document = MarkdownDocumentBuilder.Build(string.Empty);
    }

    public string Markdown
    {
        get => (string)GetValue(MarkdownProperty);
        set => SetValue(MarkdownProperty, value);
    }

    public ICommand? OpenLinkCommand
    {
        get => (ICommand?)GetValue(OpenLinkCommandProperty);
        set => SetValue(OpenLinkCommandProperty, value);
    }

    private static void OnMarkdownChanged(DependencyObject sender, DependencyPropertyChangedEventArgs e)
    {
        var view = (MarkdownView)sender;
        if (view.renderPending)
        {
            return;
        }

        view.renderPending = true;
        view.Dispatcher.BeginInvoke(DispatcherPriority.Background, view.Render);
    }

    private void Render()
    {
        renderPending = false;
        Document = MarkdownDocumentBuilder.Build(Markdown ?? string.Empty, OpenLinkCommand);
    }
}
