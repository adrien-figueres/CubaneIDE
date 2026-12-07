using System.Numerics;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Rendering.Composition;
using Avalonia.Rendering.Composition.Animations;

namespace Cubane.App.Views;

public partial class SplashWindow : Window
{
    public SplashWindow() => InitializeComponent();

    public async Task StartAnimationAsync()
    {
        if (ElementComposition.GetElementVisual(BouncingIcon) is not { } icon)
            return;

        // Animation exécutée sur le fil de rendu : la construction des vues
        // sur le fil UI ne doit pas figer le rebond.
        var bounce = icon.Compositor.CreateVector3KeyFrameAnimation();
        bounce.Duration = TimeSpan.FromMilliseconds(1050);
        bounce.IterationBehavior = AnimationIterationBehavior.Forever;
        var baseline = new Vector3((float)icon.Offset.X, (float)icon.Offset.Y, (float)icon.Offset.Z);
        bounce.InsertKeyFrame(0, baseline);
        bounce.InsertKeyFrame(0.45f, baseline - new Vector3(0, 38, 0), new QuadraticEaseOut());
        bounce.InsertKeyFrame(0.9f, baseline, new QuadraticEaseIn());
        bounce.InsertKeyFrame(1, baseline);
        icon.StartAnimation("Offset", bounce);

        if (ElementComposition.GetElementVisual(Shadow) is { } shadow)
        {
            var pulse = shadow.Compositor.CreateScalarKeyFrameAnimation();
            pulse.Duration = bounce.Duration;
            pulse.IterationBehavior = AnimationIterationBehavior.Forever;
            pulse.InsertKeyFrame(0, 0.16f);
            pulse.InsertKeyFrame(0.45f, 0.05f, new QuadraticEaseOut());
            pulse.InsertKeyFrame(0.9f, 0.16f, new QuadraticEaseIn());
            pulse.InsertKeyFrame(1, 0.16f);
            shadow.StartAnimation("Opacity", pulse);
        }
        await icon.Compositor.RequestCommitAsync();
    }

    public void SetStatus(string text) => LoadingStatus.Text = text;

    public void ShowFailure(string message)
    {
        ElementComposition.GetElementVisual(BouncingIcon)?.StopAnimation("Offset");
        SetStatus($"Impossible de démarrer Cubane : {message}");
        CloseButton.IsVisible = true;
    }

    private void CloseClick(object? sender, RoutedEventArgs e) => Close();
}
