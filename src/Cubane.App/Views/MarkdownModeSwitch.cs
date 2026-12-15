using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Path = Avalonia.Controls.Shapes.Path;
using Avalonia.Layout;
using Avalonia.Media;

namespace Cubane.App.Views;

/// <summary>
/// Bouton segmenté d'un document Markdown : lecture (œil) ou modification (crayon). Un seul segment est actif.
/// </summary>
public sealed class MarkdownModeSwitch : Border
{
    private readonly ToggleButton _read;
    private readonly ToggleButton _edit;
    private bool _isReading;

    /// <summary>Déclenché quand l'utilisateur change de mode (vrai = lecture).</summary>
    public event Action<bool>? ModeChanged;

    public MarkdownModeSwitch()
    {
        Classes.Add("segmented");
        _read = Segment("IconEye", "Lire le Markdown (aperçu mis en forme)", reading: true);
        _edit = Segment("IconCompose", "Modifier le Markdown (texte source)", reading: false);
        _read.Classes.Add("first");
        _edit.Classes.Add("last");
        Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { _read, _edit } };
        HorizontalAlignment = HorizontalAlignment.Left;
        Sync();
    }

    /// <summary>Mode affiché ; le modifier par code ne déclenche pas <see cref="ModeChanged"/>.</summary>
    public bool IsReading
    {
        get => _isReading;
        set { _isReading = value; Sync(); }
    }

    private ToggleButton Segment(string icon, string tip, bool reading)
    {
        var glyph = new Path { Classes = { "icon", "small" } };
        glyph.Bind(Path.DataProperty, glyph.GetResourceObservable(icon));
        var button = new ToggleButton { Classes = { "segment" }, Content = glyph };
        ToolTip.SetTip(button, tip);
        AutomationProperties.SetName(button, tip);
        button.Click += (_, _) =>
        {
            var changed = _isReading != reading;
            _isReading = reading;
            Sync();
            if (changed) ModeChanged?.Invoke(reading);
        };
        return button;
    }

    private void Sync()
    {
        _read.IsChecked = _isReading;
        _edit.IsChecked = !_isReading;
    }
}
