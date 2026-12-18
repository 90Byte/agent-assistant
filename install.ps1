# Agent Assistant installer for agents that run natively on Windows (PowerShell / cmd), without WSL.
#
#   irm https://raw.githubusercontent.com/90Byte/agent-assistant/main/install.ps1 | iex
#   & ([scriptblock]::Create((irm https://raw.githubusercontent.com/90Byte/agent-assistant/main/install.ps1))) -Uninstall
#
# Run from a repository checkout with a build in dist\win, it installs that build; otherwise it downloads
# the latest release (or -Version v0.1.0). Installs the app and the assistant-notify CLI to
# %LOCALAPPDATA%\Programs\AgentAssistant, adds that folder to your user PATH, copies the skill for
# Claude Code and Codex, and registers their hooks. Safe to run repeatedly.
param(
    [switch]$Uninstall,
    [switch]$NoStop,
    [string]$Version = $env:AGENT_ASSISTANT_VERSION,
    [string]$InstallDir = (Join-Path $env:LOCALAPPDATA 'Programs\AgentAssistant'),
    [switch]$NoPath
)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'   # Invoke-WebRequest is very slow with the progress bar
[Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12

$Repo = '90Byte/agent-assistant'
$Cli = Join-Path $InstallDir 'assistant-notify.exe'
$UserHome = if ($env:AGENT_ASSISTANT_HOME) { $env:AGENT_ASSISTANT_HOME } else { $env:USERPROFILE }
$SkillDirs = @((Join-Path $UserHome '.claude\skills'), (Join-Path $UserHome '.codex\skills'))

function Set-UserPath([bool]$add) {
    if ($NoPath) { return }
    $current = [Environment]::GetEnvironmentVariable('Path', 'User')
    if ($null -eq $current) { $current = '' }
    $parts = @($current -split ';' | Where-Object { $_ -and ($_.TrimEnd('\') -ne $InstallDir.TrimEnd('\')) })
    if ($add) { $parts += $InstallDir }
    $new = $parts -join ';'
    if ($new -ne $current) {
        [Environment]::SetEnvironmentVariable('Path', $new, 'User')
        if ($add) { Write-Host "OK  Added to your PATH: $InstallDir (open a new terminal to use it)" }
        else { Write-Host "OK  Removed from your PATH: $InstallDir" }
    }
}

function Stop-App {
    Get-Process AgentAssistant -ErrorAction SilentlyContinue | Stop-Process -Force
    Start-Sleep -Milliseconds 500
}

if ($Uninstall) {
    if (Test-Path $Cli) { & $Cli --uninstall-hooks }
    Stop-App
    foreach ($d in $SkillDirs) {
        $s = Join-Path $d 'assistant-notify'
        if (Test-Path $s) { Remove-Item $s -Recurse -Force; Write-Host "OK  Skill removed: $s" }
    }
    Set-UserPath $false
    Remove-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name 'AgentAssistant' -ErrorAction SilentlyContinue
    if (Test-Path $InstallDir) { Remove-Item $InstallDir -Recurse -Force; Write-Host "OK  Removed $InstallDir" }
    Write-Host 'Your settings are kept in %APPDATA%\AgentAssistant; delete it to remove them too.'
    return
}

# Where the files come from: a local build, or the release
$tmp = $null
$local = if ($PSScriptRoot) { Join-Path $PSScriptRoot 'dist\win' } else { $null }
if ($local -and (Test-Path (Join-Path $local 'AgentAssistant.exe')) -and (Test-Path (Join-Path $local 'assistant-notify.exe'))) {
    Write-Host "Installing the local build from $local"
    $src = $local
    $skills = Join-Path $PSScriptRoot 'skills'
} else {
    $asset = 'agent-assistant-windows-x64.zip'
    $url = if ($Version) { "https://github.com/$Repo/releases/download/$Version/$asset" } else { "https://github.com/$Repo/releases/latest/download/$asset" }
    $tmp = Join-Path ([IO.Path]::GetTempPath()) ("agent-assistant-" + [Guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Force $tmp | Out-Null
    Write-Host "Downloading $asset"
    Invoke-WebRequest -UseBasicParsing -Uri $url -OutFile (Join-Path $tmp $asset)
    Expand-Archive -Path (Join-Path $tmp $asset) -DestinationPath $tmp -Force
    $src = $tmp
    $skills = Join-Path $tmp 'skills'
}

try {
    Stop-App
    New-Item -ItemType Directory -Force $InstallDir | Out-Null
    Copy-Item (Join-Path $src 'AgentAssistant.exe'), (Join-Path $src 'assistant-notify.exe') $InstallDir -Force
    Write-Host "OK  App and CLI: $InstallDir"

    foreach ($d in $SkillDirs) {
        $s = Join-Path $d 'assistant-notify'
        if (Test-Path $s) { Remove-Item $s -Recurse -Force }
        New-Item -ItemType Directory -Force $s | Out-Null
        Copy-Item (Join-Path $skills 'assistant-notify\*') $s -Recurse -Force
        Write-Host "OK  Skill: $s"
    }
} finally {
    if ($tmp) { Remove-Item $tmp -Recurse -Force -ErrorAction SilentlyContinue }
}

# Forward slashes work in every shell an agent may use for hooks (Git Bash, PowerShell).
$hookArgs = @('--install-hooks', '--command', ($Cli -replace '\\', '/'))
if ($NoStop) { $hookArgs += '--no-stop' }
& $Cli @hookArgs
if ($LASTEXITCODE -ne 0) { throw 'registering the hooks failed' }

Set-UserPath $true
Start-Process (Join-Path $InstallDir 'AgentAssistant.exe')
Write-Host ''
Write-Host "Done. Try: assistant-notify -t 'Hello' 'This is a test from Agent Assistant'"
Write-Host 'Codex asks you to trust new hooks once: run codex and approve them when it says "hooks need review".'
