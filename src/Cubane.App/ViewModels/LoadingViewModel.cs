using CommunityToolkit.Mvvm.ComponentModel;

namespace Cubane.App.ViewModels;

/// <summary>Opérations d'interface simultanées ; chaque portée retire uniquement sa propre activité.</summary>
public partial class LoadingViewModel : ObservableObject
{
    private readonly List<(object Id, string Text)> _operations = [];
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string _message = string.Empty;

    public IDisposable Begin(string message)
    {
        var id = new object();
        _operations.Add((id, message));
        Update();
        return new Scope(() => { _operations.RemoveAll(o => o.Id == id); Update(); });
    }

    private void Update()
    {
        Message = _operations.LastOrDefault().Text ?? string.Empty;
        IsBusy = _operations.Count > 0;
    }

    private sealed class Scope(Action end) : IDisposable
    {
        private Action? _end = end;
        public void Dispose() => Interlocked.Exchange(ref _end, null)?.Invoke();
    }
}
