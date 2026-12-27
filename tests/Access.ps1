param([Parameter(Mandatory)][string]$Core, [Parameter(Mandatory)][string]$Work)
$ErrorActionPreference = 'Stop'
[void][Reflection.Assembly]::LoadFrom($Core)
$root = (New-Item -ItemType Directory -Path (Join-Path $Work 'access-test')).FullName
$restricted = (New-Item -ItemType Directory -Path (Join-Path $root 'restricted')).FullName
$first = Join-Path $restricted 'blocked.txt'
$second = Join-Path $root 'allowed.txt'
Set-Content -LiteralPath $first -Value ([guid]::NewGuid())
Set-Content -LiteralPath $second -Value ([guid]::NewGuid())
$before = (Get-FileHash -LiteralPath $first,$second).Hash
$token = [Threading.CancellationToken]::None
$plan = [Files2Folder.Moves]::Preview([string[]]@($first,$second), $token)
if ($plan.Count -ne 2 -or ($plan | Where-Object State -ne 'Ready')) { throw 'Expected two ready files' }

# Restrict only child-directory creation in the new test folder, after preview.
$original = Get-Acl -LiteralPath $restricted
$modified = Get-Acl -LiteralPath $restricted
$identity = [Security.Principal.WindowsIdentity]::GetCurrent()
try {
    $rule = [Security.AccessControl.FileSystemAccessRule]::new($identity.User, 'CreateDirectories', 'None', 'None', 'Deny')
    $modified.AddAccessRule($rule)
    Set-Acl -LiteralPath $restricted -AclObject $modified
    try {
        $installed = (Get-Acl -LiteralPath $restricted).GetAccessRules($true, $false, [Security.Principal.SecurityIdentifier])
        if (!($installed | Where-Object {
            $_.IdentityReference -eq $identity.User -and $_.AccessControlType -eq 'Deny' -and
            $_.FileSystemRights.HasFlag([Security.AccessControl.FileSystemRights]::CreateDirectories)
        })) { throw 'Test deny rule was not installed' }
        $result = [Files2Folder.Moves]::Execute($plan, $token, $null)
    } finally {
        Set-Acl -LiteralPath $restricted -AclObject $original
    }
} finally { $identity.Dispose() }
if ($result[0].State -ne 'Failed' -or $result[1].State -ne 'Moved') {
    throw "Unexpected results: $($result[0].State) / $($result[1].State)"
}
if ((Test-Path -LiteralPath (Join-Path $restricted 'blocked')) -or (Test-Path -LiteralPath $second) -or
    @(Get-ChildItem -LiteralPath $root -Recurse -File -Force).Count -ne 2) { throw 'Unexpected inventory' }
$after = (Get-FileHash -LiteralPath $first,(Join-Path $root 'allowed\allowed.txt')).Hash
if (Compare-Object $before $after -SyncWindow 0) { throw 'Unexpected file contents' }
if ((Get-Acl -LiteralPath $restricted).Sddl -ne $original.Sddl) { throw 'Test directory ACL not restored' }
'PASS access denied after preview, second file moved, hashes matched and test ACL restored'
