#requires -Version 7.4
param([switch]$Headless)
$ErrorActionPreference = 'Stop'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
if (!$IsWindows -or ![Environment]::Is64BitProcess) { throw 'Use x64 PowerShell on Windows.' }
if ($env:F2F_REGISTERED) { throw 'The Shell tests must use the isolated probe.' }
$version = ([xml](Get-Content -Raw "$PSScriptRoot\Directory.Build.props")).Project.PropertyGroup.Version
$name = "Files2FolderEnhanced-$version"
$out = Join-Path $PSScriptRoot "artifacts\release\$version"
$work = Join-Path $PSScriptRoot ('artifacts\build-' + [guid]::NewGuid().ToString('N'))
$source = (New-Item -ItemType Directory -Path "$work\source").FullName
$app = "$work\portable"
$lite = "$work\lite"
$runtimeVersion = '10.0.16'
$docs = 'README.md','README.zh-CN.md','CHANGELOG.md','LICENSE','ACCEPTANCE.md','example-rules.json','preview.png','preview-en.png',
    'settings.png','settings-en.png'

function New-ReleaseZip($folder, $path) {
    $zip = [IO.Compression.ZipFile]::Open($path, 'Create')
    try {
        foreach ($file in Get-ChildItem -LiteralPath $folder -File -Recurse -Force | Sort-Object FullName -CaseSensitive -Culture en-US) {
            $relative = [IO.Path]::GetRelativePath($folder, $file.FullName).Replace('\','/')
            $entry = $zip.CreateEntry($relative)
            $entry.LastWriteTime = [DateTimeOffset]'2000-01-01T00:00:00Z'
            $stream = $entry.Open()
            try {
                $inputFile = $file.OpenRead()
                try { $inputFile.CopyTo($stream) } finally { $inputFile.Dispose() }
            } finally { $stream.Dispose() }
        }
    } finally { $zip.Dispose() }
}

# Build the exact source snapshot distributed with this release.
Push-Location $PSScriptRoot
try {
    Copy-Item -LiteralPath ($docs + @('.gitignore','AGENTS.md','PLAN.md','Release.ps1','Directory.Build.props','global.json')) -Destination $source
    foreach ($area in 'src\App','src\Core','tests','shell','package') {
        $target = New-Item -ItemType Directory -Path "$source\$area"
        Get-ChildItem -LiteralPath $area -File | Where-Object Extension -In '.cs','.csproj','.cpp','.cmd','.def','.xml','.ps1','.ico' |
            Copy-Item -Destination $target.FullName
    }
    New-ReleaseZip $source "$work\$name-source.zip"
} finally { Pop-Location }

Push-Location $source
try {
    & .\shell\build.cmd
    if ($LASTEXITCODE) { throw 'Native compilation failed' }
    $publish = @('publish','src/App','-c','Release','-r','win-x64','-p:DebugType=None','-p:UseSharedCompilation=false',
        "-p:RuntimeFrameworkVersion=$runtimeVersion",'-p:IncludeSourceRevisionInInformationalVersion=false')
    dotnet @publish --self-contained true -o $app
    if ($LASTEXITCODE) { throw 'Application build failed' }
    $packages = (Get-Content src/App/obj/project.assets.json -Raw | ConvertFrom-Json -AsHashtable).project.restore.packagesPath
    $runtime = "$packages\microsoft.netcore.app.runtime.win-x64\$runtimeVersion"
    $desktop = "$packages\microsoft.windowsdesktop.app.runtime.win-x64\$runtimeVersion"
    $licenses = (New-Item -ItemType Directory -Path "$app\licenses").FullName
    Copy-Item -LiteralPath "$runtime\LICENSE.TXT" -Destination "$licenses\dotnet.txt"
    Copy-Item -LiteralPath "$runtime\THIRD-PARTY-NOTICES.TXT" -Destination $licenses
    Copy-Item -LiteralPath "$desktop\LICENSE" -Destination "$licenses\windowsdesktop.txt"
    dotnet @publish --self-contained false -o $lite
    if ($LASTEXITCODE) { throw 'Lite build failed' }
    Copy-Item -LiteralPath $licenses -Recurse -Destination "$lite\licenses"
    foreach ($target in $app,$lite) {
        Copy-Item -LiteralPath ($docs + @('artifacts\native\Shell.dll','package\Classic.ps1')) -Destination $target
    }
    New-ReleaseZip $app "$work\$name-win-x64.zip"
    New-ReleaseZip $lite "$work\$name-win-x64-lite.zip"

    $unpacked = "$work\unpacked"
    [IO.Compression.ZipFile]::ExtractToDirectory("$work\$name-win-x64.zip", $unpacked)
    [IO.Compression.ZipFile]::ExtractToDirectory("$work\$name-win-x64-lite.zip", "$work\unpacked-lite")
    foreach ($component in 'Core.dll','Shell.dll','Files2Folder.dll') {
        if ((Get-FileHash -LiteralPath "$unpacked\$component").Hash -ne
            (Get-FileHash -LiteralPath "$work\unpacked-lite\$component").Hash) { throw "Lite component differs: $component" }
    }
    $check = "$work\checks"
    dotnet build tests -c Release -o $check -p:UseSharedCompilation=false
    if ($LASTEXITCODE) { throw 'Test compilation failed' }
    Copy-Item -LiteralPath "$unpacked\Core.dll","$unpacked\Shell.dll",'artifacts\native\Probe.exe' -Destination $check
    Copy-Item -LiteralPath "$check\Tests.exe" -Destination "$check\Files2Folder.exe"
    $testArgs = @()
    if ($Headless) { $testArgs += '--headless' }
    & "$check\Tests.exe" @testArgs | Tee-Object -FilePath "$work\core.log"
    if ($LASTEXITCODE) { throw 'File or layout regression' }
    & "$check\Tests.exe" --shell $check | Tee-Object -FilePath "$work\shell.log"
    if ($LASTEXITCODE) { throw 'Shell regression' }
    $sums = foreach ($zip in Get-ChildItem -LiteralPath $work -Filter '*.zip' | Sort-Object Name) {
        (Get-FileHash -LiteralPath $zip.FullName).Hash.ToLowerInvariant() + '  ' + $zip.Name
    }
    $sums | Set-Content -LiteralPath "$work\SHA256SUMS.txt" -Encoding ascii
    if (Test-Path -LiteralPath $out) { throw "Output exists. Verified archives are in $work" }
    New-Item -ItemType Directory -Path $out | Out-Null
    Copy-Item -Path "$work\*.zip","$work\SHA256SUMS.txt","$work\*.log" -Destination $out
    "Release in $out"
    "Extracted application in $unpacked"
} finally { Pop-Location }
