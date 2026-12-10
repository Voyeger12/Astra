using System.Windows;
using System.Windows.Controls;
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

    private bool renderPending;

    public MarkdownView()
    {
        IsReadOnly = true;
        IsReadOnlyCaretVisible = false;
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
        Document = MarkdownDocumentBuilder.Build(Markdown ?? string.Empty);
    }
}
