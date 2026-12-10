# Installs support-tool for the current Windows user, so "support-tool" works
# in any new PowerShell or Command Prompt window. No administrator rights.
#
#   - copies support-tool.exe to %LOCALAPPDATA%\Programs\SupportTool
#   - adds that folder to the user's PATH (once)
#   - adds a "Support Tool" shortcut to the desktop and Start menu, which
#     opens the menu: make a sign-in code, install / show / remove a key,
#     change the passphrase (and create technician keys, with the master key)
#   - if a .fstkey file sits next to this script, installs it as the key
#
# Run it by double-clicking Install.cmd, or:
#   powershell -ExecutionPolicy Bypass -File install.ps1 [-Uninstall]

param([switch]$Uninstall)

$ErrorActionPreference = 'Stop'
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$dest = Join-Path $env:LOCALAPPDATA 'Programs\SupportTool'
$exe  = Join-Path $dest 'support-tool.exe'
$shortcutName = 'Support Tool.lnk'
$shortcuts = @(
    (Join-Path ([Environment]::GetFolderPath('Desktop')) $shortcutName),
    (Join-Path ([Environment]::GetFolderPath('Programs')) $shortcutName)
)

function Get-UserPath { [Environment]::GetEnvironmentVariable('Path', 'User') }

function Set-UserPath([string]$value) {
    [Environment]::SetEnvironmentVariable('Path', $value, 'User')
}

function Get-PathParts([string]$path) {
    if (-not $path) { return @() }
    $path.Split(';') | Where-Object { $_ -ne '' }
}

function Test-SameFolder([string]$a, [string]$b) {
    $a.TrimEnd('\') -ieq $b.TrimEnd('\')
}

if ($Uninstall) {
    $parts = Get-PathParts (Get-UserPath) | Where-Object { -not (Test-SameFolder $_ $dest) }
    Set-UserPath ($parts -join ';')
    foreach ($lnk in $shortcuts) { if (Test-Path $lnk) { Remove-Item $lnk -Force } }
    # Uninstall.cmd runs from $dest, so the folder goes a moment after it exits.
    Get-ChildItem $dest -Exclude 'Uninstall.cmd' -ErrorAction SilentlyContinue | Remove-Item -Recurse -Force
    Start-Process cmd.exe -ArgumentList "/c timeout /t 3 >nul & rmdir /s /q `"$dest`"" -WindowStyle Hidden
    Write-Host "support-tool removed. Your key in $env:USERPROFILE\.support-tool was left in place."
    return
}

$src = Join-Path $here 'support-tool.exe'
if (-not (Test-Path $src)) {
    throw "support-tool.exe is not next to this installer ($here). Unzip the whole download first."
}

# 1. Copy the program.
New-Item -ItemType Directory -Force -Path $dest | Out-Null
Copy-Item $src $exe -Force
foreach ($f in 'install.ps1', 'Uninstall.cmd') {
    $p = Join-Path $here $f
    if (Test-Path $p) { Copy-Item $p (Join-Path $dest $f) -Force }
}
$readme = Join-Path $here 'README.md'
if (Test-Path $readme) { Copy-Item $readme $dest -Force }
Write-Host "Installed support-tool to $dest"

# 2. Put it on the user's PATH, once.
$userPath = Get-UserPath
if (-not (Get-PathParts $userPath | Where-Object { Test-SameFolder $_ $dest })) {
    Set-UserPath ((@(Get-PathParts $userPath) + $dest) -join ';')
    Write-Host "Added $dest to your PATH."
} else {
    Write-Host "$dest is already on your PATH."
}
$env:Path = "$env:Path;$dest"

# 3. Shortcuts: support-tool with no command opens its menu.
$shell = New-Object -ComObject WScript.Shell
foreach ($lnk in $shortcuts) {
    $sc = $shell.CreateShortcut($lnk)
    $sc.TargetPath = $exe
    $sc.WorkingDirectory = [Environment]::GetFolderPath('Desktop')
    $sc.IconLocation = "$exe,0"
    $sc.Description = 'Foundation support sign-in codes and keys'
    $sc.Save()
}
Write-Host "Added the 'Support Tool' shortcut to your desktop and Start menu."

# 4. Install a key that came along with it.
$keys = @(Get-ChildItem -Path $here -Filter '*.fstkey' -File -ErrorAction SilentlyContinue)
if ($keys.Count -eq 1) {
    & $exe install $keys[0].FullName
    if ($LASTEXITCODE -eq 0) {
        Remove-Item $keys[0].FullName -Force
        Write-Host "Removed the copy at $($keys[0].FullName)."
    }
} elseif ($keys.Count -gt 1) {
    Write-Host "Found several .fstkey files next to the installer; install yours with: support-tool install <file.fstkey>"
}

Write-Host ''
Write-Host 'Done. Double-click "Support Tool" on your desktop, or open a NEW'
Write-Host 'PowerShell or Command Prompt window and type: support-tool'
