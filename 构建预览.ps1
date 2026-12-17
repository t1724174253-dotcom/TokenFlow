$ErrorActionPreference='Stop'
Push-Location -LiteralPath $PSScriptRoot
try {
    $fx='C:\Windows\Microsoft.NET\Framework64\v4.0.30319'
    $nodeCmd=Get-Command node -ErrorAction SilentlyContinue
    $node=if($nodeCmd){$nodeCmd.Source}else{'C:\Program Files\nodejs\node.exe'}
    & $node --check '程序文件\meter.cjs'
    if ($LASTEXITCODE -ne 0) { throw 'Node syntax check failed' }
    $dest=Join-Path $PSScriptRoot '预览版'
    New-Item -ItemType Directory -Force -Path "$dest\程序文件" | Out-Null
    & "$fx\csc.exe" /nologo /target:winexe /codepage:65001 /optimize+ /win32icon:程序文件\meter.ico "/out:$dest\TokenFlow.exe" "/lib:$fx\WPF" /reference:System.Drawing.dll,System.Windows.Forms.dll,System.Web.Extensions.dll,System.Xaml.dll,PresentationFramework.dll,PresentationCore.dll,WindowsBase.dll 程序文件\Meter.cs 程序文件\Chrome.cs 程序文件\Calendar.cs
    if ($LASTEXITCODE -ne 0) { throw 'Build failed' }
    Copy-Item -LiteralPath '程序文件\meter.cjs' -Destination "$dest\程序文件\meter.cjs" -Force
    Write-Output "$dest\TokenFlow.exe"
} finally {
    Pop-Location
}
