param([Parameter(Mandatory)][ValidateSet('Install','Uninstall','Status')] [string]$Action, [switch]$Folders)
$ErrorActionPreference = 'Stop'
if (![Environment]::Is64BitProcess) { throw 'Run in x64 PowerShell.' }
$id = '{89431C81-7C4E-4160-9533-F81560C06392}'
$verb = 'Software\Classes\*\shell\Files2FolderEnhanced'
if ($Folders) {
    $id = '{629FFEF1-021E-44EE-8D4E-11165829A870}'
    $verb = 'Software\Classes\Directory\shell\Files2FolderEnhanced.Extract'
}
$cls = "Software\Classes\CLSID\$id"
$server = "$cls\InprocServer32"
$dll = Join-Path $PSScriptRoot 'Shell.dll'
$hk = [Microsoft.Win32.Registry]::CurrentUser
function Read-Entry($path, $name) {
    $key = $hk.OpenSubKey($path)
    if ($key) { try { return $key.GetValue($name, $null, [Microsoft.Win32.RegistryValueOptions]::DoNotExpandEnvironmentNames) } finally { $key.Dispose() } }
}
function Test-EntryPresent($path) {
    $key = $hk.OpenSubKey($path)
    if (!$key) { return $false }
    $key.Dispose()
    return $true
}
function Remove-Entry($path, $values) {
    $key = $hk.OpenSubKey($path, $true)
    if (!$key) { return }
    try {
        foreach ($name in $values.Keys) {
            if ($key.GetValue($name, $null, [Microsoft.Win32.RegistryValueOptions]::DoNotExpandEnvironmentNames) -eq $values[$name]) {
                $key.DeleteValue($name, $false)
            }
        }
        $empty = !$key.SubKeyCount -and !$key.ValueCount
    } finally { $key.Dispose() }
    if ($empty) { $hk.DeleteSubKey($path, $false) }
}
$current = Read-Entry $server ''
$handler = Read-Entry $verb 'ExplorerCommandHandler'
if ($Action -eq 'Status') {
    [pscustomobject]@{ Server = $current; Handler = $handler }
    return
}
$exists = (Test-EntryPresent $server) -or (Test-EntryPresent $verb)
if ($exists -and ($current -ne $dll -or $handler -ne $id -or
    (Read-Entry $server 'ThreadingModel') -ne 'Apartment' -or (Read-Entry $verb 'MultiSelectModel') -ne 'Player')) {
    throw 'Incomplete registration or a different copy is registered. Check Status and use the original app folder.'
}
$serverValues = @{''=$dll; ThreadingModel='Apartment'}
$verbValues = @{ExplorerCommandHandler=$id; MultiSelectModel='Player'}
if ($Action -eq 'Install') {
    if (!(Test-Path -LiteralPath $dll) -or !(Test-Path -LiteralPath (Join-Path $PSScriptRoot 'Files2Folder.exe'))) {
        throw 'Extract the complete portable package first.'
    }
    if ($exists) { return }
    try {
        $key = $hk.CreateSubKey($server)
        try { $key.SetValue('', $dll); $key.SetValue('ThreadingModel', 'Apartment') } finally { $key.Dispose() }
        $key = $hk.CreateSubKey($verb)
        try {
            $key.SetValue('MultiSelectModel', 'Player')
            $key.SetValue('ExplorerCommandHandler', $id)
        } finally { $key.Dispose() }
    } catch {
        Remove-Entry $verb $verbValues
        Remove-Entry $server $serverValues
        Remove-Entry $cls @{}
        throw
    }
} else {
    if (!$exists) { return }
    Remove-Entry $verb $verbValues
    Remove-Entry $server $serverValues
    Remove-Entry $cls @{}
}
if (!('F2FNotify' -as [type])) {
    Add-Type 'using System; using System.Runtime.InteropServices; public static class F2FNotify {
        [DllImport("shell32.dll")] public static extern void SHChangeNotify(int id, uint flags, IntPtr a, IntPtr b);
    }'
}
[F2FNotify]::SHChangeNotify(0x08000000, 0, [IntPtr]::Zero, [IntPtr]::Zero)
