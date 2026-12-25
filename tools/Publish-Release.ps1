<#
.SYNOPSIS
  Prépare et publie une version de Cubane. Appelé par build.cmd.

.DESCRIPTION
  1. Contrôles : branche main à jour, accès GitHub.
  2. Dépendances NuGet : mises à jour disponibles et vulnérabilités connues.
  3. Version M.mmm.BB (majeure, mineure, build), écrite dans Directory.Build.props et les manifestes.
     Une version jamais publiée (pas de tag sur GitHub) est reprise telle quelle.
  4. Compilation, tests sous WSL, installeur de Cubane et paquets de CubaneCloud.
  5. Après confirmation : commit de tout le dossier, push de main et du tag. Le tag déclenche
     .github/workflows/release.yml, qui crée la release ; le script attend son résultat.
  En cas d'échec ou de refus avant le commit, les fichiers de version sont remis dans leur état initial.

.EXAMPLE
  build.cmd                 numéro de build suivant
  build.cmd mineure         version mineure suivante
  build.cmd -SansPublier    s'arrête avant le commit
#>
param(
    [ValidateSet('build', 'mineure', 'majeure')]
    [string] $Niveau = 'build',
    [switch] $SansPublier
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$utf8 = New-Object System.Text.UTF8Encoding $false
# Git utilise les identifiants de gh (GH_TOKEN), pas ceux du gestionnaire de Windows.
$auth = '-c', 'credential.helper=', '-c', 'credential.helper=!gh auth git-credential'
$written = @{}   # chemin -> contenu avant et après, pour annuler

function Write-Step([string] $Text) { Write-Host "`n== $Text" -ForegroundColor Cyan }

function Assert-Success([string] $Message) { if ($LASTEXITCODE -ne 0) { throw "$Message (code $LASTEXITCODE)." } }

function Confirm-Step([string] $Question) { (Read-Host "$Question [o/N]") -match '^\s*(o|oui)\s*$' }

function Invoke-Tool([string] $Script, [string[]] $Arguments = @()) {
    & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot $Script) @Arguments
}

function Set-FileText([string] $RelativePath, [string] $Pattern, [string] $Replacement) {
    $path = Join-Path $root $RelativePath
    $before = [IO.File]::ReadAllText($path)
    $regex = New-Object regex $Pattern
    if (-not $regex.IsMatch($before)) { throw "Version introuvable dans $RelativePath." }
    $after = $regex.Replace($before, $Replacement, 1)
    if ($after -ceq $before) { return }
    # Le BOM éventuel est conservé.
    $bytes = [IO.File]::ReadAllBytes($path)
    $bom = $bytes.Length -ge 3 -and $bytes[0] -eq 0xEF -and $bytes[1] -eq 0xBB -and $bytes[2] -eq 0xBF
    [IO.File]::WriteAllText($path, $after, (New-Object System.Text.UTF8Encoding $bom))
    $written[$path] = @{ Bytes = $bytes; After = $after }
}

function Undo-Version {
    foreach ($path in @($written.Keys)) {
        # Un fichier modifié entre-temps par quelqu'un d'autre n'est pas écrasé.
        if ([IO.File]::ReadAllText($path) -ceq $written[$path].After) { [IO.File]::WriteAllBytes($path, $written[$path].Bytes) }
        else { Write-Warning "$path a changé pendant l'exécution : version non rétablie." }
    }
    $written.Clear()
}

function Get-PackageReport([string] $Option) {
    $lines = Invoke-Tool 'Invoke-HiddenDesktop.ps1' (@('dotnet', 'list', 'Cubane.slnx', 'package', $Option, '--format', 'json') +
        $(if ($Option -eq '--vulnerable') { '--include-transitive' }))
    $text = $lines -join "`n"
    if ($LASTEXITCODE -ne 0) { throw "La vérification des dépendances a échoué :`n$text" }
    $report = $text.Substring([Math]::Max(0, $text.IndexOf('{'))) | ConvertFrom-Json
    foreach ($framework in $report.projects | ForEach-Object { $_.frameworks } | Where-Object { $_ }) {
        @($framework.topLevelPackages) + @($framework.transitivePackages) | Where-Object { $_ }
    }
}

