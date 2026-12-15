param([switch]$Test)
$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    $net = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
    $compiler = Join-Path $net 'csc.exe'
    $refs = @('System.Xaml','System.Core','System.Xml','System.Drawing','System.Windows.Forms','System.IO.Compression','WPF\PresentationFramework','WPF\PresentationCore','WPF\WindowsBase')
    $options = @('/nologo','/platform:x64','/optimize+','/codepage:65001','/resource:src\Main.xaml,Main.xaml','/win32manifest:src\app.manifest')
    foreach ($ref in $refs) { $options += "/r:$net\$ref.dll" }
    $options += "/r:$net\System.Web.Extensions.dll","/r:$net\System.Xml.Linq.dll","/r:$net\Microsoft.VisualBasic.dll"
    $sources = (Get-ChildItem 'src' -Filter '*.cs').FullName
    & $compiler @options /target:winexe /out:FrameScout.new.exe @sources
    if ($LASTEXITCODE) { throw 'Build failed' }
    if ($Test) {
        New-Item -ItemType Directory -Force -Path '.test' | Out-Null
        & $compiler @options /target:exe /main:FrameScout.Tests /out:.test\Tests.exe @sources tests\Tests.cs
        if ($LASTEXITCODE) { throw 'Test build failed' }
        & .\.test\Tests.exe
        if ($LASTEXITCODE) { throw 'Tests failed' }
    }
    try {
        Move-Item -LiteralPath 'FrameScout.new.exe' -Destination 'FrameScout.exe' -Force -ErrorAction Stop
    } catch {
        Write-Warning 'Close the running app to replace FrameScout.exe. The new build is FrameScout.new.exe.'
    }
} finally {
    Pop-Location
}
