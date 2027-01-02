# Tests execute in a child PowerShell with all network operations replaced by fixtures.
$ErrorActionPreference='Stop'
$source = Get-Content (Join-Path $PSScriptRoot 'Adapters.ps1') -Raw
$fixture = @'
$wifi='9b6212f7-d580-4d93-862d-65b9ac19112f'
$lan='3e4ea289-637e-41fa-942c-236a6845ba58'
$old='14bfd23c-f734-4222-a1af-8174b113375d'
$vpn='bc4e7178-36db-4d58-a450-3d83ea084ba0'
$missing='838fedfe-88a4-4a52-b940-eb7adbc5122c'
function MockPhysical {
    [pscustomobject]@{Name='Wi-Fi';InterfaceDescription='wifi';InterfaceGuid=$wifi}
    [pscustomobject]@{Name='LAN';InterfaceDescription='lan';InterfaceGuid=$lan;Status='Disconnected'}
    [pscustomobject]@{Name='Old';InterfaceDescription='old';InterfaceGuid=$old}
    [pscustomobject]@{Name='VPN';InterfaceDescription='vpn';InterfaceGuid=$vpn;Virtual=$true}
}
function MockBindings {
    [pscustomobject]@{Name='Wi-Fi';InterfaceDescription='wifi';Enabled=($mode -in 'Disable','DisableOne')}
    [pscustomobject]@{Name='LAN';InterfaceDescription='lan';Enabled=($mode -in 'Disable','DisableOne')}
    [pscustomobject]@{Name='Old';InterfaceDescription='old';Enabled=$false}
    [pscustomobject]@{Name='VPN';InterfaceDescription='vpn';Enabled=$true}
}
function MockDisable { param($InputObject) 'off:' + $InputObject.Name }
function MockRestore { param($InputObject) 'on:' + $InputObject.Name }
'@
$source=$source -replace '(?m)^\s*Import-Module[^\r\n]*',''
$source=$source.Replace('Get-NetAdapterBinding','MockBindings').Replace('Get-NetAdapter','MockPhysical')
$source=$source.Replace('Disable-NetAdapterBinding','MockDisable').Replace('Enable-NetAdapterBinding','MockRestore')
if ($source -match 'NetAdapter|Import-Module|GetAllNetworkInterfaces') { throw 'Unmocked network operation' }
$launcher=(Get-Process -Id $PID).Path
function Test-Mode($verb,$ids,$expectedCode,$expectedWrites) {
    $file=Join-Path $PSScriptRoot "../dist/windows/fixture-$verb.ps1"
    $body=$source.Replace('__MODE__',$verb).Replace('__IDS__',$ids)
    Set-Content -Path $file -Value ($fixture + [Environment]::NewLine + $body) -Encoding UTF8
    $result=& $launcher -NoProfile -NonInteractive -File $file
    $code=$LASTEXITCODE
    $writes=($result | Sort-Object) -join ','
    if ($code -ne $expectedCode -or $writes -ne $expectedWrites) {
        throw "Mock $verb for $ids failed ($code) $writes"
    }
}
Test-Mode Disable '$wifi,$lan' 0 'off:LAN,off:Wi-Fi'
Test-Mode DisableOne '$lan' 0 'off:LAN'
Test-Mode DisableOne '$wifi,$lan' 3 ''
Test-Mode Disable '$wifi' 3 ''
Test-Mode Disable '$wifi,$lan,$old' 3 ''
Test-Mode Disable '$wifi,$lan,$vpn' 3 ''
Test-Mode Disable '$wifi,$lan,$missing' 3 ''
Test-Mode Enable '$wifi,$lan,$old' 0 'on:LAN,on:Old,on:Wi-Fi'
Test-Mode Enable '$wifi,$lan' 3 ''
Test-Mode EnableOne '$old' 0 'on:Old'
Test-Mode EnableOne '$vpn' 3 ''
Test-Mode Restore '$wifi,$lan' 0 'on:LAN,on:Wi-Fi'
Test-Mode Restore '$wifi,$missing' 5 'on:Wi-Fi'
Test-Mode Restore '$missing' 5 ''
Write-Output 'Mock bulk, individual, stale selection and partial recovery checks passed.'
