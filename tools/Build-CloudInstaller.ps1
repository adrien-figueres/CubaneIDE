<#
.SYNOPSIS
  Fabrique les installeurs de CubaneCloud dans dist\cloud :
    CubaneCloud-Setup-<version>.exe           assistant Windows x64 (service ou Docker)
    cubane-cloud-<version>-linux-x64.tar.gz    assistant console Linux (systemd ou Docker)
    cubane-cloud-<version>-linux-arm64.tar.gz

.DESCRIPTION
  Le serveur livré est autonome (.NET inclus). L'image Docker est construite sur la machine cible à partir d'une version
  portable jointe à chaque paquet. Les compilations se font sur un bureau invisible.

.EXAMPLE
  powershell -NoProfile -ExecutionPolicy Bypass -File tools\Build-CloudInstaller.ps1
#>
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$out = Join-Path $root 'dist\cloud'
$work = Join-Path $out 'work'
$version = ([xml](Get-Content -LiteralPath (Join-Path $root 'Directory.Build.props') -Raw)).Project.PropertyGroup.Version

function Invoke-Publish([string] $Project, [string] $Output, [string[]] $Options) {
    $publish = @('publish', $Project, '--configuration', 'Release', '--output', $Output, '--nologo', '--verbosity', 'quiet') + $Options
    # Sur GitHub, personne n'est devant l'écran : le journal s'affiche en continu.
    if ($env:GITHUB_ACTIONS) { & dotnet @publish | Out-Host }
    else { & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot 'Invoke-HiddenDesktop.ps1') dotnet @publish | Out-Host }
    if ($LASTEXITCODE -ne 0) { throw "La publication de $Project a échoué ($LASTEXITCODE)." }
}

# Sortie de compilation, régénérée à chaque fois.
if (Test-Path -LiteralPath $work) { Remove-Item -LiteralPath $work -Recurse -Force }
New-Item -ItemType Directory -Force $work | Out-Null

Push-Location $root
try {
    $server = 'src/Cubane.Cloud'
    $common = @('--property:DebugType=none', '--property:DebugSymbols=false')
    Invoke-Publish $server 'dist/cloud/work/docker/app' ($common + @('--no-self-contained', '--property:UseAppHost=false'))
    Copy-Item -LiteralPath 'installer\cloud\Dockerfile' -Destination 'dist\cloud\work\docker'

    foreach ($runtime in 'linux-x64', 'linux-arm64') {
        $name = "cubane-cloud-$version-$runtime"
        $package = Join-Path $work $name
        Invoke-Publish $server "dist/cloud/work/$name/server" ($common + @('--runtime', $runtime, '--self-contained', 'true'))
        Copy-Item -LiteralPath (Join-Path $work 'docker') -Destination $package -Recurse
        Copy-Item -LiteralPath 'installer\cloud\install.sh' -Destination $package
        & "$env:SystemRoot\System32\tar.exe" -czf (Join-Path $out "$name.tar.gz") -C $work $name
        if ($LASTEXITCODE -ne 0) { throw "L'archive $name a échoué." }
    }

    Invoke-Publish $server 'dist/cloud/work/server' ($common + @('--runtime', 'win-x64', '--self-contained', 'true'))
    $payload = New-Item -ItemType Directory -Force (Join-Path $work 'payload')
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    foreach ($part in 'server', 'docker') {
        # tar écrit des chemins avec « / », contrairement à Compress-Archive sous Windows PowerShell.
        & "$env:SystemRoot\System32\tar.exe" -a -cf (Join-Path $payload "$part.zip") -C (Join-Path $work $part) .
        if ($LASTEXITCODE -ne 0) { throw "L'archive $part a échoué." }
    }
    Invoke-Publish 'src/Cubane.Cloud.Setup' 'dist/cloud/work/setup' ($common + @('--runtime', 'win-x64', '--self-contained', 'true',
        '--property:PublishSingleFile=true', '--property:IncludeNativeLibrariesForSelfExtract=true', "--property:PayloadDirectory=$payload"))
    Copy-Item -LiteralPath (Join-Path $work 'setup\Cubane.Cloud.Setup.exe') -Destination (Join-Path $out "CubaneCloud-Setup-$version.exe") -Force
    Remove-Item -LiteralPath $work -Recurse -Force
}
finally { Pop-Location }

Get-ChildItem -LiteralPath $out -File | ForEach-Object { '{0} ({1:N0} Mo)' -f $_.FullName, ($_.Length / 1MB) }
