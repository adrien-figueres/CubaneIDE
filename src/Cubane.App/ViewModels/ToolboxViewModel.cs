using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using Cubane.Core.Design;

namespace Cubane.App.ViewModels;

public sealed class ToolboxViewModel : ObservableObject
{
    private DocumentViewModel? _document;
    private bool _writing;
    private readonly DispatcherTimer _timer;
    private UiDesign _design = new(UiTechnology.Compose, false, []);
    private bool _canEdit;
    private string _message = "Créez un composant ou ouvrez un fichier généré par la boîte à outils.";
    public ToolboxViewModel()
    {
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _timer.Tick += (_, _) => { _timer.Stop(); ReadDocument(); };
    }

    public UiDesign Design => _design;
    public bool CanEdit { get => _canEdit; private set => SetProperty(ref _canEdit, value); }
    public string Message { get => _message; private set => SetProperty(ref _message, value); }
    public string Source => _document?.Document.Text ?? "";
    public string FileLabel => _document?.Name ?? "Aucun fichier";
    public event Action? Changed;
    public event Action<string>? CreateRequested;

    public void Attach(DocumentViewModel? document)
    {
        _timer.Stop();
        if (_document is not null) _document.Document.TextChanged -= OnTextChanged;
        _document = document;
        if (_document is not null) _document.Document.TextChanged += OnTextChanged;
        ReadDocument();
    }

    private void OnTextChanged(object? sender, EventArgs e)
    {
        if (_writing) return;
        // L'ancien aperçu est immédiatement invalidé, puis reparsé après la frappe.
        CanEdit = false;
        Message = "Actualisation de l’aperçu…";
        Changed?.Invoke();
        _timer.Stop();
        _timer.Start();
    }

    private void ReadDocument()
    {
        UiDesign? design = null;
        CanEdit = _document is { IsEditable: true } && UiDesignCode.TryParse(_document.Document.Text, out design);
        if (CanEdit) _design = design!;
        Message = CanEdit
            ? $"{_design.Technology} · aperçu schématique en direct · Ctrl+S pour enregistrer."
            : "Aperçu indisponible : ce fichier dépasse le sous-ensemble pris en charge. Créez un composant séparé pour le concevoir visuellement. Le fichier reste intact.";
        OnPropertyChanged(nameof(Source));
        OnPropertyChanged(nameof(FileLabel));
        Changed?.Invoke();
    }

    public void Create(UiTechnology technology) => CreateRequested?.Invoke(UiDesignCode.Generate(new(technology, false,
        [new(UiComponentKind.Text, "Mon composant"), new(UiComponentKind.Button, "Continuer")])));

    public void Update(bool horizontal, IReadOnlyList<UiComponent> components)
    {
        // Vérifier la source courante à nouveau : une modification dans l'éditeur ne peut être perdue.
        if (!CanEdit || _document is null || !UiDesignCode.TryParse(_document.Document.Text, out _)) return;
        var next = new UiDesign(_design.Technology, horizontal, components);
        string source;
        try { source = UiDesignCode.Generate(next); }
        catch (ArgumentException ex) { Message = ex.Message; Changed?.Invoke(); return; }
        _writing = true;
        try
        {
            // Une seule opération d'annulation ; le flux Enregistrer existant gère les conflits disque.
            _document.Document.Replace(0, _document.Document.TextLength, source);
            _design = next;
        }
        finally { _writing = false; }
        ReadDocument();
    }
}
