<#
.SYNOPSIS
  Testa, compila e empacota um mod deste repositorio.

.DESCRIPTION
  Um comando so, por jogo:
    1. roda os testes do nucleo (sem nenhum arquivo de jogo);
    2. compila a ferramenta de replay e o adaptador do jogo;
    3. monta o pacote no formato do Thunderstore / r2modman e gera
       dist\<Autor>-<Mod>-<versao>.zip, SHA256SUMS.txt e as notas da versao.

  O ZIP so recebe os arquivos da lista fechada abaixo. Nenhuma DLL do jogo,
  registro, configuracao local ou caminho desta maquina entra nele: o script
  confere e falha se encontrar algo fora da lista.

.EXAMPLE
  ./build/build.ps1 -Game NineSols

.EXAMPLE
  ./build/build.ps1 -Game NineSols -Author outro -GameLibs "C:\caminho\NineSols_Data\Managed"

.EXAMPLE
  ./build/build.ps1 -CoreOnly        # so o nucleo e os testes (nao precisa do jogo)
#>
[CmdletBinding()]
param(
    [ValidateSet('NineSols')]
    [string]$Game = 'NineSols',

    # Identificador de autor no nome do ZIP e no Thunderstore.
    [string]$Author = 'phcastello',

    # Pasta com as DLLs gerenciadas do jogo. Vazio = usa NineSolsPath de local.props.
    [string]$GameLibs = '',

    [switch]$SkipTests,
    [switch]$CoreOnly
)

Set-StrictMode -Version 2
$ErrorActionPreference = 'Stop'

$Root = Split-Path -Parent $PSScriptRoot
$Games = @{
    NineSols = @{
        Folder    = 'games/nine-sols'
        Project   = 'games/nine-sols/src/NineSolsDualSense/NineSolsDualSense.csproj'
        ModName   = 'NineSolsDualSense'
        Binaries  = @('NineSolsDualSense.dll', 'DualSenseHaptics.Core.dll')
        Notes     = 'docs/releases/nine-sols'
    }
}

function Invoke-Step([string]$Title, [scriptblock]$Body) {
    Write-Host ''
    Write-Host "== $Title" -ForegroundColor Cyan
    & $Body
    if ($LASTEXITCODE -ne $null -and $LASTEXITCODE -ne 0) { throw "$Title falhou (codigo $LASTEXITCODE)." }
}

function Get-Sha256([string]$Path) {
    $sha = [System.Security.Cryptography.SHA256]::Create()
    try {
        $stream = [System.IO.File]::OpenRead($Path)
        try { return ([System.BitConverter]::ToString($sha.ComputeHash($stream))).Replace('-', '').ToLowerInvariant() }
        finally { $stream.Dispose() }
    }
    finally { $sha.Dispose() }
}

function Test-ContainsText([byte[]]$Bytes, [string]$Text) {
    if ([string]::IsNullOrEmpty($Text) -or $Text.Length -lt 3) { return $false }
    foreach ($encoding in @([System.Text.Encoding]::UTF8, [System.Text.Encoding]::Unicode)) {
        $needle = $encoding.GetBytes($Text)
        $haystack = [System.Text.Encoding]::GetEncoding(28591).GetString($Bytes)
        $pattern = [System.Text.Encoding]::GetEncoding(28591).GetString($needle)
        if ($haystack.IndexOf($pattern, [System.StringComparison]::OrdinalIgnoreCase) -ge 0) { return $true }
    }
    return $false
}

