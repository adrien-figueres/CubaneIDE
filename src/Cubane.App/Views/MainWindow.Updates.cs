using System.ComponentModel;
using Cubane.Core.Updates;

namespace Cubane.App.Views;

public partial class MainWindow
{
    private UpdateWindow? _updateWindow;

    private void ShowUpdate()
    {
        if (_updateWindow is { } open) { open.Activate(); return; }
        if (_vm is not { AvailableUpdate: { } release } vm) return;
        // La fermeture normale s'applique : documents modifiés et agents en cours demandent toujours confirmation.
        _updateWindow = new UpdateWindow(vm, release, Close);
        _updateWindow.Closed += (_, _) => _updateWindow = null;
        _updateWindow.Show(this);
    }

    /// <summary>Appelé une fois la fenêtre réellement fermée, donc après toutes les confirmations et les enregistrements.</summary>
    private void ApplyPendingUpdate()
    {
        if (_vm is not { PendingUpdate: { } package } vm) return;
        vm.PendingUpdate = null;
        try { vm.DesktopUpdate.ApplyAndRestart(package); }
        catch (Exception ex) when (ex is UpdateException or Win32Exception or IOException or UnauthorizedAccessException)
        {
            // Plus aucune fenêtre pour l'expliquer : la version en place est intacte, on la rouvre avec sa pastille.
            System.Diagnostics.Trace.WriteLine($"Mise à jour non installée : {ex}");
            if (Environment.ProcessPath is { } program) System.Diagnostics.Process.Start(program)?.Dispose();
        }
    }
}
