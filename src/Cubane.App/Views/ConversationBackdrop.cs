using System.Numerics;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Rendering.Composition;
using Avalonia.Rendering.Composition.Animations;
using Avalonia.Threading;
using Cubane.App.Services;
using Cubane.Core.Appearance;

namespace Cubane.App.Views;

/// <summary>Décor vectoriel. La parallaxe déplace le dessin sans recalculer la géométrie.</summary>
public sealed class ConversationBackdrop : UserControl
{
    public static readonly StyledProperty<bool> AnimationEnabledProperty = AvaloniaProperty.Register<ConversationBackdrop, bool>(nameof(AnimationEnabled), true);
    public static readonly StyledProperty<bool> IsWelcomeProperty = AvaloniaProperty.Register<ConversationBackdrop, bool>(nameof(IsWelcome));
    public bool IsWelcome { get => GetValue(IsWelcomeProperty); set => SetValue(IsWelcomeProperty, value); }
    private readonly AmbientField _field = new();
    private readonly Panel _snow = new() { IsVisible = false, Opacity = .32 };
    private readonly TranslateTransform _parallax = new();
    private readonly DispatcherTimer _ease = new() { Interval = TimeSpan.FromMilliseconds(16) };
    private Point _target;
    private Window? _window;
    private Vector3 _baseline;
    public bool IsMotionRunning { get; private set; }
    public bool IsSnowRunning => _snow.Children.Count > 0 && _snow.Children.Cast<SnowLayer>().All(layer => layer.IsRunning);
    public bool AnimationEnabled { get => GetValue(AnimationEnabledProperty); set => SetValue(AnimationEnabledProperty, value); }
    public ConversationBackdrop()
    {
        IsHitTestVisible = false; ClipToBounds = true;
        Content = new Panel { RenderTransform = _parallax, Children = { _field, _snow } };
        _ease.Tick += (_, _) =>
        {
            double dx = _target.X - _parallax.X, dy = _target.Y - _parallax.Y;
            if (Math.Abs(dx) + Math.Abs(dy) < .25) { _ease.Stop(); return; }
            _parallax.X += dx * .14;
            _parallax.Y += dy * .14;
        };
        AttachedToVisualTree += (_, _) =>
        {
            _window = TopLevel.GetTopLevel(this) as Window;
            if (_window is not null) _window.PropertyChanged += WindowChanged;
            ThemeManager.ThemeApplied += ThemeChanged;
            RefreshTheme();
        };
        DetachedFromVisualTree += (_, _) =>
        {
            Stop();
            if (_window is not null) _window.PropertyChanged -= WindowChanged;
            ThemeManager.ThemeApplied -= ThemeChanged; _window = null;
        };
        EffectiveViewportChanged += (_, _) => UpdateAnimation();
    }
    private void ThemeChanged(object? sender, EventArgs e) => RefreshTheme();
    private void RefreshTheme()
    {
        _snow.IsVisible = ThemeManager.Active?.Id == ThemeCatalog.HolidaysId;
        if (_snow.IsVisible && _snow.Children.Count == 0)
        {
            _snow.Children.Add(new SnowLayer(near: false));
            _snow.Children.Add(new SnowLayer(near: true));
        }
        _field.InvalidateVisual();
        UpdateAnimation();
        // À l’attachement, les visuels de composition des enfants peuvent ne pas encore exister.
        Dispatcher.UIThread.Post(UpdateAnimation, DispatcherPriority.Loaded);
    }
    private void WindowChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property.Name is "IsActive" or "WindowState" or "IsVisible") UpdateAnimation();
    }
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.Property == IsWelcomeProperty)
        {
            _field.IsWelcome = IsWelcome;
            _snow.Opacity = IsWelcome ? 1 : .32;
            _field.InvalidateVisual();
        }
        if (e.Property == AnimationEnabledProperty || e.Property == IsVisibleProperty) UpdateAnimation();
    }
    private void UpdateAnimation()
    {
        var shouldRun = AnimationEnabled && IsEffectivelyVisible && _window is { IsActive: true } && _window.WindowState != WindowState.Minimized && SystemAllowsAnimation();
        if (!shouldRun) { Stop(); return; }
        foreach (SnowLayer layer in _snow.Children) layer.SetRunning(_snow.IsVisible);
        if (IsMotionRunning || ElementComposition.GetElementVisual(_field) is not { } visual) return;
        _baseline = new Vector3((float)visual.Offset.X, (float)visual.Offset.Y, (float)visual.Offset.Z);
        var drift = visual.Compositor.CreateVector3KeyFrameAnimation();
        drift.Duration = TimeSpan.FromSeconds(28); drift.IterationBehavior = AnimationIterationBehavior.Forever;
        drift.InsertKeyFrame(0, _baseline);
        drift.InsertKeyFrame(.33f, _baseline + new Vector3(-14, 9, 0));
        drift.InsertKeyFrame(.66f, _baseline + new Vector3(16, -12, 0));
        drift.InsertKeyFrame(1, _baseline);
        visual.StartAnimation("Offset", drift);
        var light = visual.Compositor.CreateScalarKeyFrameAnimation();
        light.Duration = drift.Duration; light.IterationBehavior = AnimationIterationBehavior.Forever;
        light.InsertKeyFrame(0, .72f); light.InsertKeyFrame(.5f, 1f); light.InsertKeyFrame(1, .72f);
        visual.StartAnimation("Opacity", light);
        IsMotionRunning = true;
    }
    public void FollowPointer(Point? position)
    {
        if (!IsMotionRunning || Bounds.Width <= 0 || Bounds.Height <= 0) return;
        _target = position is { } p
            ? new Point(64 * Math.Clamp(p.X / Bounds.Width - .5, -.5, .5),
                        48 * Math.Clamp(p.Y / Bounds.Height - .5, -.5, .5))
            : default;
        if (!_ease.IsEnabled) _ease.Start();
    }

    private void Stop()
    {
        foreach (SnowLayer layer in _snow.Children) layer.SetRunning(false);
        _ease.Stop();
        _parallax.X = _parallax.Y = 0;
        if (!IsMotionRunning) return;
        if (ElementComposition.GetElementVisual(_field) is { } visual)
        { visual.StopAnimation("Offset"); visual.StopAnimation("Opacity"); visual.Offset = _baseline; visual.Opacity = 1; }
        IsMotionRunning = false;
    }
    internal static bool SystemAllowsAnimation()
    {
        if (!OperatingSystem.IsWindows()) return Environment.GetEnvironmentVariable("GTK_ENABLE_ANIMATIONS") != "0";
        return !SystemParametersInfo(0x1042, 0, out var enabled, 0) || enabled != 0;
    }
    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SystemParametersInfo(uint action, uint parameter, out int value, uint flags);

    private sealed class AmbientField : Control
    {
        public bool IsWelcome { get; set; }

        public override void Render(DrawingContext context)
        {
            if (ThemeManager.Active is not { } theme || Bounds.Width <= 0 || Bounds.Height <= 0) return;
            var w = Bounds.Width;
            var h = Bounds.Height;
            var dark = theme.Base == ThemeBase.Dark;
            var ink = Color.Parse(theme.Palette.Accent);
            if (theme.Id == ThemeCatalog.HolidaysId)
            {
                context.DrawEllipse(Light(Color.Parse(theme.Palette.Icon), 22), null, new Point(w * .5, h), w, h * .85);
                if (IsWelcome) WinterScene.Draw(context, w, h, ink);
                return;
            }
            if (theme.Id is ThemeCatalog.DarkId or ThemeCatalog.LightId)
            {
                context.DrawEllipse(Light(ink, (byte)(dark ? 24 : 14)), null, new Point(w * .88, h * .82), w * .72, h * .72);
                context.DrawEllipse(Light(ink, (byte)(dark ? 15 : 10)), null, new Point(w * .08, h * .14), w * .65, h * .6);
                if (IsWelcome && h >= 500) DrawHills(context, ink, w, h);
                return;
            }
            if (Math.Max(ink.R, Math.Max(ink.G, ink.B)) - Math.Min(ink.R, Math.Min(ink.G, ink.B)) < 30)
                ink = Color.Parse(dark ? "#56D6BB" : "#197968");
            var shade = Color.Parse(theme.Palette.Muted);
            context.DrawEllipse(Light(ink, (byte)(dark ? 64 : 43)), null, new Point(w * .94, h * .21), w * .56, h * .56);
            context.DrawEllipse(Light(ink, (byte)(dark ? 40 : 30)), null, new Point(w * .04, h * .8), w * .54, h * .45);
            context.DrawEllipse(Light(shade, 23), null, new Point(w * .12, h * .05), w * .58, h * .42);

            // Les courbes débordent du cadre pour conserver les bords pendant le mouvement.
            var lines = new StreamGeometry();
            using (var path = lines.Open())
            {
                for (int i = 0; i < 16; i++)
                {
                    double step = i * Math.Min(12, h / 64);
                    path.BeginFigure(new Point(w * .36 + i * 14, -110), false);
                    path.CubicBezierTo(new Point(w * .58 + step, h * .47 - step),
                        new Point(w * .83, h * .01 + step * 1.8), new Point(w + 110, h * .39 + step));
                    path.EndFigure(false);
                    path.BeginFigure(new Point(-110, h * .48 + step), false);
                    path.CubicBezierTo(new Point(w * .14, h * .87 - step),
                        new Point(w * .39 - step, h * .56 + step), new Point(w * .58 - step, h + 110));
                    path.EndFigure(false);
                }
            }
            var pen = new Pen(new SolidColorBrush(Color.FromArgb((byte)(dark ? 46 : 36), ink.R, ink.G, ink.B)), .85);
            context.DrawGeometry(null, pen, lines);
        }
        // Relief limité au bas de l’accueil. Les marges couvrent la dérive et le suivi du pointeur.
        private static void DrawHills(DrawingContext context, Color ink, double w, double h)
        {
            double height = Math.Min(156, (h - 400) * .35);
            IBrush Tint(byte alpha) => new SolidColorBrush(Color.FromArgb(alpha, ink.R, ink.G, ink.B));
            Point At(double x, double y) => new(w * x, h - height * y);
            void Ridge(IBrush brush, double left, Point a, Point b, Point c, Point d, Point e, double right)
            {
                var shape = new StreamGeometry();
                using (var path = shape.Open())
                {
                    path.BeginFigure(new Point(-64, h + 64), true);
                    path.LineTo(new Point(-64, h - height * left));
                    path.CubicBezierTo(a, b, c);
                    path.CubicBezierTo(d, e, new Point(w + 64, h - height * right));
                    path.LineTo(new Point(w + 64, h + 64));
                    path.EndFigure(true);
                }
                context.DrawGeometry(brush, null, shape);
            }
            if (w >= 620)
                context.DrawEllipse(Tint(68), null, At(.87, 1.12), height * .21, height * .21);
            Ridge(Tint(20), .75, At(.18, .99), At(.27, .32), At(.52, .47), At(.73, .62), At(.85, 1.13), .65);
            Ridge(Tint(26), 1.05, At(.12, 1), At(.31, .29), At(.63, .26), At(.81, .22), At(.97, .68), .82);
            Ridge(Tint(27), .45, At(.14, .6), At(.35, .02), At(.52, .08), At(.72, .15), At(.96, .44), .35);
        }

        private static IBrush Light(Color color, byte alpha) => new RadialGradientBrush
        {
            GradientStops = new GradientStops { new(Color.FromArgb(alpha, color.R, color.G, color.B), 0), new(Color.FromArgb(0, color.R, color.G, color.B), 1) }
        };
    }
}
