using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Cubane.Core.Cloud;

namespace Cubane.Cloud.Setup;

public sealed class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var installer = Program.CreateInstaller();
            desktop.MainWindow = new SetupWindow
            {
                DataContext = new SetupViewModel(installer, desktop.Args?.Contains("--uninstall") == true)
            };
        }
        base.OnFrameworkInitializationCompleted();
    }
}
