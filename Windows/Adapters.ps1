# Embedded in the executable. Only canonical GUIDs are substituted by the caller.
$ErrorActionPreference = 'Stop'
$mode = '__MODE__'
$ids = @(__IDS__)
try {
    Import-Module (Join-Path $PSHOME 'Modules\NetAdapter\NetAdapter.psd1')
    $bindings = @(Get-NetAdapterBinding -ComponentID ms_tcpip6 -ErrorAction SilentlyContinue)
    $physical = @(Get-NetAdapter -Physical -ErrorAction SilentlyContinue)
    $matched = 0
    foreach ($nic in $physical) {
        $id = ([Guid]$nic.InterfaceGuid).ToString('D')
        $binding = @($bindings | Where-Object {
            $_.Name -eq $nic.Name -and $_.InterfaceDescription -eq $nic.InterfaceDescription
        })
        if ($binding.Count -ne 1) { continue }
        if ($mode -eq 'Read') {
            Write-Output ($id + '|' + [int]$binding[0].Enabled)
            continue
        }
        if ($ids -notcontains $id) { continue }
        $matched++
        if ($mode -eq 'Restore' -or $mode -eq 'Enable') {
            if (!$binding[0].Enabled) {
                Enable-NetAdapterBinding -InputObject $binding[0] -Confirm:$false
            }
        } elseif ($mode -eq 'DisableOne') {
            if ($ids.Count -ne 1 -or !$binding[0].Enabled) { exit 3 }
            Disable-NetAdapterBinding -InputObject $binding[0] -Confirm:$false
        } elseif ($mode -eq 'Disable') {
            # Recheck scope after UAC in case the network changed.
            $current = @([System.Net.NetworkInformation.NetworkInterface]::GetAllNetworkInterfaces() |
                Where-Object { ([Guid]$_.Id) -eq ([Guid]$id) -and $_.OperationalStatus -eq 'Up' })
            if ($current.Count -ne 1 -or !$binding[0].Enabled) { exit 3 }
            $found = @($current[0].GetIPProperties().UnicastAddresses | Where-Object {
                $_.Address.AddressFamily -eq 'InterNetworkV6' -and
                ($_.Address.GetAddressBytes()[0] -band 224) -eq 32
            })
            if (!$found.Count) { exit 3 }
            Disable-NetAdapterBinding -InputObject $binding[0] -Confirm:$false
        } else { exit 4 }
    }
    if ($mode -ne 'Read' -and $matched -ne $ids.Count) { exit 5 }
    if ($mode -eq 'Read' -and $physical.Count -gt 0 -and !$bindings.Count) { exit 6 }
    exit 0
} catch [System.UnauthorizedAccessException] { exit 8 } catch { exit 2 }
