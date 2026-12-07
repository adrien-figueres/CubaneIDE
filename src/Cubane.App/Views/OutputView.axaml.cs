using Avalonia.Controls;
using Avalonia.Threading;
using Cubane.App.ViewModels;

namespace Cubane.App.Views;

/// <summary>Onglet « Sortie » : sortie des commandes de projet, qui défile jusqu'à la dernière ligne.</summary>
public partial class OutputView : UserControl
{
    private ProjectCommandsViewModel? _vm;
    private bool _scrollPending;

    public OutputView()
    {
        InitializeComponent();
        OutputEditor.Options.EnableHyperlinks = false;
        OutputEditor.TextArea.Caret.CaretBrush = Avalonia.Media.Brushes.Transparent;
        // Masquée pendant l'ajout de texte, la vue défile au moment où elle redevient visible.
        PropertyChanged += (_, e) =>
        {
            if (e.Property == IsVisibleProperty && IsVisible)
                ScrollToEnd();
        };
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_vm is not null)
            _vm.OutputAppended -= ScrollToEnd;
        _vm = DataContext as ProjectCommandsViewModel;
        if (_vm is not null)
            _vm.OutputAppended += ScrollToEnd;
    }

    private void ScrollToEnd()
    {
        if (_scrollPending || !IsVisible)
            return;
        _scrollPending = true;
        Dispatcher.UIThread.Post(() =>
        {
            _scrollPending = false;
            OutputEditor.TextArea.Caret.Line = OutputEditor.Document?.LineCount ?? 1;
            OutputEditor.TextArea.Caret.BringCaretToView();
        }, DispatcherPriority.Background);
    }
}
