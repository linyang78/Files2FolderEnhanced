param([Parameter(Mandatory)][ValidateSet('Install','Uninstall','Status')] [string]$Action)
$ErrorActionPreference = 'Stop'
if (![Environment]::Is64BitProcess) { throw 'Run in x64 PowerShell.' }
$id = '{89431C81-7C4E-4160-9533-F81560C06392}'
$verb = 'Software\Classes\*\shell\Files2FolderEnhanced'
$cls = "Software\Classes\CLSID\$id"
$server = "$cls\InprocServer32"
$dll = Join-Path $PSScriptRoot 'Shell.dll'
$hk = [Microsoft.Win32.Registry]::CurrentUser
function Read-Entry($path, $name) {
    $key = $hk.OpenSubKey($path)
    if ($key) { try { return $key.GetValue($name) } finally { $key.Dispose() } }
}
function Remove-Entry($path, $names) {
    $key = $hk.OpenSubKey($path, $true)
    if (!$key) { return }
    try {
        foreach ($name in $names) { $key.DeleteValue($name, $false) }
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
if (($current -and $current -ne $dll) -or ($handler -and $handler -ne $id)) {
    throw 'Existing registration belongs to another location. Uninstall from that location first.'
}
if ($Action -eq 'Install') {
    if (!(Test-Path -LiteralPath $dll) -or !(Test-Path -LiteralPath (Join-Path $PSScriptRoot 'Files2Folder.exe'))) {
        throw 'Extract the complete portable package first.'
    }
    $key = $hk.CreateSubKey($server)
    try { $key.SetValue('', $dll); $key.SetValue('ThreadingModel', 'Apartment') } finally { $key.Dispose() }
    $key = $hk.CreateSubKey($verb)
    try {
        $key.SetValue('MultiSelectModel', 'Player')
        $key.SetValue('ExplorerCommandHandler', $id)
    } finally { $key.Dispose() }
} else {
    if ($handler -eq $id) { Remove-Entry $verb @('ExplorerCommandHandler','MultiSelectModel') }
    if ($current -eq $dll) {
        Remove-Entry $server @('','ThreadingModel')
        Remove-Entry $cls @()
    }
}
if (!('F2FNotify' -as [type])) {
    Add-Type 'using System; using System.Runtime.InteropServices; public static class F2FNotify {
        [DllImport("shell32.dll")] public static extern void SHChangeNotify(int id, uint flags, IntPtr a, IntPtr b);
    }'
}
[F2FNotify]::SHChangeNotify(0x08000000, 0, [IntPtr]::Zero, [IntPtr]::Zero)
