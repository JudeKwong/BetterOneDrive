# Registers the optional BetterOneDrive Explorer icon overlay handlers (per-machine, requires elevation).
# Explorer must be restarted (or Windows signed out / in) before the overlays appear.
# This script is opt-in: the installer / release package never runs it automatically.
param(
    [string]$ComHostPath
)

$ErrorActionPreference = 'Stop'
$principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw '请以管理员身份运行本脚本（需要写入 HKLM 的 ShellIconOverlayIdentifiers）。'
}

$projectRoot = Split-Path -Parent $PSScriptRoot
if ([string]::IsNullOrWhiteSpace($ComHostPath)) {
    $ComHostPath = Join-Path $projectRoot 'src\BetterOneDrive.ShellOverlay\bin\Release\net8.0-windows\BetterOneDrive.ShellOverlay.comhost.dll'
}
$ComHostPath = [System.IO.Path]::GetFullPath($ComHostPath)
if (-not (Test-Path -LiteralPath $ComHostPath)) {
    throw "找不到 COM 宿主：$ComHostPath。请先执行 dotnet build src\BetterOneDrive.ShellOverlay\BetterOneDrive.ShellOverlay.csproj -c Release。"
}

$handlers = @(
    @{ Name = 'Synced';   Guid = '7C3D1A21-5B4E-4F0A-9D11-2B6E8A9C0001'; Title = 'BetterOneDrive 已同步' },
    @{ Name = 'Conflict'; Guid = '7C3D1A21-5B4E-4F0A-9D11-2B6E8A9C0002'; Title = 'BetterOneDrive 冲突' },
    @{ Name = 'Error';    Guid = '7C3D1A21-5B4E-4F0A-9D11-2B6E8A9C0003'; Title = 'BetterOneDrive 失败' }
)

foreach ($handler in $handlers) {
    $clsid = "HKLM:\SOFTWARE\Classes\CLSID\$($handler.Guid)"
    New-Item -Path $clsid -Force | Out-Null
    Set-ItemProperty -Path $clsid -Name '(default)' -Value $handler.Title
    New-Item -Path "$clsid\InprocServer32" -Force | Out-Null
    Set-ItemProperty -Path "$clsid\InprocServer32" -Name '(default)' -Value $ComHostPath
    Set-ItemProperty -Path "$clsid\InprocServer32" -Name 'ThreadingModel' -Value 'Both'

    $overlayKey = 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\ShellIconOverlayIdentifiers\BetterOneDrive.' + $handler.Name
    New-Item -Path $overlayKey -Force | Out-Null
    Set-ItemProperty -Path $overlayKey -Name '(default)' -Value $handler.Guid
    Write-Host "已注册 $($handler.Title) ($($handler.Guid))"
}

Write-Host ''
Write-Host '注册完成。同步状态由 BetterOneDrive 写入本机 %LOCALAPPDATA%\BetterOneDrive\shell-overlay.json，不会修改同步文件本身。'
Write-Host 'Explorer 需要重启或重新登录 Windows 后才会加载新的图标叠加层；本脚本没有自动重启 Explorer。'
Write-Host '卸载请运行：scripts\Unregister-ShellOverlay.ps1'
