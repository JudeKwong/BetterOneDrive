# Removes the optional BetterOneDrive Explorer icon overlay handlers (per-machine, requires elevation).
$ErrorActionPreference = 'Stop'
$principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw '请以管理员身份运行本脚本（需要删除 HKLM 的 ShellIconOverlayIdentifiers）。'
}

$guids = @(
    '7C3D1A21-5B4E-4F0A-9D11-2B6E8A9C0001',
    '7C3D1A21-5B4E-4F0A-9D11-2B6E8A9C0002',
    '7C3D1A21-5B4E-4F0A-9D11-2B6E8A9C0003'
)
foreach ($guid in $guids) {
    $clsid = "HKLM:\SOFTWARE\Classes\CLSID\$guid"
    if (Test-Path -LiteralPath $clsid) {
        Remove-Item -LiteralPath $clsid -Recurse -Force
        Write-Host "已移除 CLSID $guid"
    }
}

foreach ($name in @('Synced', 'Conflict', 'Error')) {
    $overlayKey = 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\ShellIconOverlayIdentifiers\BetterOneDrive.' + $name
    if (Test-Path -LiteralPath $overlayKey) {
        Remove-Item -LiteralPath $overlayKey -Force
        Write-Host "已移除图标叠加层注册项 BetterOneDrive.$name"
    }
}

Write-Host '卸载完成。Explorer 需要重启或重新登录 Windows 后才会停止加载这些叠加层；本脚本没有自动重启 Explorer。'
