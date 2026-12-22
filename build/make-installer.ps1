<#
.SYNOPSIS
  Gera o instalador de dois cliques de um pacote ja pronto.

.DESCRIPTION
  Grava no modelo (games/<jogo>/install/setup.template.cmd) a versao, o endereco da release e o
  SHA-256 do ZIP. O instalador so aceita exatamente esse ZIP: gere-o a partir do arquivo que
  esta (ou vai ficar) na release. Atualiza tambem o SHA256SUMS.txt ao lado, com o ZIP e o instalador.

.EXAMPLE
  ./build/make-installer.ps1 -Zip dist/phcastello-NineSolsDualSense-0.1.0.zip
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)][string]$Zip,
    [string]$Repository = 'https://github.com/phcastello/dualsense-mods',
    [string]$TagPrefix = 'nine-sols-v',
    [string]$Template = 'games/nine-sols/install/setup.template.cmd'
)

Set-StrictMode -Version 2
$ErrorActionPreference = 'Stop'
$Root = Split-Path -Parent $PSScriptRoot
$zipPath = (Resolve-Path -LiteralPath $Zip).ProviderPath
$zipName = [System.IO.Path]::GetFileName($zipPath)
if ($zipName -notmatch '^[A-Za-z0-9_]+-([A-Za-z0-9_]+)-(\d+\.\d+\.\d+)\.zip$') { throw "Nome de pacote inesperado: $zipName" }
$modName = $Matches[1]
$version = $Matches[2]

$sha = [System.Security.Cryptography.SHA256]::Create()
try { $hash = ([System.BitConverter]::ToString($sha.ComputeHash([System.IO.File]::ReadAllBytes($zipPath)))).Replace('-', '').ToLowerInvariant() }
finally { $sha.Dispose() }

$utf8NoBom = New-Object System.Text.UTF8Encoding($false)
$text = [System.IO.File]::ReadAllText((Join-Path $Root $Template), $utf8NoBom)
$values = @{ VERSION = $version; ZIPNAME = $zipName; ZIPURL = "$Repository/releases/download/$TagPrefix$version/$zipName"; ZIPSHA256 = $hash }
foreach ($key in $values.Keys) {
    if (-not $text.Contains("@@$key@@")) { throw "O modelo nao tem @@$key@@." }
    $text = $text.Replace("@@$key@@", $values[$key])
}
if ($text -match '@@[A-Z0-9]+@@') { throw "Sobrou um campo sem valor no modelo: $($Matches[0])" }

# O cmd.exe exige CRLF.
$text = ($text -replace "`r`n", "`n") -replace "`n", "`r`n"
$output = Join-Path ([System.IO.Path]::GetDirectoryName($zipPath)) "$modName-$version-Setup.cmd"
[System.IO.File]::WriteAllText($output, $text, $utf8NoBom)

$sha = [System.Security.Cryptography.SHA256]::Create()
try { $setupHash = ([System.BitConverter]::ToString($sha.ComputeHash([System.IO.File]::ReadAllBytes($output)))).Replace('-', '').ToLowerInvariant() }
finally { $sha.Dispose() }
$sums = Join-Path ([System.IO.Path]::GetDirectoryName($zipPath)) 'SHA256SUMS.txt'
[System.IO.File]::WriteAllText($sums, "$setupHash  $([System.IO.Path]::GetFileName($output))`n$hash  $zipName`n", $utf8NoBom)
Write-Host "Instalador pronto: $output"
