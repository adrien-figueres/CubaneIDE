<#
.SYNOPSIS
  Installe réellement le service Windows CubaneCloud, le contrôle, puis le désinstalle.

.DESCRIPTION
  Demande une élévation (une seule fenêtre UAC). Refuse de démarrer si CubaneCloud est déjà installé.
  Le serveur est publié comme dans Build-RemoteInstaller.ps1 ; l'installation passe par le même moteur que l'assistant graphique.

.EXAMPLE
  powershell -NoProfile -ExecutionPolicy Bypass -File tools\RemoteWindowsSmoke\run.ps1
#>
param([string] $Work, [int] $Port = 8795)
$ErrorActionPreference = 'Stop'

if (-not $Work) {
    if ((Get-Service CubaneRemote -ErrorAction SilentlyContinue) -or (Test-Path "$env:ProgramFiles\Cubane Remote")) {
        throw 'CubaneCloud est déjà installé : essai annulé pour ne pas y toucher.'
    }
    $root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
    $Work = Join-Path $env:TEMP ('cubane-remote-service-' + [guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory $Work | Out-Null
    try {
        Push-Location $root
        try {
            & powershell -NoProfile -ExecutionPolicy Bypass -File tools\Invoke-HiddenDesktop.ps1 dotnet publish src/Cubane.Remote `
                --configuration Release --runtime win-x64 --self-contained true --output "$Work\package\server" --nologo --verbosity quiet | Out-Host
            if ($LASTEXITCODE -ne 0) { throw "La publication a échoué ($LASTEXITCODE)." }
        }
        finally { Pop-Location }
        $arguments = "-NoProfile -ExecutionPolicy Bypass -File `"$PSCommandPath`" -Work `"$Work`" -Port $Port"
        $process = Start-Process powershell.exe -ArgumentList $arguments -Verb RunAs -WindowStyle Hidden -Wait -PassThru
        if (Test-Path "$Work\log.txt") { Get-Content "$Work\log.txt" -Encoding UTF8 }
        exit $process.ExitCode
    }
    finally { Remove-Item -LiteralPath $Work -Recurse -Force -ErrorAction SilentlyContinue }
}

# Partie élevée.
$ErrorActionPreference = 'Continue'
[Console]::OutputEncoding = [Text.Encoding]::UTF8
$exe = "$Work\package\server\Cubane.Remote.exe"
$installed = "$env:ProgramFiles\Cubane Remote"
$utf8 = New-Object Text.UTF8Encoding $false
$script:started = $false

function Log([string] $Text) { [IO.File]::AppendAllText("$Work\log.txt", $Text + "`r`n", $utf8) }
function Assert([bool] $Success, [string] $Label) { if (-not $Success) { throw "ÉCHEC : $Label" } }
function Body([string] $Name, [string] $Json) { [IO.File]::WriteAllText("$Work\$Name", $Json, $utf8); "@$Work\$Name" }
function Code { & "$env:SystemRoot\System32\curl.exe" -sk -m 15 -o NUL -w '%{http_code}' @args }
function Setup {
    $script:started = $true
    & $exe @args 2>&1 | ForEach-Object { Log "    $_" }
    $script:code = $LASTEXITCODE
}
function Check([string] $Base) {
    $json = 'Content-Type: application/json'
    $service = Get-CimInstance Win32_Service -Filter "Name='CubaneRemote'"
    Assert ($service.State -eq 'Running' -and $service.StartMode -eq 'Auto') 'service démarré et automatique'
    Assert ($service.StartName -eq 'NT SERVICE\CubaneRemote') "compte du service : $($service.StartName)"
    Assert ((Code "$Base/") -eq '200') 'page'
    Assert ((Code "$Base/api/devices") -eq '401') 'lecture sans connexion'
    Assert ((Code -H 'Host: pirate.example' "$Base/health") -eq '400') 'hôte inconnu'
    Assert ((Code -H "Origin: $Base" -H $json --data-binary (Body 'faux.json' '{"user":"admin","password":"faux"}') "$Base/api/login") -eq '403') 'mauvais mot de passe'
    Assert ((Code -c "$Work\jar" -H "Origin: $Base" -H $json --data-binary (Body 'login.json' '{"user":"admin","password":"un mot de passe long","remember":true}') "$Base/api/login") -eq '204') 'connexion'
    Assert ((Code -b "$Work\jar" -H 'Origin: https://pirate.example' -H $json --data-binary (Body 'user.json' '{"name":"x","password":"un autre mot de passe"}') "$Base/api/admin/users") -eq '403') 'origine étrangère'
    # Écriture des données par le compte du service : appairage, puis retrait.
    $pair = & "$env:SystemRoot\System32\curl.exe" -sk -H $json --data-binary (Body 'pair.json' '{"user":"admin","password":"un mot de passe long","device":"Essai"}') "$Base/api/pair" | ConvertFrom-Json
    Assert ([bool]$pair.token) 'appairage'
    Assert ((Code -X DELETE -H "Authorization: Bearer $($pair.token)" "$Base/api/link") -eq '204') 'retrait de l''appareil'
    # Données fermées aux comptes ordinaires.
    $others = (Get-Acl "$installed\data").Access | ForEach-Object { $_.IdentityReference.Translate([Security.Principal.SecurityIdentifier]).Value } |
        Where-Object { $_ -notin 'S-1-5-18', 'S-1-5-32-544' -and $_ -notlike 'S-1-5-80-*' }
    Assert (-not $others) "données protégées ($others)"
}
function FirewallOpen { & netsh advfirewall firewall show rule name='Cubane Remote' | Out-Null; $LASTEXITCODE -eq 0 }

$result = 1
try {
    $env:CUBANE_REMOTE_PASSWORD = 'un mot de passe long'

    Log '== installation, accès réseau en HTTPS'
    Setup setup --yes --mode service --access network --port $Port
    Assert ($code -eq 0) 'installation'
    Check "https://127.0.0.1:$Port"
    Assert (FirewallOpen) 'pare-feu ouvert'

    Log '== mise à jour vers l''accès local, mot de passe conservé'
    $env:CUBANE_REMOTE_PASSWORD = $null
    Setup setup --yes --access local
    Assert ($code -eq 0) 'mise à jour'
    Check "http://127.0.0.1:$Port"
    Assert (-not (FirewallOpen)) 'pare-feu refermé'

    Log '== mise à jour ratée : la version précédente doit revenir'
    $config = "$Work\package\server\appsettings.json"
    $original = if (Test-Path $config) { [IO.File]::ReadAllBytes($config) }
    [IO.File]::WriteAllText($config, '{', $utf8)
    Setup setup --yes
    if ($original) { [IO.File]::WriteAllBytes($config, $original) } else { Remove-Item $config }
    Assert ($code -ne 0) 'la mise à jour aurait dû échouer'
    for ($i = 0; $i -lt 30 -and (Code "http://127.0.0.1:$Port/health") -ne '200'; $i++) { Start-Sleep 1 }
    Check "http://127.0.0.1:$Port"

    Log '== désinstallation'
    Setup uninstall --yes --purge
    Assert ($code -eq 0) 'désinstallation'
    $script:started = $false
    Assert (-not (Get-Service CubaneRemote -ErrorAction SilentlyContinue)) 'service supprimé'
    Assert (-not (Test-Path $installed)) 'fichiers supprimés'
    Assert (-not (FirewallOpen)) 'règle de pare-feu supprimée'
    Log 'OK : installation, HTTPS, compte, droits, mise à jour, retour arrière et désinstallation du service Windows.'
    $result = 0
}
catch {
    Log "$_"
    Get-WinEvent -FilterHashtable @{ LogName = 'Application'; StartTime = (Get-Date).AddMinutes(-5) } -ErrorAction SilentlyContinue |
        Where-Object { $_.Message -match 'Cubane' } | Select-Object -First 4 | ForEach-Object { Log $_.Message }
}
finally {
    if ($script:started) { Log '== nettoyage'; Setup uninstall --yes --purge }
}
exit $result
