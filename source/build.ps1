$ErrorActionPreference = 'Stop'
$appDir = Split-Path -Parent $PSScriptRoot
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$argsForCompiler = @(
    '/nologo', '/target:winexe', '/platform:x64', '/optimize+', '/codepage:65001',
    "/out:$(Join-Path $appDir '麻园桌面.exe')",
    "/win32manifest:$(Join-Path $PSScriptRoot 'app.manifest')",
    '/r:System.Windows.Forms.dll', '/r:System.Drawing.dll', '/r:System.Web.Extensions.dll',
    '/r:Accessibility.dll',
    "/r:$(Join-Path $appDir 'Microsoft.Web.WebView2.Core.dll')",
    "/r:$(Join-Path $appDir 'Microsoft.Web.WebView2.WinForms.dll')",
    (Join-Path $PSScriptRoot 'DeskWindow.cs'),
    (Join-Path $PSScriptRoot 'ChatClient.cs'),
    (Join-Path $PSScriptRoot 'ChatDock.cs'),
    (Join-Path $PSScriptRoot 'ScaledChatView.cs'),
    (Join-Path $PSScriptRoot 'ChatControls.cs'),
    (Join-Path $PSScriptRoot 'QqChat.cs'),
    (Join-Path $PSScriptRoot 'ChatSender.cs'),
    (Join-Path $PSScriptRoot 'DockGuard.cs'),
    (Join-Path $PSScriptRoot 'WindowLayout.cs')
)
& $compiler @argsForCompiler
if ($LASTEXITCODE -ne 0) { throw '编译失败' }
