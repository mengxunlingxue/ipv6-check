# Tests execute in a child PowerShell with all network operations replaced by fixtures.
$ErrorActionPreference='Stop'
$source = Get-Content (Join-Path $PSScriptRoot 'Adapters.ps1') -Raw
$fixture = @'
$nicId='9b6212f7-d580-4d93-862d-65b9ac19112f'
function MockPhysical {
    [pscustomobject]@{Name='Wi-Fi';InterfaceDescription='test';InterfaceGuid=$nicId}
}
function MockBindings {
    [pscustomobject]@{Name='Wi-Fi';InterfaceDescription='test';Enabled=($mode -in 'Disable','DisableOne')}
}
function MockInterfaces {
    $item=[pscustomobject]@{Id=$nicId;OperationalStatus='Up'}
    $item | Add-Member ScriptMethod GetIPProperties {
        [pscustomobject]@{UnicastAddresses=@([pscustomobject]@{Address=[ipaddress]'2001:db8::1'})}
    }
    $item
}
function MockDisable { param($InputObject) if ($InputObject.Name -ne 'Wi-Fi'){throw 'wrong NIC'}; 'disabled' }
function MockRestore { param($InputObject) if ($InputObject.Name -ne 'Wi-Fi'){throw 'wrong NIC'}; 'restored' }
'@
$source=$source -replace '(?m)^\s*Import-Module[^\r\n]*',''
$source=$source.Replace('Get-NetAdapterBinding','MockBindings').Replace('Get-NetAdapter','MockPhysical')
$source=$source.Replace('Disable-NetAdapterBinding','MockDisable').Replace('Enable-NetAdapterBinding','MockRestore')
$source=$source.Replace('[System.Net.NetworkInformation.NetworkInterface]::GetAllNetworkInterfaces()', 'MockInterfaces')
if ($source -match 'NetAdapter|Import-Module|GetAllNetworkInterfaces') { throw 'Unmocked network operation' }
foreach ($mode in 'Disable','DisableOne','Restore','Enable','Missing') {
    $id="'9b6212f7-d580-4d93-862d-65b9ac19112f'"
    $verb=$mode
    if ($mode -eq 'Missing') { $id="'3e4ea289-637e-41fa-942c-236a6845ba58'"; $verb='Restore' }
    $file=Join-Path $PSScriptRoot "../dist/windows/fixture-$mode.ps1"
    $body=$source.Replace('__MODE__',$verb).Replace('__IDS__',$id)
    Set-Content -Path $file -Value ($fixture + [Environment]::NewLine + $body) -Encoding UTF8
    $result=& "$PSHOME\powershell.exe" -NoProfile -NonInteractive -File $file
    $code=$LASTEXITCODE
    if ($verb -eq 'DisableOne') { $verb='Disable' }
    if ($verb -eq 'Enable') { $verb='Restore' }
    if ($mode -eq 'Missing') {
        if ($code -ne 5 -or $result) { throw 'Missing adapter changed' }
    } elseif ($code -ne 0 -or $result -ne ($verb+'d')) { throw "Mock $mode failed ($code) $result" }
}
Write-Output 'Mock disable, enable, restore and missing adapter checks passed.'
