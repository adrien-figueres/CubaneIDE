using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Chrome;
using Avalonia.Controls.Presenters;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Svg.Skia;
using Path = Avalonia.Controls.Shapes.Path;
using Avalonia.Platform;
using Cubane.Core.Appearance;

namespace Cubane.App.Views;

/// <summary>
/// Barre de titre dessinée par Cubane (remplace la barre native) : icône et nom de l'application,
/// contenu optionnel à gauche (menu principal), titre de la fenêtre, boutons réduire / agrandir-restaurer / fermer.
/// Glisser déplace la fenêtre, double-cliquer l'agrandit ou la restaure.
/// À placer en haut du contenu d'une fenêtre ; elle active d'elle-même la décoration Cubane (<see cref="CubaneWindowChrome"/>).
/// </summary>
public sealed class CubaneTitleBar : Border
{
    public static readonly StyledProperty<object?> LeadingContentProperty =
        AvaloniaProperty.Register<CubaneTitleBar, object?>(nameof(LeadingContent));

    public static readonly StyledProperty<object?> TrailingContentProperty =
        AvaloniaProperty.Register<CubaneTitleBar, object?>(nameof(TrailingContent));

    public static readonly StyledProperty<bool> ShowAppNameProperty =
        AvaloniaProperty.Register<CubaneTitleBar, bool>(nameof(ShowAppName), true);

    public static readonly StyledProperty<bool> ShowMinimizeButtonProperty =
        AvaloniaProperty.Register<CubaneTitleBar, bool>(nameof(ShowMinimizeButton), true);

    /// <summary>Hauteur par défaut de la barre de titre.</summary>
    public const double DefaultHeight = 46;

    private static readonly Lazy<IImage?> AppIcon = new(LoadAppIcon);

    private readonly Image _icon;
    private readonly TextBlock _appName;
    private readonly ContentPresenter _leading;
    private readonly TextBlock _title;
    private readonly Button _minimize;
    private readonly Button _maximize;
    private readonly Button _close;
    private readonly Path _maximizeGlyph;
    private Window? _window;

