param(
    [switch]$Standalone
)
$ErrorActionPreference = 'Stop'
Push-Location -LiteralPath $PSScriptRoot
try {
    $fx = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319'
    $nodeCmd = Get-Command node -ErrorAction SilentlyContinue
    $node = if ($nodeCmd) { $nodeCmd.Source } else { 'C:\Program Files\nodejs\node.exe' }
    if (-not (Test-Path -LiteralPath $node)) { throw '未找到 node.exe' }
    & $node --check '程序文件\meter.cjs'
    if ($LASTEXITCODE -ne 0) { throw 'Node syntax check failed' }

    $pkgName = if ($Standalone) { 'TokenFlow-便携免安装' } else { 'TokenFlow' }
    $dest = Join-Path (Join-Path $PSScriptRoot '发布包') $pkgName
    if (Test-Path -LiteralPath $dest) { Remove-Item -LiteralPath $dest -Recurse -Force }
    New-Item -ItemType Directory -Force -Path "$dest\程序文件" | Out-Null

    & "$fx\csc.exe" /nologo /target:winexe /codepage:65001 /optimize+ /win32icon:程序文件\meter.ico "/out:$dest\TokenFlow.exe" "/lib:$fx\WPF" /reference:System.Drawing.dll,System.Windows.Forms.dll,System.Web.Extensions.dll,System.Xaml.dll,PresentationFramework.dll,PresentationCore.dll,WindowsBase.dll 程序文件\Meter.cs 程序文件\Chrome.cs 程序文件\Calendar.cs
    if ($LASTEXITCODE -ne 0) { throw 'Build failed' }

    Copy-Item -LiteralPath '程序文件\meter.cjs' -Destination "$dest\程序文件\meter.cjs" -Force
    if ($Standalone) {
        Copy-Item -LiteralPath $node -Destination "$dest\程序文件\node.exe" -Force
    }
    Write-Output "已生成分发目录：$dest"
} finally {
    Pop-Location
}
