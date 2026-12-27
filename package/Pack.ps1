param([Parameter(Mandatory)][string]$Folder)
$ErrorActionPreference = 'Stop'
$kit = [Environment]::GetFolderPath('ProgramFilesX86') + '\Windows Kits\10\bin\10.0.26100.0\x64'
Copy-Item "$PSScriptRoot\AppxManifest.xml" -Destination $Folder
Add-Type -AssemblyName System.Drawing
foreach ($size in 44,50,150) {
    $image = [Drawing.Bitmap]::new($size, $size)
    $g = [Drawing.Graphics]::FromImage($image)
    $icon = [Drawing.Icon]::ExtractIcon((Join-Path $Folder "Files2Folder.exe"), 0, $size)
    $g.DrawIcon($icon, [Drawing.Rectangle]::new(0, 0, $size, $size))
    $image.Save((Join-Path $Folder "Logo$size.png"), [Drawing.Imaging.ImageFormat]::Png)
    $g.Dispose()
    $icon.Dispose()
    $image.Dispose()
}
& "$kit\makeappx.exe" pack /d $Folder /p "$Folder.msix" /o
if ($LASTEXITCODE) { throw 'MakeAppx failed' }
