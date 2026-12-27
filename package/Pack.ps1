param([Parameter(Mandatory)][string]$Folder)
$ErrorActionPreference = 'Stop'
$kit = [Environment]::GetFolderPath('ProgramFilesX86') + '\Windows Kits\10\bin\10.0.26100.0\x64'
Copy-Item "$PSScriptRoot\AppxManifest.xml" -Destination $Folder
Add-Type -AssemblyName System.Drawing
foreach ($size in 44,50,150) {
    $image = [Drawing.Bitmap]::new($size, $size)
    $g = [Drawing.Graphics]::FromImage($image)
    $g.ScaleTransform($size/100, $size/100)
    $g.FillRectangle([Drawing.Brushes]::SteelBlue, 6, 18, 40, 18)
    $g.FillRectangle([Drawing.Brushes]::SteelBlue, 6, 30, 88, 54)
    $g.FillRectangle([Drawing.Brushes]::White, 26, 44, 48, 8)
    $g.FillRectangle([Drawing.Brushes]::White, 26, 62, 30, 8)
    $image.Save((Join-Path $Folder "Logo$size.png"), [Drawing.Imaging.ImageFormat]::Png)
    $g.Dispose()
    $image.Dispose()
}
& "$kit\makeappx.exe" pack /d $Folder /p "$Folder.msix" /o
if ($LASTEXITCODE) { throw 'MakeAppx failed' }
