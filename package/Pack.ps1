#requires -Version 7.4
param([Parameter(Mandatory)][string]$Folder)
$ErrorActionPreference = 'Stop'
$kit = [Environment]::GetFolderPath('ProgramFilesX86') + '\Windows Kits\10\bin\10.0.26100.0\x64'
if (!$IsWindows -or !(Test-Path -LiteralPath "$kit\makeappx.exe")) { throw 'Windows SDK 10.0.26100.0 required.' }
$Folder = (Get-Item -LiteralPath $Folder).FullName.TrimEnd('\')
if (Test-Path -LiteralPath "$Folder.msix") { throw 'Package already exists. Use a new output location.' }
$manifest = Join-Path $PSScriptRoot 'AppxManifest.xml'
$version = ([xml](Get-Content -LiteralPath $manifest -Raw)).Package.Identity.Version
$exe = Join-Path $Folder 'Files2Folder.exe'
if ([Diagnostics.FileVersionInfo]::GetVersionInfo($exe).FileVersion -ne $version) { throw 'Manifest and application versions differ.' }
if (!(Test-Path -LiteralPath "$Folder\coreclr.dll")) { throw 'Use a freshly extracted self-contained portable ZIP.' }

# Only map runtime assets and licenses. Never add unrelated files from the input directory.
$deps = Get-Content -LiteralPath "$Folder\Files2Folder.deps.json" -Raw | ConvertFrom-Json -AsHashtable
$files = @('Files2Folder.exe','Shell.dll','Files2Folder.deps.json','Files2Folder.runtimeconfig.json','LICENSE',
    'licenses\dotnet.txt','licenses\windowsdesktop.txt','licenses\THIRD-PARTY-NOTICES.TXT')
foreach ($library in $deps.targets[$deps.runtimeTarget.name].Values) {
    foreach ($asset in @($library.runtime.Keys) + @($library.native.Keys)) {
        if (!$asset) { continue }
        if ($asset -notmatch '^[\w.-]+\.(dll|exe)$') { throw "Unexpected runtime asset: $asset" }
        $files += $asset
    }
}
if ($files -notcontains 'Core.dll' -or $files -notcontains 'Files2Folder.dll' -or $files -notcontains 'coreclr.dll') {
    throw 'Incomplete runtime manifest.'
}
foreach ($dir in Get-ChildItem -LiteralPath $Folder -Directory -Attributes !ReparsePoint) {
    if ($dir.Name -notmatch '^[a-z]{2}(-[a-z]{2,4})?$') { continue }
    foreach ($resource in Get-ChildItem -LiteralPath $dir.FullName -File -Filter '*.resources.dll') {
        $files += Join-Path $dir.Name $resource.Name
    }
}
foreach ($entry in @($Folder,"$Folder\licenses") + ($files | ForEach-Object { Join-Path $Folder $_ })) {
    if ([IO.File]::GetAttributes($entry) -band [IO.FileAttributes]::ReparsePoint) { throw 'Unexpected link in package input.' }
}

Add-Type -AssemblyName System.Drawing
$work = [IO.Directory]::CreateTempSubdirectory('F2F-Pack-')
try {
    $map = @('[Files]', ('"{0}" "AppxManifest.xml"' -f $manifest))
    $map += foreach ($file in $files) { '"{0}" "{1}"' -f (Join-Path $Folder $file), $file }
    foreach ($size in 44,50,150) {
        $logo = Join-Path $work.FullName "Logo$size.png"
        $image = [Drawing.Bitmap]::new($size, $size)
        $g = [Drawing.Graphics]::FromImage($image)
        $icon = [Drawing.Icon]::ExtractIcon($exe, 0, $size)
        try {
            $g.DrawIcon($icon, [Drawing.Rectangle]::new(0, 0, $size, $size))
            $image.Save($logo, [Drawing.Imaging.ImageFormat]::Png)
        } finally { $icon.Dispose(); $g.Dispose(); $image.Dispose() }
        $map += '"{0}" "Logo{1}.png"' -f $logo, $size
    }
    $mapping = Join-Path $work.FullName 'mapping.txt'
    $map | Set-Content -LiteralPath $mapping -Encoding utf8BOM
    & "$kit\makeappx.exe" pack /f $mapping /p "$Folder.msix" /no
    if ($LASTEXITCODE) { throw 'MakeAppx failed' }
    "Unsigned package for offline validation: $Folder.msix"
} finally {
    foreach ($name in 'mapping.txt','Logo44.png','Logo50.png','Logo150.png') {
        [IO.File]::Delete((Join-Path $work.FullName $name))
    }
    $work.Delete($false)
}