    public CubaneTitleBar()
    {
        Height = DefaultHeight;
        BorderThickness = new Thickness(0, 0, 0, 1);
        this[!BackgroundProperty] = this.GetResourceObservable("CubaneRailBrush").ToBinding();
        this[!BorderBrushProperty] = this.GetResourceObservable("CubaneBorderBrush").ToBinding();
        WindowDecorationProperties.SetElementRole(this, WindowDecorationsElementRole.TitleBar);

        _icon = new Image
        {
            Source = AppIcon.Value,
            Width = 26,
            Height = 26,
            Margin = new Thickness(14, 0, 8, 0),
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false,
        };

        _appName = new TextBlock
        {
            Text = WindowChrome.AppName,
            FontWeight = FontWeight.SemiBold,
            FontSize = 17,
            Margin = new Thickness(0, 0, 14, 0),
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false,
        };
        _appName[!TextBlock.ForegroundProperty] = _appName.GetResourceObservable("CubaneTextBrush").ToBinding();

        _leading = new ContentPresenter { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
        _leading[!ContentPresenter.ContentProperty] = this[!LeadingContentProperty];
        // Le menu doit recevoir les clics au lieu de déplacer la fenêtre.
        WindowDecorationProperties.SetElementRole(_leading, WindowDecorationsElementRole.User);

        var trailing = new ContentPresenter { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0) };
        trailing[!ContentPresenter.ContentProperty] = this[!TrailingContentProperty];
        WindowDecorationProperties.SetElementRole(trailing, WindowDecorationsElementRole.User);

        _title = new TextBlock
        {
            FontSize = 13,
            Margin = new Thickness(8, 0),
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            IsHitTestVisible = false,
        };
        SizeChanged += (_, e) => _title.IsVisible = LeadingContent is null || e.NewSize.Width >= 780;
        _title[!TextBlock.ForegroundProperty] = _title.GetResourceObservable("CubaneMutedBrush").ToBinding();

        _minimize = CreateCaptionButton(WindowChrome.MinimizeToolTip, Geometry.Parse("M0,5.5 H10"), out _);
        _maximize = CreateCaptionButton(WindowChrome.MaximizeToolTip(ChromeWindowState.Normal), MaximizeGeometry, out _maximizeGlyph);
        _close = CreateCaptionButton(WindowChrome.CloseToolTip, Geometry.Parse("M0,0 L10,10 M10,0 L0,10"), out _);
        _close.Classes.Add("cubaneClose");
        WindowDecorationProperties.SetElementRole(_minimize, WindowDecorationsElementRole.User);
        // Sous Windows 11, le rôle « bouton agrandir » affiche les dispositions d'ancrage (Snap Layouts) au survol.
        WindowDecorationProperties.SetElementRole(_maximize, WindowDecorationsElementRole.MaximizeButton);
        WindowDecorationProperties.SetElementRole(_close, WindowDecorationsElementRole.User);
        _minimize.Click += (_, _) => { if (_window is not null) _window.WindowState = WindowState.Minimized; };
        _maximize.Click += (_, _) => ToggleMaximize();
        _close.Click += (_, _) => _window?.Close();

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Stretch };
        buttons.Children.Add(_minimize);
        buttons.Children.Add(_maximize);
        buttons.Children.Add(_close);

        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,Auto,*,Auto,Auto"), ClipToBounds = true };
        Grid.SetColumn(_icon, 0);
        Grid.SetColumn(_appName, 1);
        Grid.SetColumn(_leading, 2);
        Grid.SetColumn(_title, 3);
        Grid.SetColumn(trailing, 4);
        Grid.SetColumn(buttons, 5);
        grid.Children.Add(_icon);
        grid.Children.Add(_appName);
        grid.Children.Add(_leading);
        grid.Children.Add(_title);
        grid.Children.Add(trailing);
        grid.Children.Add(buttons);
        Child = grid;
    }

    /// <summary>Contenu interactif affiché à gauche, après le nom de l'application (ex. le menu principal).</summary>
    public object? LeadingContent
    {
        get => GetValue(LeadingContentProperty);
        set => SetValue(LeadingContentProperty, value);
    }

    /// <summary>Commandes rapides affichées avant les boutons de fenêtre.</summary>
    public object? TrailingContent
    {
        get => GetValue(TrailingContentProperty);
        set => SetValue(TrailingContentProperty, value);
    }

    public bool ShowAppName
    {
        get => GetValue(ShowAppNameProperty);
        set => SetValue(ShowAppNameProperty, value);
    }

    public bool ShowMinimizeButton
    {
        get => GetValue(ShowMinimizeButtonProperty);
        set => SetValue(ShowMinimizeButtonProperty, value);
    }

    private static readonly Geometry MaximizeGeometry = Geometry.Parse("M0.5,0.5 H9.5 V9.5 H0.5 Z");
    private static readonly Geometry RestoreGeometry = Geometry.Parse("M0.5,2.5 H7.5 V9.5 H0.5 Z M2.5,2.5 V0.5 H9.5 V7.5 H7.5");

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ShowAppNameProperty)
            _appName.IsVisible = ShowAppName;
        else if (change.Property == ShowMinimizeButtonProperty)
            UpdateFromWindow();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _window = TopLevel.GetTopLevel(this) as Window;
        if (_window is null)
            return;
        CubaneWindowChrome.Attach(_window, this);
        _window.PropertyChanged += OnWindowPropertyChanged;
        UpdateFromWindow();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        if (_window is not null)
            _window.PropertyChanged -= OnWindowPropertyChanged;
        _window = null;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        // Quand la plateforme gère la zone de titre (rôle TitleBar), elle s'occupe du glisser et du double-clic.
        // Sinon (repli sans décoration), Cubane le fait lui-même.
        if (_window is null || !CubaneWindowChrome.IsManual(_window) || e.Handled)
            return;
        var point = e.GetCurrentPoint(this);
        if (!point.Properties.IsLeftButtonPressed)
            return;
        if (e.ClickCount == 2)
        {
            ToggleMaximize();
            e.Handled = true;
        }
        else if (!CubaneWindowChrome.IsOverResizeEdge(_window, e))
        {
            _window.BeginMoveDrag(e);
            e.Handled = true;
        }
    }

    private void ToggleMaximize()
    {
        if (_window is null || !_window.CanResize)
            return;
        var next = WindowChrome.ToggleMaximize(CubaneWindowChrome.ToChromeState(_window.WindowState));
        _window.WindowState = next == ChromeWindowState.Maximized ? WindowState.Maximized : WindowState.Normal;
    }

    private void OnWindowPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == Window.TitleProperty || e.Property == Window.WindowStateProperty
            || e.Property == Window.CanResizeProperty || e.Property == WindowBase.IsActiveProperty
            || e.Property == Window.CanMinimizeProperty || e.Property == Window.CanMaximizeProperty)
            UpdateFromWindow();
    }

    private void UpdateFromWindow()
    {
        if (_window is null)
            return;
        var state = CubaneWindowChrome.ToChromeState(_window.WindowState);
        _title.Text = WindowChrome.DisplayTitle(_window.Title);
        _maximizeGlyph.Data = WindowChrome.IsEnlarged(state) ? RestoreGeometry : MaximizeGeometry;
        var tip = WindowChrome.MaximizeToolTip(state);
        ToolTip.SetTip(_maximize, tip);
        AutomationProperties.SetName(_maximize, tip);
        _maximize.IsVisible = _window.CanResize && _window.CanMaximize;
        _minimize.IsVisible = ShowMinimizeButton && _window.CanMinimize;
        // Fenêtre inactive : textes et icône atténués, comme pour une barre native.
        _icon.Opacity = _appName.Opacity = _title.Opacity = _window.IsActive ? 1 : 0.6;
    }

    private static Button CreateCaptionButton(string toolTip, Geometry glyph, out Path path)
    {
        path = new Path
        {
            Data = glyph,
            StrokeThickness = 1,
            Width = 10,
            Height = 10,
            Stretch = Stretch.None,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var button = new Button
        {
            Content = path,
            Focusable = false,
        };
        button.Classes.Add("cubaneCaption");
        ToolTip.SetTip(button, toolTip);
        AutomationProperties.SetName(button, toolTip);
        return button;
    }

    private static IImage? LoadAppIcon()
    {
        try
        {
            using var stream = AssetLoader.Open(new Uri("avares://Cubane/Assets/Icons/cubane.svg"));
            return new SvgImage { Source = SvgSource.LoadFromStream(stream) };
        }
        catch (Exception)
        {
            return null;
        }
    }
}
