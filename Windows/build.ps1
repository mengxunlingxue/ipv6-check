param([switch]$Test)
$ErrorActionPreference='Stop'
$compiler=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (!(Test-Path $compiler)) { $compiler=Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe' }
Push-Location $PSScriptRoot
try {
    New-Item -ItemType Directory -Force ../dist/windows | Out-Null
    $options=@('/nologo','/optimize+','/platform:anycpu','/codepage:65001','/win32icon:App.ico',
        '/win32manifest:app.manifest','/resource:Adapters.ps1,Adapters.ps1',
        '/r:System.dll','/r:System.Core.dll','/r:System.Windows.Forms.dll','/r:System.Drawing.dll',
        '/r:System.Management.dll','/r:System.Web.Extensions.dll','Updates.cs','Network.cs','Panel.cs')
    & $compiler /target:winexe /out:../dist/windows/IPv6Check.exe @options Program.cs
    if ($LASTEXITCODE) { throw 'Windows build failed' }
    if ($Test) {
        & ./MockTests.ps1
        & $compiler /target:exe /out:../dist/windows/Checks.exe @options Checks.cs
        if ($LASTEXITCODE) { throw 'Test build failed' }
        Push-Location ../dist/windows
        try {
            & .\Checks.exe
            if ($LASTEXITCODE) { throw 'Tests failed' }
        } finally { Pop-Location }
    }
    Get-Item ../dist/windows/IPv6Check.exe | Select-Object Name,Length
    Get-FileHash ../dist/windows/IPv6Check.exe | Format-List
} finally { Pop-Location }
