using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;

namespace Cubane.App.ViewModels;

/// <summary>Reconstruit un fil sans créer ses contrôles à chaque ajout intermédiaire.</summary>
internal sealed class DeferredObservableCollection<T> : ObservableCollection<T>
{
    private bool _deferred;
    private bool _changed;
    public IDisposable DeferChanges()
    {
        _deferred = true;
        return new Scope(() =>
        {
            _deferred = false;
            if (!_changed) return;
            _changed = false;
            OnPropertyChanged(new PropertyChangedEventArgs(nameof(Count)));
            OnPropertyChanged(new PropertyChangedEventArgs("Item[]"));
            OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
        });
    }
    protected override void OnCollectionChanged(NotifyCollectionChangedEventArgs e)
    {
        if (_deferred) _changed = true;
        else base.OnCollectionChanged(e);
    }
    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        if (!_deferred) base.OnPropertyChanged(e);
    }
    private sealed class Scope(Action end) : IDisposable
    {
        private Action? _end = end;
        public void Dispose() => Interlocked.Exchange(ref _end, null)?.Invoke();
    }
}
