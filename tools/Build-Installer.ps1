<#
.SYNOPSIS
  Fabrique l'installeur Windows de Cubane : dist\installeur\Cubane-Setup-<version>.exe

.DESCRIPTION
  1. Publie Cubane autonome (win-x64, .NET inclus) dans dist\installeur\app, sur un bureau invisible.
  2. Compile installer\Cubane.iss avec Inno Setup 6 (winget install JRSoftware.InnoSetup).
  L'installeur fonctionne sur Windows 10 et 11 x64, sans .NET ni droits administrateur.
#>
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$app = Join-Path $root 'dist\installeur\app'

$iscc = @(
    "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe",
    "$env:ProgramFiles\Inno Setup 6\ISCC.exe",
    "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe"
) | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) { throw "Inno Setup 6 introuvable. Installez-le avec : winget install JRSoftware.InnoSetup" }

# Le dossier app est une sortie de compilation régénérée à chaque fois.
if (Test-Path $app) { Remove-Item -LiteralPath $app -Recurse -Force }

Push-Location $root
try {
    $publish = @('publish', 'src/Cubane.App', '--configuration', 'Release', '--runtime', 'win-x64', '--self-contained', 'true',
        '--output', 'dist/installeur/app', '--nologo', '--verbosity', 'quiet')
    if ($env:GITHUB_ACTIONS) {
        # Personne devant l'écran : le bureau invisible est inutile et le journal s'affiche en continu.
        & dotnet @publish
    }
    else {
        & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot 'Invoke-HiddenDesktop.ps1') dotnet @publish
    }
    if ($LASTEXITCODE -ne 0) { throw "La publication a échoué ($LASTEXITCODE)." }

    & $iscc /Q (Join-Path $root 'installer\Cubane.iss')
    if ($LASTEXITCODE -ne 0) { throw "Inno Setup a échoué ($LASTEXITCODE)." }
}
finally { Pop-Location }

Get-ChildItem (Join-Path $root 'dist\installeur') -Filter 'Cubane-Setup-*.exe' |
    Sort-Object LastWriteTime -Descending | Select-Object -First 1 |
    ForEach-Object { '{0} ({1:N0} Mo)' -f $_.FullName, ($_.Length / 1MB) }
