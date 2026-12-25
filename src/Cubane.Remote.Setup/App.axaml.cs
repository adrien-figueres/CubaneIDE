using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Cubane.Core.Remote;

namespace Cubane.Remote.Setup;

public sealed class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var installer = new RemoteInstaller(new ZipPayload(kind => typeof(App).Assembly.GetManifestResourceStream(
                kind == RemoteHostKind.Docker ? "docker.zip" : "server.zip")));
            desktop.MainWindow = new SetupWindow
            {
                DataContext = new SetupViewModel(installer, desktop.Args?.Contains("--uninstall") == true)
            };
        }
        base.OnFrameworkInitializationCompleted();
    }
}
