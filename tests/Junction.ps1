param([Parameter(Mandatory)][string]$Core, [Parameter(Mandatory)][string]$Work)
$ErrorActionPreference = 'Stop'
[void][Reflection.Assembly]::LoadFrom($Core)
$root = (New-Item -ItemType Directory -Path "$Work\junction-test").FullName
$source = "$root\sample.txt"
$target = "$root\sample"
$other = (New-Item -ItemType Directory -Path "$root\other").FullName
Set-Content -LiteralPath $source -Value 'test source'
$hash = (Get-FileHash -LiteralPath $source).Hash
$token = [Threading.CancellationToken]::None
$plan = [Files2Folder.Moves]::Preview([string[]]@($source), $token)
$merged = [Files2Folder.Moves]::PreviewMerge([string[]]@($source), 'sample', $token)
if ($plan[0].State -ne 'Ready') { throw 'Expected ready source' }
if ($merged[0].State -ne 'Ready') { throw 'Expected ready merge' }
New-Item -ItemType Junction -Path $target -Target $other | Out-Null
try {
    $preview = [Files2Folder.Moves]::Preview([string[]]@($source), $token)
    $result = [Files2Folder.Moves]::Execute($plan, $token, $null)
    foreach ($item in $preview[0], $result[0]) {
        if ($item.State -ne 'Skipped' -or $item.Reason -notmatch 'Reparse') { throw "Unexpected result $item" }
    }
    $blocked = [Files2Folder.Moves]::PreviewMerge([string[]]@($source), 'sample', $token)
    $claimed = [Files2Folder.Moves]::Execute($merged, $token, $null)
    if ($blocked[0].State -ne 'Skipped' -or $claimed[0].State -ne 'Skipped') { throw 'Merge accepted a junction' }
    if ((Get-ChildItem -Force -LiteralPath $other) -or (Get-FileHash -LiteralPath $source).Hash -ne $hash) {
        throw 'Junction test changed the file tree'
    }
    'PASS separate and merge reject junctions both at preview and after preview'
} finally {
    [IO.Directory]::Delete($target, $false)
}

$folder = (New-Item -ItemType Directory -Path "$root\parent").FullName
$outside = (New-Item -ItemType Directory -Path "$root\elsewhere").FullName
$paths = [string[]]@("$folder\a.txt", "$folder\b.txt")
foreach ($path in $paths) { Set-Content -LiteralPath $path -Value ([guid]::NewGuid()) }
$hashes = (Get-FileHash -LiteralPath $paths).Hash
$plan = [Files2Folder.Moves]::Preview($paths, $token)
if ($plan.Count -ne 2 -or ($plan | Where-Object State -ne 'Ready')) { throw 'Expected both siblings' }
[IO.Directory]::Move($folder, "$root\saved")
New-Item -ItemType Junction -Path $folder -Target $outside | Out-Null
try {
    $preview = [Files2Folder.Moves]::Preview($paths, $token)
    $result = [Files2Folder.Moves]::Execute($plan, $token, $null)
    foreach ($item in $preview[0], $preview[1], $result[0], $result[1]) {
        if ($item.State -ne 'Skipped' -or $item.Reason -notmatch 'Reparse') { throw "Unsafe parent accepted: $item" }
    }
    $actual = (Get-FileHash -LiteralPath "$root\saved\a.txt","$root\saved\b.txt").Hash
    if ((Get-ChildItem -Force -LiteralPath $outside) -or (Compare-Object $hashes $actual -SyncWindow 0)) {
        throw 'Unexpected change after parent substitution'
    }
    'PASS substituted parent rejected for both siblings, no invalid handle reused'
} finally {
    [IO.Directory]::Delete($folder, $false)
}

$selected = (New-Item -ItemType Directory -Path "$root\selected").FullName
$original = Join-Path $selected 'inside.txt'
$lifted = Join-Path $root 'inside.txt'
Set-Content -LiteralPath $original -Value ([guid]::NewGuid())
$expected = (Get-FileHash -LiteralPath $original).Hash
$inputDirs = [string[]]@($selected)
$extract = [Files2Folder.Moves]::PreviewExtract($inputDirs, $token)
if ($extract.Count -ne 1 -or $extract[0].State -ne 'Ready') { throw 'Expected extractable file' }
[IO.Directory]::Move($selected, "$root\before")
New-Item -ItemType Junction -Path $selected -Target $outside | Out-Null
try {
    $preview = [Files2Folder.Moves]::PreviewExtract($inputDirs, $token)
    $result = [Files2Folder.Moves]::Execute($extract, $token, $null)
    foreach ($item in $preview[0], $result[0]) {
        if ($item.State -ne 'Skipped' -or $item.Reason -notmatch 'Reparse') { throw "Extraction followed link $item" }
    }
    if ((Test-Path -LiteralPath $lifted) -or (Get-ChildItem -Force -LiteralPath $outside)) { throw 'Extraction crossed junction' }
    'PASS extraction rejects a junction before or after preview'
} finally {
    [IO.Directory]::Delete($selected, $false)
}
[IO.Directory]::Move("$root\before", $selected)
$moved = [Files2Folder.Moves]::Execute($extract, $token, $null)
if ($moved[0].State -ne 'Moved') { throw 'Extraction fixture was not moved' }
$receipt = [Files2Folder.MoveRecord[]]@($moved[0].Receipt)
$undo = [Files2Folder.Moves]::PreviewUndo($receipt, $token)
if ($undo[0].State -ne 'Ready') { throw 'Expected safe undo' }
[IO.Directory]::Move($selected, "$root\away")
New-Item -ItemType Junction -Path $selected -Target $outside | Out-Null
try {
    $preview = [Files2Folder.Moves]::PreviewUndo($receipt, $token)
    $result = [Files2Folder.Moves]::Execute($undo, $token, $null)
    $check = [Files2Folder.Moves]::VerifyLocations($moved, $token)
    if ($check[0].State -ne 'Moved' -or $check[0].Location -ne 'Review' -or
        $check[0].Reason -notmatch 'Reparse' -or $check[0].Receipt -ne $receipt[0]) {
        throw 'Location check accepted a substituted source or lost the move record'
    }
    'PASS read-only location check flags a substituted junction and retains the receipt'
    foreach ($item in $preview[0], $result[0]) {
        if ($item.State -ne 'Skipped' -or $item.Reason -notmatch 'Reparse') { throw "Undo followed link $item" }
    }
    if ((Get-ChildItem -Force -LiteralPath $outside) -or (Get-FileHash -LiteralPath $lifted).Hash -ne $expected) {
        throw 'Undo crossed junction or changed the file'
    }
    'PASS undo rejects a substituted junction and preserves content'
} finally {
    [IO.Directory]::Delete($selected, $false)
}