# Os simbolos embutidos na DLL (bloco "MPDB") sao comprimidos: uma busca direta nos bytes nao os enxerga.
function Expand-EmbeddedPdb([byte[]]$Bytes) {
    $at = [System.Text.Encoding]::GetEncoding(28591).GetString($Bytes).IndexOf('MPDB', [System.StringComparison]::Ordinal)
    if ($at -lt 0) { throw 'DLL sem simbolos embutidos: nao da para conferir o que ha neles.' }
    $source = New-Object System.IO.MemoryStream($Bytes, ($at + 8), ($Bytes.Length - $at - 8))
    $inflate = New-Object System.IO.Compression.DeflateStream($source, [System.IO.Compression.CompressionMode]::Decompress)
    $target = New-Object System.IO.MemoryStream
    try { $inflate.CopyTo($target); $result = $target.ToArray() }
    finally { $inflate.Dispose(); $target.Dispose() }
    if ($result.Length -ne [System.BitConverter]::ToInt32($Bytes, $at + 4)) { throw 'Simbolos embutidos com tamanho inesperado.' }
    return , $result
}

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    throw 'O comando "dotnet" nao esta no PATH. Instale o SDK do .NET 10 (ou abra um terminal onde ele esteja disponivel).'
}

Push-Location $Root
try {
    # ---------------------------------------------------------------- 1. nucleo e testes
    if (-not $SkipTests) {
        Invoke-Step 'Testes do nucleo (sem arquivos de jogo)' {
            dotnet test 'src/core/DualSenseHaptics.Core.Tests/DualSenseHaptics.Core.Tests.csproj' -c Release --nologo -v minimal
        }
    }
    Invoke-Step 'Ferramenta de replay' {
        dotnet build 'tools/HapticReplay/HapticReplay.csproj' -c Release --nologo -v minimal
    }
    if ($CoreOnly) {
        Write-Host ''
        Write-Host 'Nucleo, testes e ferramenta de replay prontos (sem adaptador de jogo).' -ForegroundColor Green
        return
    }

    # ---------------------------------------------------------------- 2. adaptador
    $info = $Games[$Game]
    $project = Join-Path $Root $info.Project
    $buildArgs = @('build', $project, '-c', 'Release', '--nologo', '-v', 'minimal')
    if ($GameLibs -ne '') { $buildArgs += "-p:GameLibs=$GameLibs" }
    Invoke-Step "Adaptador $Game" { dotnet @buildArgs }

    [xml]$csproj = Get-Content -LiteralPath $project -Raw
    $version = ($csproj.Project.PropertyGroup | ForEach-Object { $_.Version } | Where-Object { $_ } | Select-Object -First 1)
    if (-not $version) { throw 'Versao nao encontrada no .csproj.' }
    $version = "$version".Trim()
    if ($version -notmatch '^\d+\.\d+\.\d+$') { throw "Versao '$version' nao esta no formato X.Y.Z exigido pelo Thunderstore." }
    if ($Author -notmatch '^[A-Za-z0-9_]+$') { throw "Autor '$Author' so pode ter letras, numeros e sublinhado." }

    # ---------------------------------------------------------------- 3. pacote
    $binDir = Join-Path (Split-Path -Parent $project) 'bin/Release'
    $packageDir = Join-Path $Root (Join-Path $info.Folder 'package')
    $stage = Join-Path $Root "artifacts/$Game/stage"
    if (Test-Path $stage) { Remove-Item -Recurse -Force $stage }
    New-Item -ItemType Directory -Force $stage | Out-Null

    foreach ($name in $info.Binaries) {
        Copy-Item -LiteralPath (Join-Path $binDir $name) -Destination $stage
    }
    Copy-Item -LiteralPath (Join-Path $packageDir 'icon.png') -Destination $stage
    if (-not (Test-Path -LiteralPath (Join-Path $Root 'LICENSE'))) { throw 'Falta o arquivo LICENSE na raiz: a GPL exige que ele acompanhe o pacote.' }

    # Textos entram sempre com fim de linha LF e sem BOM, qualquer que seja o checkout
    # ou a edicao do PowerShell: o mesmo codigo-fonte gera os mesmos bytes.
    $utf8NoBom = New-Object System.Text.UTF8Encoding($false)
    foreach ($name in @('README.md', 'CHANGELOG.md')) {
        $text = [System.IO.File]::ReadAllText((Join-Path $packageDir $name), $utf8NoBom)
        [System.IO.File]::WriteAllText((Join-Path $stage $name), ($text -replace "`r`n", "`n"), $utf8NoBom)
    }

    $licenseText = [System.IO.File]::ReadAllText((Join-Path $Root 'LICENSE'), $utf8NoBom)
    [System.IO.File]::WriteAllText((Join-Path $stage 'LICENSE'), ($licenseText -replace "`r`n", "`n"), $utf8NoBom)

    # manifest.json: o texto do repositorio e mantido; so o numero da versao e trocado pelo do .csproj.
    $manifestText = [System.IO.File]::ReadAllText((Join-Path $packageDir 'manifest.json'), $utf8NoBom) -replace "`r`n", "`n"
    $versionPattern = '("version_number"\s*:\s*")[^"]*(")'
    if ($manifestText -notmatch $versionPattern) { throw 'manifest.json: campo version_number nao encontrado.' }
    $manifestText = [regex]::Replace($manifestText, $versionPattern, ('${1}' + $version + '${2}'))
    $manifest = $manifestText | ConvertFrom-Json
    if ($manifest.version_number -ne $version) { throw 'manifest.json: nao foi possivel gravar a versao.' }
    if ($manifest.name -ne $info.ModName) { throw "manifest.json: name deveria ser $($info.ModName)." }
    if ($manifest.description.Length -gt 250) { throw 'manifest.json: description passa de 250 caracteres.' }
    if ($manifest.PSObject.Properties.Name -notcontains 'website_url') { throw 'manifest.json: falta website_url (pode ser vazio).' }
    if ($manifest.PSObject.Properties.Name -notcontains 'dependencies') { throw 'manifest.json: falta dependencies.' }
    [System.IO.File]::WriteAllText((Join-Path $stage 'manifest.json'), $manifestText.TrimEnd() + "`n", $utf8NoBom)

    # ---- conferencias do pacote
    $allowed = @($info.Binaries) + @('README.md', 'CHANGELOG.md', 'LICENSE', 'icon.png', 'manifest.json')
    $staged = Get-ChildItem -LiteralPath $stage -Recurse -File
    foreach ($file in $staged) {
        if ($allowed -notcontains $file.Name) { throw "Arquivo fora da lista do pacote: $($file.Name)" }
    }
    foreach ($name in $allowed) {
        if (-not (Test-Path -LiteralPath (Join-Path $stage $name))) { throw "Falta no pacote: $name" }
    }

    $png = [System.IO.File]::ReadAllBytes((Join-Path $stage 'icon.png'))
    $w = ([int]$png[16] -shl 24) -bor ([int]$png[17] -shl 16) -bor ([int]$png[18] -shl 8) -bor [int]$png[19]
    $h = ([int]$png[20] -shl 24) -bor ([int]$png[21] -shl 16) -bor ([int]$png[22] -shl 8) -bor [int]$png[23]
    if ($png[1] -ne 0x50 -or $w -ne 256 -or $h -ne 256) { throw "icon.png precisa ser PNG 256x256 (encontrado ${w}x${h})." }

    foreach ($name in @('README.md', 'CHANGELOG.md', 'manifest.json')) {
        $bytes = [System.IO.File]::ReadAllBytes((Join-Path $stage $name))
        if ($bytes.Length -ge 3 -and $bytes[0] -eq 0xEF -and $bytes[1] -eq 0xBB -and $bytes[2] -eq 0xBF) {
            throw "$name esta com BOM; o Thunderstore exige UTF-8 sem BOM."
        }
    }

    # Nada desta maquina pode ir dentro dos binarios ou dos textos.
    # (O nome de usuario sozinho nao entra na lista: pode ser parte legitima de outro texto,
    #  como o identificador de autor. A pasta de usuario e a raiz do repositorio cobrem os caminhos.)
    $private = @($env:COMPUTERNAME, $Root, ($Root -replace '\\', '/'), $env:USERPROFILE, ($env:USERPROFILE -replace '\\', '/')) |
        Where-Object { $_ -and $_.Length -ge 5 }
    foreach ($file in $staged) {
        $bytes = [System.IO.File]::ReadAllBytes($file.FullName)
        foreach ($text in $private) {
            if (Test-ContainsText $bytes $text) { throw "$($file.Name) contem um dado desta maquina ('$text')." }
        }
        if ($file.Extension -eq '.dll') {
            $symbols = Expand-EmbeddedPdb $bytes
            # As barras do Windows aparecem dobradas dentro de JSON.
            foreach ($text in ($private + @($private | ForEach-Object { $_ -replace '\\', '\\' }) | Select-Object -Unique)) {
                if (Test-ContainsText $symbols $text) { throw "$($file.Name) contem um dado desta maquina nos simbolos ('$text')." }
            }
        }
    }

    # ---- ZIP: arquivos na raiz, barras normais, datas fixas (reproduzivel)
    $dist = Join-Path $Root 'dist'
    New-Item -ItemType Directory -Force $dist | Out-Null
    $zipName = "$Author-$($info.ModName)-$version.zip"
    $zipPath = Join-Path $dist $zipName
    if (Test-Path $zipPath) { Remove-Item -Force $zipPath }

    Add-Type -AssemblyName System.IO.Compression
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $fixedDate = New-Object System.DateTimeOffset(2026, 1, 1, 0, 0, 0, [System.TimeSpan]::Zero)
    $zipStream = [System.IO.File]::Open($zipPath, [System.IO.FileMode]::CreateNew)
    try {
        $archive = New-Object System.IO.Compression.ZipArchive($zipStream, [System.IO.Compression.ZipArchiveMode]::Create)
        try {
            foreach ($name in ($allowed | Sort-Object)) {
                $entry = $archive.CreateEntry($name, [System.IO.Compression.CompressionLevel]::Optimal)
                $entry.LastWriteTime = $fixedDate
                $out = $entry.Open()
                try {
                    $bytes = [System.IO.File]::ReadAllBytes((Join-Path $stage $name))
                    $out.Write($bytes, 0, $bytes.Length)
                }
                finally { $out.Dispose() }
            }
        }
        finally { $archive.Dispose() }
    }
    finally { $zipStream.Dispose() }

    # ---- somas e notas
    $notesSource = Join-Path $Root "$($info.Notes)-$version.md"
    $notesName = "$($info.ModName)-$version-notas.md"
    if (Test-Path -LiteralPath $notesSource) {
        $notesText = [System.IO.File]::ReadAllText($notesSource, $utf8NoBom) -replace "`r`n", "`n"
        [System.IO.File]::WriteAllText((Join-Path $dist $notesName), $notesText, $utf8NoBom)
    }
    else {
        Write-Warning "Notas da versao nao encontradas em $notesSource."
    }

    $sums = @()
    foreach ($file in (Get-ChildItem -LiteralPath $dist -File | Where-Object { $_.Name -like "*$($info.ModName)-$version*" } | Sort-Object Name)) {
        $sums += "$(Get-Sha256 $file.FullName)  $($file.Name)"
    }
    [System.IO.File]::WriteAllText((Join-Path $dist 'SHA256SUMS.txt'), (($sums -join "`n") + "`n"), $utf8NoBom)

    Write-Host ''
    Write-Host "Pacote pronto: $zipPath" -ForegroundColor Green
    Write-Host ("Tamanho: {0:N0} bytes" -f (Get-Item $zipPath).Length)
    Write-Host 'Conteudo:'
    $check = [System.IO.Compression.ZipFile]::OpenRead($zipPath)
    try { $check.Entries | ForEach-Object { Write-Host ("  {0,-28} {1,9:N0}" -f $_.FullName, $_.Length) } }
    finally { $check.Dispose() }
    Write-Host 'SHA-256:'
    $sums | ForEach-Object { Write-Host "  $_" }
}
finally {
    Pop-Location
}
