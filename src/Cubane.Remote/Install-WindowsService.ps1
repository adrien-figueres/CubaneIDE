#Requires -RunAsAdministrator
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $PublishDirectory,
    [Parameter(Mandatory)] [string] $ProfilePath,
    [Parameter(Mandatory)] [PSCredential] $ServiceCredential,
    [ValidateRange(1,65535)] [int] $Port = 8765
)

$ErrorActionPreference = 'Stop'
$serviceName = 'CubaneRemote'
if (Get-Service -Name $serviceName -ErrorAction SilentlyContinue) {
    throw "Le service $serviceName existe deja."
}
$binary = (Resolve-Path -LiteralPath (Join-Path $PublishDirectory 'Cubane.Remote.exe')).ProviderPath
$profile = (Resolve-Path -LiteralPath $ProfilePath).ProviderPath
if (-not (Test-Path -LiteralPath $profile -PathType Container)) {
    throw 'Le profil doit etre un dossier.'
}
$deviceLabel = $env:COMPUTERNAME
$profile = $profile -replace '(\\+)$', '$1$1'
$command = '"{0}" --Remote:Devices:0:Id=local "--Remote:Devices:0:Name={1}" "--Remote:Devices:0:Profile={2}" --Remote:Port={3}' -f $binary,$deviceLabel,$profile,$Port
$options = @{
    Name = $serviceName
    DisplayName = 'Cubane Remote'
    BinaryPathName = $command
    Credential = $ServiceCredential
    StartupType = 'Automatic'
    Description = 'Consultation en lecture seule des historiques Cubane sur 127.0.0.1.'
}
New-Service @options
Start-Service -Name $serviceName
