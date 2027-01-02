# Embedded in the executable. Only canonical GUIDs are substituted by the caller.
$ErrorActionPreference = 'Stop'
$mode = '__MODE__'
$ids = @(__IDS__)
try {
    Import-Module (Join-Path $PSHOME 'Modules\NetAdapter\NetAdapter.psd1')
    $bindings = @(Get-NetAdapterBinding -ComponentID ms_tcpip6 -ErrorAction SilentlyContinue)
    $physical = @(Get-NetAdapter -Physical -ErrorAction SilentlyContinue)
    # Verify all bindings after UAC before changing any of them. A single-adapter
    # action may intentionally target only one of several eligible adapters.
    $targets = @{}
    $bulk = $mode -in 'Enable','Disable'
    $disable = $mode -in 'Disable','DisableOne'
    if ($mode -in 'EnableOne','DisableOne' -and $ids.Count -ne 1) { exit 3 }
    if ($mode -notin 'Read','Enable','Disable','EnableOne','DisableOne','Restore') { exit 4 }
    foreach ($nic in $physical) {
        if ($nic.Virtual -or $nic.Hidden) { continue }
        $id = ([Guid]$nic.InterfaceGuid).ToString('D')
        $binding = @($bindings | Where-Object {
            $_.Name -eq $nic.Name -and $_.InterfaceDescription -eq $nic.InterfaceDescription
        })
        if ($binding.Count -ne 1 -or $null -eq $binding[0].Enabled) { continue }
        if ($mode -eq 'Read') {
            Write-Output ($id + '|' + [int]$binding[0].Enabled)
            continue
        }
        if ($ids -notcontains $id) {
            if ($bulk -and $binding[0].Enabled -eq $disable) { exit 3 }
            continue
        }
        if ($mode -ne 'Restore' -and $binding[0].Enabled -ne $disable) { exit 3 }
        if ($targets.ContainsKey($id)) { exit 3 }
        $targets[$id] = $binding[0]
    }
    if ($mode -notin 'Read','Restore' -and $targets.Count -ne $ids.Count) { exit 3 }
    foreach ($item in $targets.Values) {
        if ($disable) {
            Disable-NetAdapterBinding -InputObject $item -Confirm:$false
        } elseif (!$item.Enabled) {
            Enable-NetAdapterBinding -InputObject $item -Confirm:$false
        }
    }
    if ($mode -eq 'Restore' -and $targets.Count -ne $ids.Count) { exit 5 }
    if ($mode -eq 'Read' -and $physical.Count -gt 0 -and !$bindings.Count) { exit 6 }
    exit 0
} catch [System.UnauthorizedAccessException] { exit 8 } catch { exit 2 }
