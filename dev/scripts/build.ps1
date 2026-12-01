#Requires -Version 7
param(
    [ValidateSet('Debug', 'Release')][string]$Configuration = 'Release',
    [switch]$Offline
)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$root = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../..')).Path
Push-Location -LiteralPath $root
try {
    $version = ([xml](Get-Content -LiteralPath Directory.Build.props -Raw)).Project.PropertyGroup.Version
    $definition = Get-Content -LiteralPath tool.json -Raw | ConvertFrom-Json
    $numeric = $null
    if ($version -cnotmatch '\A(?:0|[1-9][0-9]*)(?:\.(?:0|[1-9][0-9]*)){2,3}\z' -or
        ![version]::TryParse($version, [ref]$numeric) -or $numeric.Revision -eq 0 -or
        $definition.version -cne $version -or $definition.executable -cne "release/v$version/EchoType.exe") {
        throw 'Directory.Build.propsの版とtool.jsonの版・実行先に同じ初回版または訂正版を指定してください。'
    }
    $restore = @()
    if ($Offline) {
        $packageCache = $env:NUGET_PACKAGES
        if (!$packageCache) { $packageCache = Join-Path $env:USERPROFILE '.nuget/packages' }
        $restore = @("-p:RestoreSources=$packageCache", '-p:NuGetAudit=false')
    }
    $common = @('-c', $Configuration, '-m:1', '-p:UseSharedCompilation=false') + $restore
    $app = 'src/EchoType.App'
    $output = if ($Configuration -eq 'Release') { "release/v$version" } else { 'release/Debug' }
    dotnet publish $app @common --no-self-contained -o $output
    Copy-Item -LiteralPath tool.json, README.md -Destination $output
}
finally { Pop-Location }
