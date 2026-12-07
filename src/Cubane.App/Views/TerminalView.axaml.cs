using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using Cubane.App.ViewModels;

namespace Cubane.App.Views;

public partial class TerminalView : UserControl
{
    private TerminalViewModel? _vm;

    public TerminalView()
    {
        InitializeComponent();
        OutputEditor.Options.EnableHyperlinks = false;
        OutputEditor.TextArea.Caret.CaretBrush = Avalonia.Media.Brushes.Transparent;
    }

    public void FocusInput() => Dispatcher.UIThread.Post(() => InputBox.Focus(), DispatcherPriority.Input);

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_vm is not null)
            _vm.OutputAppended -= ScrollToEnd;
        _vm = DataContext as TerminalViewModel;
        if (_vm is not null)
            _vm.OutputAppended += ScrollToEnd;
    }

    private bool _scrollPending;

    /// <summary>Défile jusqu'à la dernière ligne une fois la mise en page recalculée.</summary>
    private void ScrollToEnd()
    {
        if (_scrollPending)
            return;
        _scrollPending = true;
        Dispatcher.UIThread.Post(() =>
        {
            _scrollPending = false;
            var lastLine = OutputEditor.Document?.LineCount ?? 1;
            OutputEditor.TextArea.Caret.Line = lastLine;
            OutputEditor.TextArea.Caret.BringCaretToView();
        }, DispatcherPriority.Background);
    }

    private void OnInputKeyDown(object? sender, KeyEventArgs e)
    {
        if (_vm is null)
            return;
        switch (e.Key)
        {
            case Key.Enter:
                _vm.SendCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.Up:
                _vm.HistoryPrevious();
                InputBox.CaretIndex = InputBox.Text?.Length ?? 0;
                e.Handled = true;
                break;
            case Key.Down:
                _vm.HistoryNext();
                InputBox.CaretIndex = InputBox.Text?.Length ?? 0;
                e.Handled = true;
                break;
        }
    }
}
