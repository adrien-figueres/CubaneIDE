<#
.SYNOPSIS
  Lance tools/wsl-test.sh dans WSL (Ubuntu) : compilation et tests sans aucune fenêtre sous Windows.

.EXAMPLE
  powershell -NoProfile -ExecutionPolicy Bypass -File tools\Invoke-InWsl.ps1
  powershell -NoProfile -ExecutionPolicy Bypass -File tools\Invoke-InWsl.ps1 dotnet build -c Release -v q
  powershell -NoProfile -ExecutionPolicy Bypass -File tools\Invoke-InWsl.ps1 -Distribution Ubuntu-22.04 dotnet test
  powershell -NoProfile -ExecutionPolicy Bypass -File tools\Invoke-InWsl.ps1 bash -c "dotnet build && dotnet test"

.NOTES
  Prérequis : SDK .NET 10 dans ~/.dotnet sous WSL (dotnet-install.sh --channel 10.0 --install-dir ~/.dotnet).
  Pas de bloc param() : avec un bloc param(), PowerShell rattachait les arguments destinés à WSL aux paramètres du script
  (« dotnet » devenait la distribution, « -c » ou « -v » le paramètre Command). Tous les arguments sont donc transmis tels
  quels, options courtes comprises. Seul un « -Distribution <nom> » placé en tête est lu par le script ; à défaut, la
  variable d'environnement CUBANE_WSL_DISTRO, puis Ubuntu-24.04.
#>

$command = @($args | ForEach-Object { [string]$_ })
$distribution = if ($env:CUBANE_WSL_DISTRO) { $env:CUBANE_WSL_DISTRO } else { 'Ubuntu-24.04' }
if ($command.Count -ge 2 -and $command[0] -ieq '-Distribution') {
    $distribution = $command[1]
    $command = @($command | Select-Object -Skip 2)
}

$script = Join-Path $PSScriptRoot 'wsl-test.sh'
$drive = $script.Substring(0, 1).ToLowerInvariant()
$linuxScript = "/mnt/$drive" + ($script.Substring(2) -replace '\\', '/')

$wslArgs = @('-d', $distribution, '--', 'bash', $linuxScript) + @($command | Where-Object { $_ })
& wsl.exe @wslArgs
exit $LASTEXITCODE
