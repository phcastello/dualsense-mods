<# : Nine Sols DualSense - instalador / installer (GPL-3.0-only)
@echo off
rem Um arquivo so: esta parte abre o PowerShell, que le o resto deste mesmo arquivo.
rem One file: this part starts PowerShell, which reads the rest of this same file.
setlocal DisableDelayedExpansion
title Nine Sols DualSense
set "NSDS_SELF=%~f0"
set "NSDS_ARG1=%~1"
set "NSDS_ARG2=%~2"
set "NSDS_ARG3=%~3"
"%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -Command "& ([ScriptBlock]::Create([IO.File]::ReadAllText($env:NSDS_SELF)))"
set "NSDS_CODE=%ERRORLEVEL%"
if "%NSDS_CODE%"=="0" exit /b 0
if "%NSDS_CODE%"=="73" exit /b 1
echo.
echo   O instalador nao conseguiu abrir ou foi interrompido.
echo   The installer could not start or was interrupted.
echo   Instalacao manual / Manual install: https://github.com/phcastello/dualsense-mods
set "NSDS_WAIT=1"
for %%Q in (/quiet -quiet /silencioso -silencioso) do (
  if /i "%NSDS_ARG1%"=="%%Q" set "NSDS_WAIT="
  if /i "%NSDS_ARG2%"=="%%Q" set "NSDS_WAIT="
  if /i "%NSDS_ARG3%"=="%%Q" set "NSDS_WAIT="
)
if defined NSDS_WAIT pause
exit /b 1
#>

# Uso / Usage:
#   dois cliques / double click            instala; se ja houver algo instalado, pergunta o que fazer
#   Setup.cmd "C:\...\Nine Sols"           usa esta pasta do jogo / uses this game folder
#   Setup.cmd /instalar | /install         instala sem o menu / installs without the menu
#   Setup.cmd /desligar | /off             o jogo passa a abrir sem mods / the game starts without mods
#   Setup.cmd /ligar    | /on              volta a abrir com mods / back to starting with mods
#   Setup.cmd /remover  | /remove          remove o mod / removes the mod
#   ... /silencioso     | /quiet           nao pergunta nada e nao espera Enter / asks nothing
#
# O que ele faz: acha o jogo pela Steam, baixa o BepInExPack (Thunderstore) e o mod (GitHub),
# confere o SHA-256 dos dois contra os valores abaixo e copia os arquivos para a pasta do jogo.
# Nao pede administrador e nao mexe em saves, na Steam, no Bluetooth nem nos arquivos do jogo.

Set-StrictMode -Version 2
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

$Mod = @{
    Version = '@@VERSION@@'
    File    = '@@ZIPNAME@@'
    Url     = '@@ZIPURL@@'
    Sha256  = '@@ZIPSHA256@@'
}
$Loader = @{
    Version = '5.4.2305'
    File    = 'BepInEx-BepInExPack-5.4.2305.zip'
    Url     = 'https://thunderstore.io/package/download/BepInEx/BepInExPack/5.4.2305/'
    Sha256  = 'f99b6302b6bdca5bab26f275c261cca448b29bbac34eaa5cbebb42c4246fb244'
}
$Site = 'https://github.com/phcastello/dualsense-mods'
$AppId = '1809540'
$ModFileNames = @('NineSolsDualSense.dll', 'DualSenseHaptics.Core.dll', 'README.md', 'CHANGELOG.md', 'LICENSE', 'icon.png', 'manifest.json')
$ModFolder = 'BepInEx\plugins\NineSolsDualSense'
$SettingsFile = 'BepInEx\config\phcastello.NineSolsDualSense.cfg'
$DataFolder = 'BepInEx\NineSolsDualSense'
$RecordFile = 'BepInEx\NineSolsDualSense\instalador.json'
$LoaderSettings = 'BepInEx\config\BepInEx.cfg'
$LoaderSwitch = 'doorstop_config.ini'
$BackupSuffix = '.antes-do-mod'
$TempSuffix = '.nsds-novo'
# Os unicos nomes que a anotacao pode citar: nada fora destes e apagado ou movido.
$LoaderNames = '^(winhttp\.dll|doorstop_config\.ini|\.doorstop_version|BepInEx\\config\\BepInEx\.cfg|BepInEx\\core\\[^\\/:]+)$'
$LoaderCore = @('BepInEx', 'BepInEx.Preloader', '0Harmony', 'Mono.Cecil', 'MonoMod.RuntimeDetour', 'MonoMod.Utils')

$Portuguese = [System.Globalization.CultureInfo]::CurrentUICulture.TwoLetterISOLanguageName -eq 'pt'
# Um objeto so, alterado por dentro: "$script:" apontaria para outro lugar, porque isto roda como ScriptBlock.
$Options = @{ Quiet = $false; Action = ''; Game = '' }

# ------------------------------------------------------------------ apoio

function T([string]$Pt, [string]$En) { if ($Portuguese) { $Pt } else { $En } }
function Say([string]$Text, [string]$Color = 'Gray') { foreach ($line in $Text.Split("`n")) { Write-Host "  $line" -ForegroundColor $Color } }
function Join-Parts([string]$First, [string]$Second) { return [System.IO.Path]::Combine($First, $Second) }

# Um erro previsto: a mensagem ja diz o que fazer.
function Stop-Setup([string]$Pt, [string]$En) {
    $known = New-Object System.Exception((T $Pt $En))
    $known.Data['NsdsKnown'] = $true
    throw $known
}

function Get-Sha256([byte[]]$Bytes) {
    $sha = [System.Security.Cryptography.SHA256]::Create()
    try { return ([System.BitConverter]::ToString($sha.ComputeHash($Bytes))).Replace('-', '').ToLowerInvariant() }
    finally { $sha.Dispose() }
}

function Get-FileSha256([string]$Path) { return Get-Sha256 ([System.IO.File]::ReadAllBytes($Path)) }

# Entrada fechada (sem teclado) devolve nulo.
function Read-Answer([string]$Pt, [string]$En) {
    $answer = Read-Host ('  ' + (T $Pt $En))
    if ($null -eq $answer) { return '' }
    return ([string]$answer).Trim()
}

