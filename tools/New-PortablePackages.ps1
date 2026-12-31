#requires -Version 5.1
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$OutputPath,
    [string]$InstallerCompiler,
    [ValidateSet('win-x64', 'win-arm64', 'win-x86')]
    [string[]]$Runtime = @('win-x64', 'win-arm64', 'win-x86')
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$destination = New-Item -ItemType Directory -Path $OutputPath -Force
$workspace = New-Item -ItemType Directory -Path (Join-Path $root ("artifacts/pack-{0}" -f [guid]::NewGuid().ToString('N')))
$version = ([xml](Get-Content -LiteralPath (Join-Path $root 'src/Directory.Build.props') -Raw)).Project.PropertyGroup.Version
Add-Type -AssemblyName System.IO.Compression.FileSystem
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_GENERATE_ASPNET_CERTIFICATE = 'false'

function Publish-Project([string]$Project, [string]$Rid, [string]$Directory) {
    $publishArgs = @('publish', $Project, '--configuration', 'Release', '--runtime', $Rid,
        '--self-contained', 'true', '-p:PublishTrimmed=false', '-p:DebugType=None', '--output', $Directory)
    dotnet @publishArgs
    if ($LASTEXITCODE -ne 0) { throw "Publish failed for $Project ($Rid)." }
}

function Save-Package([string]$Source, [string]$Name) {
    $package = Join-Path $destination.FullName $Name
    if (Test-Path -LiteralPath $package) { throw "Package already exists: $package" }
    $staged = Join-Path $workspace.FullName $Name
    [System.IO.Compression.ZipFile]::CreateFromDirectory($Source, $staged)
    Move-Item -LiteralPath $staged -Destination $package
    Get-Item -LiteralPath $package
}

function Copy-RuntimeNotices([string]$App) {
    $deps = Get-Content -LiteralPath (Join-Path $App 'TempCleaner.deps.json') -Raw | ConvertFrom-Json
    $assets = Get-Content -LiteralPath 'src/TempCleaner.App/obj/project.assets.json' -Raw | ConvertFrom-Json
    foreach ($library in $deps.libraries.PSObject.Properties.Name) {
        if ($library -notmatch '^runtimepack\.(Microsoft\.(?:NETCore|WindowsDesktop)\.App\.Runtime\.[^/]+)/([^/]+)$') {
            continue
        }
        $family = $Matches[1]
        $relative = Join-Path $family.ToLowerInvariant() $Matches[2]
        $pack = $assets.packageFolders.PSObject.Properties.Name |
            ForEach-Object { Join-Path $_ $relative } |
            Where-Object { Test-Path -LiteralPath $_ -PathType Container } |
            Select-Object -First 1
        if (-not $pack) { throw "Cannot find notices for $family." }
        $files = @(Get-ChildItem -LiteralPath $pack -File | Where-Object Name -Match '^(license|third-party-notices)(\.txt)?$')
        if (-not $files) { throw "The runtime pack for $family has no license files." }
        foreach ($file in $files) {
            Copy-Item -LiteralPath $file.FullName -Destination (Join-Path $App ("{0}-{1}" -f $family, $file.Name))
        }
    }
}

Push-Location -LiteralPath $root
try {
    foreach ($rid in ($Runtime | Select-Object -Unique)) {
        $app = Join-Path $workspace.FullName $rid
        $cli = Join-Path $workspace.FullName "$rid-cli"
        Publish-Project 'src/TempCleaner.App/TempCleaner.App.csproj' $rid $app
        Publish-Project 'src/TempCleaner.Cli/TempCleaner.Cli.csproj' $rid $cli
        foreach ($file in Get-ChildItem -LiteralPath $cli -Filter 'TempCleaner.Cli.*' -File) {
            Copy-Item -LiteralPath $file.FullName -Destination $app
        }
        Copy-Item -LiteralPath 'README.md', 'LICENSE' -Destination $app
        $images = New-Item -ItemType Directory -Path (Join-Path $app 'docs/images') -Force
        Copy-Item -LiteralPath 'docs/images/logo.svg', 'docs/images/download.svg', 'docs/images/preview.gif',
            'docs/images/review.png', 'docs/images/themes.png' -Destination $images.FullName
        Copy-RuntimeNotices $app
        if ($InstallerCompiler -and $rid -eq 'win-x64') {
            $setup = Join-Path $destination.FullName 'TempCleaner-Setup-x64.exe'
            if (Test-Path -LiteralPath $setup) { throw "Installer already exists: $setup" }
            & $InstallerCompiler /Qp "/DProductVersion=$version" "/DPackageDir=$app" "/O$($destination.FullName)" (Join-Path $PSScriptRoot 'TempCleaner.iss')
            if ($LASTEXITCODE -ne 0 -or !(Test-Path -LiteralPath $setup)) { throw "Installer compilation failed." }
            Get-Item -LiteralPath $setup
        }
        Save-Package $app "TempCleaner-$rid.zip"
    }
}
finally {
    Pop-Location
}