function Test-Notes([string] $Changelog, [string] $Title) {
    $Changelog -match "(?ms)^## $([regex]::Escape($Title))[ \t]*\r?\n(?<notes>.*?)(?=^## |\z)" -and $Matches.notes.Trim()
}

Push-Location $root
$committed = $false
try {
    Write-Step 'Contrôles'
    if ((git branch --show-current) -ne 'main') { throw 'Placez-vous sur la branche main.' }
    if ((git remote get-url origin) -notmatch 'github\.com[:/](?<owner>[^/]+)/(?<name>[^/]+?)(\.git)?$') { throw "origin n'est pas un dépôt GitHub." }
    $repo = "$($Matches.owner)/$($Matches.name)"
    # Le compte gh actif peut être un autre : prendre celui du propriétaire, pour ce script seulement.
    $token = gh auth token --hostname github.com --user $Matches.owner
    Assert-Success "Compte GitHub $($Matches.owner) absent de gh : lancez gh auth login"
    $env:GH_TOKEN = $token
    $env:GH_REPO = $repo
    if ((gh repo view $repo --json viewerPermission --jq .viewerPermission) -notin 'ADMIN', 'MAINTAIN', 'WRITE') { throw "Pas de droit d'écriture sur $repo." }
    git @auth fetch --quiet origin main
    Assert-Success 'GitHub est injoignable'
    git merge-base --is-ancestor origin/main HEAD
    Assert-Success "main est en retard sur GitHub : récupérez d'abord les commits distants"
    Write-Host "Dépôt : $repo"

    Write-Step 'Dépendances'
    $outdated = @(Get-PackageReport '--outdated' | Sort-Object id -Unique)
    $vulnerable = @(Get-PackageReport '--vulnerable' | Sort-Object id, resolvedVersion -Unique)
    foreach ($package in $outdated) { Write-Host ('  {0} : {1} -> {2}' -f $package.id, $package.resolvedVersion, $package.latestVersion) }
    foreach ($package in $vulnerable) {
        Write-Host ('  VULNÉRABLE : {0} {1} ({2})' -f $package.id, $package.resolvedVersion,
            (($package.vulnerabilities | ForEach-Object { $_.severity } | Sort-Object -Unique) -join ', ')) -ForegroundColor Red
    }
    if ($outdated.Count + $vulnerable.Count -eq 0) { Write-Host 'Toutes les dépendances sont à jour.' }
    elseif (-not $SansPublier -and -not (Confirm-Step 'Continuer avec les versions actuelles ?')) { throw 'Arrêt demandé.' }

    Write-Step 'Version'
    $current = ([xml][IO.File]::ReadAllText((Join-Path $root 'Directory.Build.props'))).Project.PropertyGroup.Version
    if ($current -notmatch '^(\d)\.(\d{3})\.(\d{2})$') { throw "Version $current invalide : format attendu 0.000.00." }
    $major, $minor, $build = [int] $Matches[1], [int] $Matches[2], [int] $Matches[3]
    # La première version est étiquetée à l'ancien format, avec un zéro de plus : v01.000.01.
    $remoteTag = git @auth ls-remote --tags origin "refs/tags/v$current" "refs/tags/v0$current"
    Assert-Success 'Lecture des tags impossible'
    if ($remoteTag) {
        switch ($Niveau) {
            'majeure' { $major++; $minor = 0; $build = 1 }
            'mineure' { $minor++; $build = 1 }
            'build' { $build++ }
        }
        # Après le build 99, la mineure augmente et le build repart à 01.
        if ($build -gt 99) { $minor++; $build = 1 }
        if ($minor -gt 999) { throw 'Version mineure épuisée (999) : lancez build.cmd majeure.' }
        if ($major -gt 9) { throw 'Version majeure épuisée (9).' }
    }
    elseif ($PSBoundParameters.ContainsKey('Niveau')) { Write-Warning "$current n'a jamais été publiée : elle est reprise sans changer de numéro." }
    $version = '{0}.{1:000}.{2:00}' -f $major, $minor, $build
    $tag = "v$version"

    $changelog = [IO.File]::ReadAllText((Join-Path $root 'CHANGELOG.md'))
    if (-not (Test-Notes $changelog $version)) {
        if (-not (Test-Notes $changelog 'À venir')) { throw "Décrivez les nouveautés dans CHANGELOG.md, sous « ## À venir », puis relancez." }
        Set-FileText 'CHANGELOG.md' '(?m)^## À venir[ \t]*(?=\r?$)' "## $version"
    }
    Set-FileText 'Directory.Build.props' '<Version>[^<]*</Version>' "<Version>$version</Version>"
    foreach ($manifest in 'src\Cubane.App\app.manifest', 'src\Cubane.Cloud.Setup\app.manifest') {
        Set-FileText $manifest '(?<=<assemblyIdentity version=")[\d.]+' "$major.$minor.$build.0"
    }
    Write-Host "$current -> $version"

    Write-Step 'Compilation de la solution (Cubane et CubaneCloud)'
    Invoke-Tool 'Invoke-HiddenDesktop.ps1' @('dotnet', 'build', 'Cubane.slnx', '--configuration', 'Release', '--nologo', '--verbosity', 'quiet')
    Assert-Success 'La compilation a échoué'
    Write-Step 'Tests (WSL)'
    Invoke-Tool 'Invoke-InWsl.ps1'
    Assert-Success 'Les tests ont échoué'
    Write-Step 'Installeur de Cubane'
    Invoke-Tool 'Build-Installer.ps1'
    Assert-Success "L'installeur de Cubane a échoué"
    Write-Step 'Paquets de CubaneCloud'
    Invoke-Tool 'Build-CloudInstaller.ps1'
    Assert-Success 'Les paquets de CubaneCloud ont échoué'

    if ($SansPublier) {
        Undo-Version
        Write-Host "`nEssai réussi pour $version. Rien n'a été publié, les fichiers de version sont rétablis." -ForegroundColor Green
        exit 0
    }

    Write-Step "Publication de $version"
    git -c core.quotepath=off status --short
    if (-not (Confirm-Step "Commiter tous ces fichiers, pousser main et publier $tag sur $repo ?")) { throw 'Arrêt demandé.' }
    git add --all
    Assert-Success 'git add a échoué'
    git diff --cached --quiet
    if ($LASTEXITCODE -ne 0) {
        git commit --quiet -m "Version $version"
        Assert-Success 'Le commit a échoué'
    }
    $committed = $true
    # Un tag local sans équivalent sur GitHub vient d'une tentative précédente.
    git tag --force $tag
    Assert-Success 'La création du tag a échoué'
    # main et le tag partent ensemble ou pas du tout.
    git @auth push --atomic origin main "refs/tags/$tag"
    Assert-Success 'Le push a échoué ; relancez build.cmd, la même version sera reprise'

    Write-Step 'Release GitHub'
    $run = $null
    for ($i = 0; $i -lt 24 -and -not $run; $i++) {
        Start-Sleep -Seconds 5
        $run = gh run list --workflow release.yml --branch $tag --limit 1 --json databaseId --jq '.[].databaseId'
    }
    if (-not $run) { throw "Le workflow n'a pas démarré : voir https://github.com/$repo/actions" }
    gh run watch $run --exit-status --interval 15
    Assert-Success "Le workflow a échoué : corrigez, ou relancez-le avec gh run rerun $run --failed"
    $url = gh release view $tag --json url --jq .url
    Assert-Success 'Release introuvable'
    Write-Host "`nVersion $version publiée : $url" -ForegroundColor Green
}
catch {
    if (-not $committed) { Undo-Version }
    Write-Host "`nÉchec : $($_.Exception.Message)" -ForegroundColor Red
    exit 1
}
finally { Pop-Location }