function Confirm-Yes([string]$Pt, [string]$En) {
    if ($Options.Quiet) { return $false }
    return (Read-Answer "$Pt [s/N]" "$En [y/N]") -match '^[sSyY]'
}

# ------------------------------------------------------------------ achar o jogo

function Resolve-GameFolder([string]$Path) {
    if ([string]::IsNullOrEmpty($Path)) { return $null }
    $Path = $Path.Trim().Trim('"').Trim()
    if ($Path -eq '') { return $null }
    try {
        if ([System.IO.File]::Exists($Path)) { $Path = [System.IO.Path]::GetDirectoryName($Path) }
        if ([System.IO.File]::Exists((Join-Parts $Path 'NineSols.exe')) -and [System.IO.Directory]::Exists((Join-Parts $Path 'NineSols_Data'))) {
            return [System.IO.Path]::GetFullPath($Path).TrimEnd('\')
        }
    }
    catch { }
    return $null
}

function Get-SteamRoots {
    foreach ($entry in @(@('HKCU:\Software\Valve\Steam', 'SteamPath'), @('HKLM:\SOFTWARE\WOW6432Node\Valve\Steam', 'InstallPath'), @('HKLM:\SOFTWARE\Valve\Steam', 'InstallPath'))) {
        $key = Get-Item -LiteralPath $entry[0] -ErrorAction SilentlyContinue
        if ($key) {
            $value = [string]$key.GetValue($entry[1])
            if ($value) { $value.Replace('/', '\') }
        }
    }
}

function Get-SteamLibraries([string[]]$Roots) {
    foreach ($root in $Roots) {
        $root
        $list = Join-Parts $root 'steamapps\libraryfolders.vdf'
        if (-not [System.IO.File]::Exists($list)) { continue }
        # "path" "E:\\SteamLibrary" (formato atual) ou "1" "E:\\SteamLibrary" (formato antigo)
        foreach ($match in [regex]::Matches([System.IO.File]::ReadAllText($list), '"(?:path|\d+)"\s+"([^"]*\\[^"]*)"')) {
            $match.Groups[1].Value.Replace('\\', '\')
        }
    }
}

function Find-Game([string[]]$Libraries) {
    # Primeiro onde a Steam diz que o jogo esta; so depois uma pasta com o nome dele (pode ser copia antiga).
    foreach ($library in $Libraries) {
        try {
            $manifest = Join-Parts $library "steamapps\appmanifest_$AppId.acf"
            if (-not [System.IO.File]::Exists($manifest)) { continue }
            $match = [regex]::Match([System.IO.File]::ReadAllText($manifest), '"installdir"\s+"([^"]+)"')
            if (-not $match.Success) { continue }
            $found = Resolve-GameFolder (Join-Parts (Join-Parts $library 'steamapps\common') $match.Groups[1].Value)
            if ($found) { return $found }
        }
        catch { }
    }
    foreach ($library in $Libraries) {
        try {
            $found = Resolve-GameFolder (Join-Parts $library 'steamapps\common\Nine Sols')
            if ($found) { return $found }
        }
        catch { }
    }
    return $null
}

function Get-GameFolder {
    if ($Options.Game -ne '') {
        $found = Resolve-GameFolder $Options.Game
        if ($found) { return $found }
        Stop-Setup "Não achei o NineSols.exe em: $($Options.Game)" "NineSols.exe was not found in: $($Options.Game)"
    }
    $roots = @(Get-SteamRoots | Select-Object -Unique)
    $found = Find-Game @(Get-SteamLibraries $roots | Select-Object -Unique)
    if ($found) { return $found }
    if ($Options.Quiet) { Stop-Setup 'Não achei o Nine Sols nas bibliotecas da Steam.' 'Nine Sols was not found in the Steam libraries.' }
    Say (T 'Não achei o Nine Sols sozinho.' 'Nine Sols was not found automatically.') 'Yellow'
    Say (T 'Se o jogo ainda não está instalado, instale pela Steam e abra este arquivo de novo.' 'If the game is not installed yet, install it from Steam and open this file again.')
    Say (T 'Se já está: na Steam, botão direito no jogo > Gerenciar > Explorar arquivos locais.' 'If it is: in Steam, right-click the game > Manage > Browse local files.')
    for ($try = 0; $try -lt 3; $try++) {
        $found = Resolve-GameFolder (Read-Answer 'Arraste o NineSols.exe para esta janela, ou cole o caminho dele, e aperte Enter' 'Drag NineSols.exe onto this window, or paste its path, and press Enter')
        if ($found) { return $found }
        Say (T 'Essa não é a pasta do jogo.' 'That is not the game folder.') 'Yellow'
    }
    Stop-Setup 'Sem a pasta do jogo não dá para continuar. Nada foi alterado.' 'Cannot continue without the game folder. Nothing was changed.'
}

function Assert-GameClosed {
    for ($try = 0; Get-Process -Name 'NineSols' -ErrorAction SilentlyContinue; $try++) {
        if ($Options.Quiet -or $try -ge 10) { Stop-Setup 'O Nine Sols está aberto. Feche o jogo e tente de novo.' 'Nine Sols is running. Close the game and try again.' }
        [void](Read-Answer 'O Nine Sols está aberto. Salve, feche o jogo e aperte Enter' 'Nine Sols is running. Save, close the game and press Enter')
    }
}

function Assert-Writable([string]$Game) {
    $probe = Join-Parts $Game ('nsds-' + [guid]::NewGuid().ToString('N') + '.tmp')
    try { [System.IO.File]::WriteAllText($probe, ''); [System.IO.File]::Delete($probe) }
    catch {
        Stop-Setup "O Windows não deixou gravar na pasta do jogo. Nada foi alterado.`nO jogo com o mod também precisa gravar nela. Na Steam, em Configurações > Armazenamento,`nescolha o disco do jogo, clique em (...) e em Reparar biblioteca. Depois abra este arquivo de novo." "Windows refused to write to the game folder. Nothing was changed.`nThe game with the mod needs to write there too. In Steam, under Settings > Storage,`nchoose the game's drive, click (...) and Repair Library. Then open this file again."
    }
}

# ------------------------------------------------------------------ baixar e conferir

# Devolve os bytes do pacote, sempre conferidos. Um arquivo igual ao lado deste script dispensa a internet.
function Get-VerifiedPackage([hashtable]$Package, [string]$Label) {
    $local = Join-Parts ([System.IO.Path]::GetDirectoryName($env:NSDS_SELF)) $Package.File
    if ([System.IO.File]::Exists($local)) {
        $bytes = [System.IO.File]::ReadAllBytes($local)
        if ((Get-Sha256 $bytes) -eq $Package.Sha256) {
            Say (T "${Label}: usando o arquivo ao lado deste instalador" "${Label}: using the file next to this installer")
            return , $bytes
        }
    }
    Say (T "${Label}: baixando" "${Label}: downloading")
    [System.Net.ServicePointManager]::SecurityProtocol = [System.Net.ServicePointManager]::SecurityProtocol -bor [System.Net.SecurityProtocolType]::Tls12
    $temp = [System.IO.Path]::GetTempFileName()
    try {
        $problem = ''
        for ($try = 1; $try -le 3; $try++) {
            try {
                Invoke-WebRequest -UseBasicParsing -Uri $Package.Url -OutFile $temp -TimeoutSec 60 -UserAgent 'NineSolsDualSense-Setup'
                $bytes = [System.IO.File]::ReadAllBytes($temp)
                if ((Get-Sha256 $bytes) -eq $Package.Sha256) { return , $bytes }
                $problem = T 'o arquivo recebido não confere com o esperado (SHA-256).' 'the received file does not match the expected one (SHA-256).'
            }
            catch { $problem = $_.Exception.Message }
            if ($try -lt 3) { Start-Sleep -Seconds 2 }
        }
        Stop-Setup "Não consegui baixar: $Label. Nada foi alterado.`nConfira a internet e abra este arquivo de novo.`nSe continuar, baixe pelo navegador: $($Package.Url)`ne deixe o arquivo, com o nome $($Package.File), na mesma pasta deste instalador.`nDetalhe: $problem" "Could not download: $Label. Nothing was changed.`nCheck your internet connection and open this file again.`nIf it keeps failing, download it in your browser: $($Package.Url)`nand leave the file, named $($Package.File), in the same folder as this installer.`nDetail: $problem"
    }
    finally { [System.IO.File]::Delete($temp) }
}

# Conteudo do ZIP em memoria: caminho relativo -> bytes. Recusa qualquer caminho que saia da pasta.
function Read-Zip([byte[]]$Bytes, [string]$Prefix) {
    Add-Type -AssemblyName System.IO.Compression
    $files = [ordered]@{}
    $stream = New-Object System.IO.MemoryStream(, $Bytes)
    $archive = New-Object System.IO.Compression.ZipArchive($stream, [System.IO.Compression.ZipArchiveMode]::Read)
    try {
        foreach ($entry in $archive.Entries) {
            $name = $entry.FullName.Replace('\', '/')
            if ($name.EndsWith('/') -or -not $name.StartsWith($Prefix, [System.StringComparison]::Ordinal)) { continue }
            $name = $name.Substring($Prefix.Length).Replace('/', '\')
            if ($name -match '(^|\\)\.\.(\\|$)' -or $name -match '^\\|:') { throw "ZIP: $name" }
            $source = $entry.Open()
            $target = New-Object System.IO.MemoryStream
            try { $source.CopyTo($target); $files[$name] = $target.ToArray() }
            finally { $source.Dispose(); $target.Dispose() }
        }
    }
    finally { $archive.Dispose(); $stream.Dispose() }
    return $files
}

# ------------------------------------------------------------------ arquivos

# So para arquivos que o instalador ja decidiu que sao dele.
function Remove-File([string]$Path) {
    if (-not [System.IO.File]::Exists($Path)) { return }
    [System.IO.File]::SetAttributes($Path, [System.IO.FileAttributes]::Normal)
    [System.IO.File]::Delete($Path)
}

function Remove-EmptyFolder([string]$Path) {
    if ([System.IO.Directory]::Exists($Path) -and [System.IO.Directory]::GetFileSystemEntries($Path).Length -eq 0) { [System.IO.Directory]::Delete($Path) }
}

# Grava ao lado, confere e so entao troca: parar no meio nunca deixa um arquivo pela metade no lugar do bom.
function Write-Checked([string]$Path, [byte[]]$Bytes) {
    $wanted = Get-Sha256 $Bytes
    $temp = $Path + $TempSuffix
    try {
        [void][System.IO.Directory]::CreateDirectory([System.IO.Path]::GetDirectoryName($Path))
        $stream = New-Object System.IO.FileStream($temp, [System.IO.FileMode]::Create, [System.IO.FileAccess]::Write)
        try { $stream.Write($Bytes, 0, $Bytes.Length); $stream.Flush($true) } finally { $stream.Dispose() }
        if ([System.IO.File]::Exists($Path)) {
            try { [System.IO.File]::Replace($temp, $Path, [System.Management.Automation.Language.NullString]::Value) }
            catch [System.IO.IOException] { [System.IO.File]::Copy($temp, $Path, $true) }   # discos que nao aceitam a troca direta
        }
        else { [System.IO.File]::Move($temp, $Path) }
    }
    catch {
        $detail = $_.Exception.GetBaseException().Message
        Stop-Setup "Não consegui gravar: $Path`nFeche programas que possam estar usando esse arquivo e abra este instalador de novo.`nDetalhe: $detail" "Could not write: $Path`nClose programs that may be using that file and open this installer again.`nDetail: $detail"
    }
    finally { try { Remove-File $temp } catch { } }
    if (-not [System.IO.File]::Exists($Path) -or (Get-FileSha256 $Path) -ne $wanted) { Stop-Blocked $Path }
}

function Stop-Blocked([string]$Path) {
    Stop-Setup "Um arquivo sumiu ou mudou logo depois de gravado: $Path`nO mais provável é o antivírus. Veja o histórico dele antes de tentar de novo.`nPara desfazer, abra este arquivo de novo e escolha Remover." "A file disappeared or changed right after it was written: $Path`nYour antivirus is the most likely cause. Check its history before trying again.`nTo undo, open this file again and choose Remove."
}

# ------------------------------------------------------------------ anotacao do que foi instalado

# Files: nome -> sha256 de tudo que o instalador ja pos ali (separados por espaco) e se havia um original.
# WasOff: os mods ja estavam desligados antes deste. OffByUs: foi por aqui que o jogador os desligou.
function Read-Record([string]$Game) {
    $record = @{ Files = @{}; WasOff = $false; OffByUs = $false; Exists = $false; Damaged = $false }
    $path = Join-Parts $Game $RecordFile
    if (-not [System.IO.File]::Exists($path)) { return $record }
    $record.Exists = $true
    $text = [System.IO.File]::ReadAllText($path)   # em uso por outro programa e erro, nao anotacao vazia
    try {
        $data = $text | ConvertFrom-Json
        $record.WasOff = [bool]$data.wasOff
        $record.OffByUs = [bool]$data.offByUs
        $record.Damaged = [bool]$data.damaged
        foreach ($item in @($data.loader)) {
            if ($item -and [string]$item.path -match $LoaderNames) { $record.Files[[string]$item.path] = @{ sha256 = [string]$item.sha256; backup = [bool]$item.backup } }
        }
    }
    catch { $record.Files = @{}; $record.Damaged = $true }
    return $record
}

function Save-Record([string]$Game, [hashtable]$Record) {
    $files = $Record.Files
    $items = @($files.Keys | Sort-Object | ForEach-Object { @{ path = $_; sha256 = $files[$_].sha256; backup = $files[$_].backup } })
    $content = @{ note = 'Arquivos do carregador postos pelo instalador; usado para remover.'; wasOff = $Record.WasOff; offByUs = $Record.OffByUs; damaged = $Record.Damaged; loader = $items }
    Write-Checked (Join-Parts $Game $RecordFile) ([System.Text.Encoding]::UTF8.GetBytes((ConvertTo-Json -InputObject $content -Depth 5)))
    $Record.Exists = $true
}

# O arquivo que esta la e um dos que este instalador pos?
function Test-Ours([hashtable]$Record, [string]$Name, [string]$Path) {
    return $Record.Files.ContainsKey($Name) -and $Record.Files[$Name].sha256.Split(' ') -contains (Get-FileSha256 $Path)
}

function Add-Ours([hashtable]$Record, [string]$Name, [string]$Sha) {
    if ($Record.Files[$Name].sha256.Split(' ') -notcontains $Sha) { $Record.Files[$Name].sha256 = ($Record.Files[$Name].sha256 + ' ' + $Sha).Trim() }
}

# ------------------------------------------------------------------ carregador de mods

function Test-LoaderPresent([string]$Game) {
    foreach ($name in @('winhttp.dll', $LoaderSwitch, 'BepInEx\core\BepInEx.dll', 'BepInEx\core\BepInEx.Preloader.dll')) {
        if (-not [System.IO.File]::Exists((Join-Parts $Game $name))) { return $false }
    }
    return $true
}

function Test-DllReadable([string]$Path) {
    return [System.IO.File]::Exists($Path) -and -not [string]::IsNullOrEmpty([System.Diagnostics.FileVersionInfo]::GetVersionInfo($Path).FileVersion)
}

# Inteiro e capaz de carregar, nao so presente: antivirus e interrupcoes deixam pedacos.
function Test-LoaderComplete([string]$Game, [hashtable]$Record) {
    if (-not (Test-LoaderPresent $Game)) { return $false }
    foreach ($name in $LoaderCore) { if (-not (Test-DllReadable (Join-Parts $Game "BepInEx\core\$name.dll"))) { return $false } }
    $proxy = [System.Text.Encoding]::GetEncoding(28591).GetString([System.IO.File]::ReadAllBytes((Join-Parts $Game 'winhttp.dll')))
    if ($proxy -notmatch 'd\x00?o\x00?o\x00?r\x00?s\x00?t\x00?o\x00?p') { return $false }   # de outro programa
    foreach ($name in $Record.Files.Keys) { if (-not [System.IO.File]::Exists((Join-Parts $Game $name))) { return $false } }
    return $true
}

function Assert-LoaderCompatible([string]$Game) {
    $dll = Join-Parts $Game 'BepInEx\core\BepInEx.dll'
    $other = [System.IO.File]::Exists((Join-Parts $Game 'BepInEx\core\BepInEx.Core.dll'))
    if (-not $other -and (Test-DllReadable $dll)) {
        $info = [System.Diagnostics.FileVersionInfo]::GetVersionInfo($dll)
        $other = $info.FileMajorPart -ne 5 -or $info.FileMinorPart -lt 4
    }
    if ($other) {
        Stop-Setup 'Há uma versão do BepInEx nesta pasta que não serve para este mod (ele precisa da 5.4). Nada foi alterado.' 'This folder has a BepInEx version this mod cannot use (it needs 5.4). Nothing was changed.'
    }
}

function Install-Loader([string]$Game, $Files, [hashtable]$Record) {
    $pending = @()
    foreach ($name in $Files.Keys) {
        $path = Join-Parts $Game $name
        $copy = $path + $BackupSuffix
        $bytes = $Files[$name]
        $exists = [System.IO.File]::Exists($path)
        $known = $Record.Files.ContainsKey($name)
        if ($name -eq $LoaderSettings) {
            if ($exists) { continue }   # ajustes de quem ja usava
            # O pacote abre uma janela preta de console junto com o jogo; aqui ela fica desligada.
            $text = [System.Text.Encoding]::UTF8.GetString($bytes)
            $text = [regex]::Replace($text, '(?s)(\[Logging\.Console\].*?\nEnabled = )true', '${1}false')
            $bytes = [System.Text.Encoding]::UTF8.GetBytes($text)
        }
        $sha = Get-Sha256 $bytes
        $keep = $false
        $backup = $exists -and [System.IO.File]::Exists($copy)   # sobra de uma instalacao anterior: volta ao remover
        if ($known) { $backup = $Record.Files[$name].backup }
        if ($exists) {
            $now = Get-FileSha256 $path
            if ($now -eq $sha -and ($known -or -not $backup)) { continue }
            if ($now -ne $sha -and -not (Test-Ours $Record $name $path)) {
                if ($known -and $name -eq $LoaderSwitch -and -not $backup -and (New-Object System.IO.FileInfo($path)).Length -gt 0) { continue }   # editado pelo jogador
                $keep = $true
                if (-not $known) { $backup = $true }
                # Outro programa pos o dele depois de nos: tambem volta ao remover.
                if ($name -eq 'winhttp.dll' -and -not [System.IO.File]::Exists($copy) -and -not (Test-Damaged $name $path)) { $backup = $true }
            }
        }
        # Vai para o nome principal quando e o que deve voltar e esse nome esta livre.
        $main = -not $known -or ($keep -and $backup -and -not [System.IO.File]::Exists($copy) -and (New-Object System.IO.FileInfo($path)).Length -gt 0)
        $pending += , @{ path = $path; copy = $copy; bytes = $bytes; keep = $keep; main = $main }
        if ($known) { Add-Ours $Record $name $sha; $Record.Files[$name].backup = $backup }
        else { $Record.Files[$name] = @{ sha256 = $sha; backup = $backup } }
    }
    # Primeiro as copias de seguranca e a anotacao, so depois os arquivos: parar no meio nao perde nada.
    foreach ($item in $pending) { if ($item.keep) { Backup-File $item.path $item.copy $item.main } }
    Save-Record $Game $Record
    foreach ($item in $pending) { Write-Checked $item.path $item.bytes }
}

# O original de antes do mod fica em ".antes-do-mod" e volta ao remover. Outro conteudo nunca o substitui em silencio.
function Backup-File([string]$Path, [string]$Copy, [bool]$Main) {
    if (-not $Main -and (New-Object System.IO.FileInfo($Path)).Length -eq 0) { return }
    if ([System.IO.File]::Exists($Copy) -and (Get-FileSha256 $Copy) -eq (Get-FileSha256 $Path)) { return }
    $other = $Copy + '-' + [guid]::NewGuid().ToString('N').Substring(0, 8)
    if (-not $Main) { [System.IO.File]::Copy($Path, $other) }
    else {
        if ([System.IO.File]::Exists($Copy)) { [System.IO.File]::Move($Copy, $other) }
        [System.IO.File]::Copy($Path, $Copy)
        $other = $Copy
    }
    Say (T "Guardei uma cópia do que estava em $Path`nem $other" "A copy of what was in $Path`nwas kept in $other")
}

# ------------------------------------------------------------------ ligar e desligar os mods

$OffPattern = '(?im)^([ \t]*enabled[ \t]*=[ \t]*)false'
$OnPattern = '(?im)^([ \t]*enabled[ \t]*=[ \t]*)true'

# Codificacao de um byte por letra (ou UTF-16, se for o caso): acentos do arquivo voltam iguais ao gravar.
function Read-LoaderSwitch([string]$Game) {
    $path = Join-Parts $Game $LoaderSwitch
    if (-not [System.IO.File]::Exists($path)) { return $null }
    $bytes = [System.IO.File]::ReadAllBytes($path)
    $encoding = [System.Text.Encoding]::GetEncoding(28591)
    if ($bytes.Length -ge 2 -and $bytes[0] -eq 0xFF -and $bytes[1] -eq 0xFE) { $encoding = [System.Text.Encoding]::Unicode }
    return @{ Path = $path; Encoding = $encoding; Text = $encoding.GetString($bytes) }
}

function Test-LoaderOff([string]$Game) {
    $ini = Read-LoaderSwitch $Game
    return $null -ne $ini -and $ini.Text -match $OffPattern
}

# Muda so a linha "enabled" do carregador; vale para todos os mods desta pasta. Devolve se mudou algo.
function Set-Loader([string]$Game, [bool]$On, [hashtable]$Record) {
    $ini = Read-LoaderSwitch $Game
    if ($null -eq $ini) { return $false }
    $text = if ($On) { [regex]::Replace($ini.Text, $OffPattern, '${1}true') } else { [regex]::Replace($ini.Text, $OnPattern, '${1}false') }
    if ($text -ceq $ini.Text) { return $false }
    $bytes = $ini.Encoding.GetBytes($text)
    if (Test-Ours $Record $LoaderSwitch $ini.Path) {
        Add-Ours $Record $LoaderSwitch (Get-Sha256 $bytes)
        Save-Record $Game $Record
    }
    $attributes = [System.IO.File]::GetAttributes($ini.Path)
    [System.IO.File]::SetAttributes($ini.Path, [System.IO.FileAttributes]::Normal)
    try { Write-Checked $ini.Path $bytes } finally { [System.IO.File]::SetAttributes($ini.Path, $attributes) }
    return $true
}

function Switch-Mods([string]$Game, [bool]$On) {
    if (-not (Test-LoaderPresent $Game)) {
        Stop-Setup 'Não há carregador de mods nesta pasta: pela Steam, o jogo já abre sem mods.' 'There is no mod loader in this folder: from Steam, the game already starts without mods.'
    }
    $record = Read-Record $Game
    $offByUs = -not $On -and ($record.OffByUs -or (@(Get-ModCopies $Game).Count -gt 0 -and -not (Test-LoaderOff $Game)))
    if ($offByUs -ne $record.OffByUs) { $record.OffByUs = $offByUs; Save-Record $Game $record }
    [void](Set-Loader $Game $On $record)
    if ((Test-LoaderOff $Game) -eq $On) { throw $LoaderSwitch }
    Write-Host ''
    if ($On) { Say (T 'Mods ligados. Abra o Nine Sols pela Steam, como sempre.' 'Mods are on. Start Nine Sols from Steam, as usual.') 'Green' }
    else {
        Say (T 'Mods desligados: pela Steam, o jogo abre sem nenhum mod.' 'Mods are off: from Steam, the game starts without any mod.') 'Green'
        Say (T 'Nada foi apagado. Para ligar de novo, abra este mesmo arquivo.' 'Nothing was deleted. To turn them on again, open this same file.')
    }
}

# ------------------------------------------------------------------ instalar

function Get-ModCopies([string]$Game) {
    $plugins = Join-Parts $Game 'BepInEx\plugins'
    if ([System.IO.Directory]::Exists($plugins)) { [System.IO.Directory]::GetFiles($plugins, 'NineSolsDualSense.dll', [System.IO.SearchOption]::AllDirectories) }
}

function Install-Everything([string]$Game) {
    Assert-LoaderCompatible $Game
    $record = Read-Record $Game
    $complete = Test-LoaderComplete $Game $record
    # Tudo e baixado e conferido antes de a pasta do jogo mudar.
    $modPackage = Read-Zip (Get-VerifiedPackage $Mod "Nine Sols DualSense $($Mod.Version)") ''
    foreach ($name in $ModFileNames) { if (-not $modPackage.Contains($name)) { throw "ZIP: $name" } }
    if (-not $complete) { $loaderPackage = Read-Zip (Get-VerifiedPackage $Loader "BepInExPack $($Loader.Version)") 'BepInExPack/' }
    Assert-GameClosed

    # Quem mantinha os mods desligados (no ajuste ou tirando o winhttp.dll) volta a te-los desligados ao remover este.
    if (@(Get-ModCopies $Game).Count -eq 0 -and -not $record.WasOff) {
        $idle = -not $record.Exists -and -not (Test-LoaderPresent $Game) -and @(Get-OtherMods $Game).Count -gt 0
        if ($idle -or ((Test-LoaderOff $Game) -and -not $record.OffByUs)) { $record.WasOff = $true; Save-Record $Game $record }
    }
    $repair = -not $complete -and $record.Files.Count -gt 0
    if (-not $complete) { Install-Loader $Game $loaderPackage $record }
    $turnedOn = Set-Loader $Game $true $record
    if ($record.OffByUs) { $record.OffByUs = $false; Save-Record $Game $record }
    if ($repair) { Say (T 'Carregador de mods: estava incompleto e foi consertado' 'Mod loader: it was incomplete and is now repaired') }
    elseif (-not $complete) { Say (T 'Carregador de mods: instalado' 'Mod loader: installed') }
    elseif ($turnedOn) { Say (T 'Carregador de mods: já existe, estava desligado e foi ligado' 'Mod loader: already there, it was off and is now on') }
    else { Say (T 'Carregador de mods: já existe, mantido como está' 'Mod loader: already there, left as it is') }

    $target = Join-Parts $Game $ModFolder
    foreach ($name in $ModFileNames) { Write-Checked (Join-Parts $target $name) $modPackage[$name] }
    # O antivirus costuma agir alguns instantes depois de o arquivo aparecer.
    if (-not $Options.Quiet) { Start-Sleep -Seconds 2 }
    foreach ($name in $ModFileNames) {
        $path = Join-Parts $target $name
        if (-not [System.IO.File]::Exists($path) -or (Get-FileSha256 $path) -ne (Get-Sha256 $modPackage[$name])) { Stop-Blocked $path }
    }
    if (-not (Test-LoaderComplete $Game $record)) { Stop-Blocked (Join-Parts $Game 'BepInEx\core') }
    Say (T 'Mod: instalado' 'Mod: installed')
    $own = Join-Parts $target 'NineSolsDualSense.dll'
    foreach ($other in @(Get-ModCopies $Game | Where-Object { $_ -ne $own })) {
        Say (T "Há outra cópia do mod, que pode ser usada no lugar desta. Apague: $other" "There is another copy of the mod, which may be used instead. Delete: $other") 'Yellow'
    }

    Write-Host ''
    Say (T 'Pronto! Abra o Nine Sols pela Steam, como sempre.' 'Done! Start Nine Sols from Steam, as usual.') 'Green'
    Say (T 'No jogo, F7 abre os ajustes e o teste de cada efeito.' 'In game, F7 opens the settings and the test of each effect.')
    Write-Host ''
    Say (T "A luz e os gatilhos precisam da Entrada Steam (Steam Input). Confira na Steam:`nbotão direito no jogo > Propriedades > Controle > Ativar a Entrada Steam." "The lightbar and the triggers need Steam Input. Check it in Steam:`nright-click the game > Properties > Controller > Enable Steam Input.")
    Write-Host ''
    Say (T 'Quer jogar sem os mods, ou remover tudo? Abra este mesmo arquivo de novo e escolha.' 'Want to play without mods, or remove everything? Open this same file again and choose.')
}

# ------------------------------------------------------------------ remover

function Get-OtherMods([string]$Game) {
    $own = (Join-Parts $Game $ModFolder) + '\'
    foreach ($name in @('plugins', 'patchers', 'monomod')) {
        $path = Join-Parts (Join-Parts $Game 'BepInEx') $name
        if ([System.IO.Directory]::Exists($path)) {
            [System.IO.Directory]::GetFiles($path, '*.dll', [System.IO.SearchOption]::AllDirectories) | Where-Object { -not $_.StartsWith($own, [System.StringComparison]::OrdinalIgnoreCase) }
        }
    }
}

# Danificado a ponto de impedir o jogo ou uma nova instalacao; so usado em nomes que o instalador pos.
function Test-Damaged([string]$Name, [string]$Path) {
    if ($Name -like 'BepInEx\core\*.dll') { return -not (Test-DllReadable $Path) }
    if ($Name -ne 'winhttp.dll') { return $false }
    $bytes = [System.IO.File]::ReadAllBytes($Path)
    return $bytes.Length -lt 2 -or $bytes[0] -ne 0x4D -or $bytes[1] -ne 0x5A
}

function Remove-Loader([string]$Game, [hashtable]$Record) {
    foreach ($name in @($Record.Files.Keys)) {
        $path = Join-Parts $Game $name
        $copy = $path + $BackupSuffix
        if ([System.IO.File]::Exists($path)) {
            if ($Record.Files[$name].backup -and -not [System.IO.File]::Exists($copy)) {
                # O original ja voltou numa remocao que parou no meio: so sai o que for comprovadamente nosso.
                $delete = $name -ne $LoaderSwitch -and (Test-Ours $Record $name $path)
            }
            elseif ($Record.Files[$name].backup -and (Get-FileSha256 $copy) -eq (Get-FileSha256 $path)) { $delete = $false }   # nunca foi trocado
            else {
                # Os dois arquivos de ajustes do carregador saem mesmo editados.
                $delete = $name -eq $LoaderSettings -or $name -eq $LoaderSwitch -or (Test-Ours $Record $name $path) -or (Test-Damaged $name $path)
            }
            if ($delete) { Remove-File $path }
        }
        if ($Record.Files[$name].backup -and [System.IO.File]::Exists($copy)) {
            if (-not [System.IO.File]::Exists($path)) { [System.IO.File]::Move($copy, $path) }
            elseif ((Get-FileSha256 $copy) -eq (Get-FileSha256 $path)) {
                [System.IO.File]::SetAttributes($copy, [System.IO.FileAttributes]::Normal)
                [System.IO.File]::Delete($copy)
            }
            else { Say (T "Outro programa trocou $path; deixei como está.`nA cópia anterior continua em $copy" "Another program replaced $path; it was left as it is.`nThe previous copy is still in $copy") 'Yellow' }
        }
    }
    $root = Join-Parts $Game 'BepInEx'
    if (-not [System.IO.Directory]::Exists($root)) { return }
    foreach ($file in [System.IO.Directory]::GetFiles($root, 'LogOutput.log*')) { [System.IO.File]::Delete($file) }
    $cache = Join-Parts $root 'cache'
    if ([System.IO.Directory]::Exists($cache)) { foreach ($file in [System.IO.Directory]::GetFiles($cache, '*.dat')) { [System.IO.File]::Delete($file) } }
}

function Remove-Everything([string]$Game) {
    $record = Read-Record $Game
    if (-not $record.Exists -and @(Get-ModCopies $Game).Count -eq 0 -and -not [System.IO.Directory]::Exists((Join-Parts $Game $ModFolder))) {
        Say (T 'O mod não está instalado nesta pasta. Nada foi alterado.' 'The mod is not installed in this folder. Nothing was changed.')
        return
    }
    $others = @(Get-OtherMods $Game).Count -gt 0
    # O interruptor volta a ser o de antes do mod: quem desligou por aqui nao fica com os outros mods desligados.
    $wasOff = $record.WasOff
    $switched = Set-Loader $Game (-not $wasOff) $record

    $target = Join-Parts $Game $ModFolder
    $had = [System.IO.Directory]::Exists($target)
    foreach ($name in $ModFileNames) { Remove-File (Join-Parts $target $name); Remove-File ((Join-Parts $target $name) + $TempSuffix) }
    foreach ($name in @($record.Files.Keys) + $RecordFile) { Remove-File ((Join-Parts $Game $name) + $TempSuffix) }
    Remove-EmptyFolder $target
    if ($had) { Say (T 'Mod: removido' 'Mod: removed') }

    $data = Join-Parts $Game $DataFolder
    if (Confirm-Yes 'Apagar também os seus ajustes e os registros locais do mod?' 'Also delete your settings and the local logs of the mod?') {
        Remove-File (Join-Parts $Game $SettingsFile)
        if ([System.IO.Directory]::Exists($data)) { foreach ($file in [System.IO.Directory]::GetFiles($data, 'haptics-*.jsonl')) { [System.IO.File]::Delete($file) } }
    }

    if ($record.Damaged) {
        Say (T "Carregador de mods: mantido. A anotação deste instalador está danificada e não diz o que ele pôs.`nPara tirar à mão: $Site" "Mod loader: kept. This installer's record is damaged and does not say what it put there.`nTo remove it by hand: $Site") 'Yellow'
    }
    elseif ($record.Files.Count -eq 0) {
        if ([System.IO.Directory]::Exists((Join-Parts $Game 'BepInEx\core'))) {
            Say (T 'Carregador de mods: mantido (não foi este instalador que o pôs)' 'Mod loader: kept (this installer did not put it there)')
        }
        Remove-File (Join-Parts $Game $RecordFile)
    }
    elseif ($others) {
        Say (T 'Carregador de mods: mantido, porque há outros mods instalados' 'Mod loader: kept, because other mods are installed')
        foreach ($name in @($record.Files.Keys)) {
            $copy = (Join-Parts $Game $name) + $BackupSuffix
            if ($record.Files[$name].backup -and [System.IO.File]::Exists($copy)) { Say (T "O arquivo que havia antes continua em $copy" "The file that was there before is still in $copy") }
        }
        if ($record.WasOff) { $record.WasOff = $false; Save-Record $Game $record }
    }
    else {
        Remove-Loader $Game $record
        Remove-File (Join-Parts $Game $RecordFile)   # por ultimo: se algo falhar antes, da para continuar depois
        Say (T 'Carregador de mods: removido' 'Mod loader: removed')
    }
    if ($others -and $switched) {
        if ($wasOff) { Say (T 'Os outros mods desta pasta voltaram a ficar desligados, como antes.' 'The other mods in this folder are off again, as before.') }
        else { Say (T 'Os outros mods desta pasta foram ligados de novo.' 'The other mods in this folder are on again.') }
    }
    if (-not [System.IO.File]::Exists((Join-Parts $Game $RecordFile))) {
        $root = Join-Parts $Game 'BepInEx'
        Remove-EmptyFolder $data
        if (-not [System.IO.File]::Exists((Join-Parts $root 'core\BepInEx.dll'))) {
            foreach ($name in @('cache', 'core', 'plugins', 'patchers', 'config')) { Remove-EmptyFolder (Join-Parts $root $name) }
            Remove-EmptyFolder $root
        }
    }

    Write-Host ''
    $left = @(Get-ModCopies $Game)
    if ($left.Count -eq 0) { Say (T 'Pronto. O jogo volta a abrir sem o mod.' 'Done. The game starts without the mod again.') 'Green' }
    foreach ($other in $left) { Say (T "O mod ainda está em $other`nApague esse arquivo para terminar." "The mod is still in $other`nDelete that file to finish.") 'Yellow' }
    if ([System.IO.File]::Exists((Join-Parts $Game $SettingsFile))) {
        Say (T "Seus ajustes ficaram guardados em $SettingsFile" "Your settings were kept in $SettingsFile")
    }
}

# ------------------------------------------------------------------ principal

function Get-InstalledVersion([string]$Game) {
    try {
        $text = [System.IO.File]::ReadAllText((Join-Parts (Join-Parts $Game $ModFolder) 'manifest.json'))
        return [version][regex]::Match($text, '"version_number"\s*:\s*"(\d+\.\d+\.\d+)"').Groups[1].Value
    }
    catch { return $null }
}

function Select-Action([string]$Game) {
    $installed = @(Get-ModCopies $Game).Count -gt 0
    $record = Read-Record $Game
    if (-not $installed -and $record.Files.Count -eq 0 -and -not $record.Damaged -and -not [System.IO.Directory]::Exists((Join-Parts $Game $ModFolder))) { return 'install' }

    $version = Get-InstalledVersion $Game
    $off = Test-LoaderOff $Game
    Write-Host ''
    if (-not $installed -and -not [System.IO.Directory]::Exists((Join-Parts $Game $ModFolder)) -and @(Get-OtherMods $Game).Count -gt 0) {
        Say (T 'O mod não está instalado. O carregador de mods continua aqui por causa dos outros mods.' 'The mod is not installed. The mod loader is still here because of the other mods.')
    }
    elseif (-not $installed) { Say (T 'O mod não está completo nesta pasta, mas há partes instaladas.' 'The mod is not complete in this folder, but parts of it are installed.') }
    elseif ($version) { Say (T "O mod já está instalado (versão $version)." "The mod is already installed (version $version).") }
    else { Say (T 'O mod já está instalado.' 'The mod is already installed.') }
    if ($version -and $version -gt [version]$Mod.Version) {
        Say (T "Ela é mais nova que a deste arquivo ($($Mod.Version)): a opção 1 volta para a antiga." "It is newer than the one in this file ($($Mod.Version)): option 1 goes back to the old one.") 'Yellow'
    }
    Say (T 'O que você quer fazer?' 'What do you want to do?')
    Say (T "[1] Instalar a versão $($Mod.Version) (mantém os seus ajustes)" "[1] Install version $($Mod.Version) (keeps your settings)")
    if ($off) { Say (T '[2] Ligar os mods de novo (agora estão desligados)' '[2] Turn the mods on again (they are off now)') }
    else { Say (T '[2] Desligar os mods, para o jogo abrir sem eles (não apaga nada)' '[2] Turn the mods off, so the game starts without them (deletes nothing)') }
    Say (T '[3] Remover e deixar o jogo como era' '[3] Remove and leave the game as it was')
    Say (T '[4] Sair' '[4] Quit')
    Say (T "Versões novas: $Site/releases/latest" "New versions: $Site/releases/latest")
    $answer = Read-Answer 'Número e Enter' 'Number and Enter'
    Write-Host ''
    switch ($answer) {
        '1' { return 'install' }
        '2' { if ($off) { return 'on' } else { return 'off' } }
        '3' { return 'remove' }
        default { return 'quit' }
    }
}

function Invoke-Setup {
    Write-Host ''
    Write-Host "  Nine Sols DualSense $($Mod.Version)" -ForegroundColor Cyan
    Write-Host ''
    foreach ($argument in @($env:NSDS_ARG1, $env:NSDS_ARG2, $env:NSDS_ARG3)) {
        if ([string]::IsNullOrEmpty($argument)) { continue }
        switch -Regex ($argument) {
            '^[/-]+(instalar|install)$' { $Options.Action = 'install'; break }
            '^[/-]+(remover|remove)$' { $Options.Action = 'remove'; break }
            '^[/-]+(desligar|off)$' { $Options.Action = 'off'; break }
            '^[/-]+(ligar|on)$' { $Options.Action = 'on'; break }
            '^[/-]+(silencioso|quiet)$' { $Options.Quiet = $true; break }
            '^[/-]' { Stop-Setup "Opção desconhecida: $argument" "Unknown option: $argument" }
            default { $Options.Game = $argument }
        }
    }

    $game = Get-GameFolder
    Say ((T 'Jogo: ' 'Game: ') + $game)
    if ($Options.Action -eq '') { $Options.Action = if ($Options.Quiet) { 'install' } else { Select-Action $game } }
    if ($Options.Action -eq 'quit') { Say (T 'Nada foi alterado.' 'Nothing was changed.'); return }
    Assert-GameClosed
    Assert-Writable $game
    switch ($Options.Action) {
        'remove' { Remove-Everything $game }
        'off' { Switch-Mods $game $false }
        'on' { Switch-Mods $game $true }
        default { Install-Everything $game }
    }
}

$code = 0
try { Invoke-Setup }
catch {
    $code = 73   # erro ja explicado na tela; qualquer outro codigo quer dizer que este texto nem rodou
    Write-Host ''
    if ($_.Exception.Data.Contains('NsdsKnown')) { Say $_.Exception.Message 'Yellow' }
    else {
        Say (T 'Algo inesperado aconteceu:' 'Something unexpected happened:') 'Red'
        Say $_.Exception.Message 'Red'
        Say (T 'Feche o jogo e outros programas que usem a pasta dele e abra este arquivo de novo.' 'Close the game and other programs using its folder, then open this file again.')
        Say (T "Se continuar, copie esta mensagem em: $Site/issues" "If it keeps happening, copy this message to: $Site/issues")
    }
}
if (-not $Options.Quiet) {
    Write-Host ''
    [void](Read-Answer 'Aperte Enter para fechar' 'Press Enter to close')
}
exit $code
