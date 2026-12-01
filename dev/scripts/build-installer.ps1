#Requires -Version 7
param(
    [Parameter(Mandatory)][string]$Payload,
    [Parameter(Mandatory)][string]$KotorinToysRoot,
    [Parameter(Mandatory)][string]$SignTool,
    [Parameter(Mandatory)][ValidatePattern('\A[0-9a-fA-F]{40}\z')][string]$CertificateThumbprint
)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$root = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../..')).Path
$parent = (Resolve-Path -LiteralPath $KotorinToysRoot).Path
$source = (Resolve-Path -LiteralPath $Payload).Path
$signer = (Resolve-Path -LiteralPath $SignTool).Path
$definition = Get-Content -LiteralPath (Join-Path $source 'tool.json') -Raw | ConvertFrom-Json
$expected = Get-Content -LiteralPath (Join-Path $root 'tool.json') -Raw | ConvertFrom-Json
$version = $definition.version
$numeric = $null
if ($version -cnotmatch '\A(?:0|[1-9][0-9]*)(?:\.(?:0|[1-9][0-9]*)){2,3}\z' -or
    ![version]::TryParse($version, [ref]$numeric) -or $numeric.Revision -eq 0 -or
    $version -cne $expected.version -or $definition.executable -cne "release/v$version/EchoType.exe" -or
    $definition.id -cne 'echo-type' -or $definition.name -cne 'EchoType' -or
    $definition.appId -cne 'KotorinToys.EchoType' -or $definition.installedExecutable -cne 'EchoType.exe') {
    throw '配布入力の版と製品定義が一致しません。'
}
$exeInfo = [Diagnostics.FileVersionInfo]::GetVersionInfo((Join-Path $source 'EchoType.exe'))
$fileVersion = [version]::new($exeInfo.FileMajorPart, $exeInfo.FileMinorPart, $exeInfo.FileBuildPart, $exeInfo.FilePrivatePart)
if ($exeInfo.ProductName -cne 'EchoType' -or $fileVersion.ToString($(if ($fileVersion.Revision -gt 0) { 4 } else { 3 })) -cne $version) {
    throw '配布EXEの製品名・ファイル版が製品定義と一致しません。'
}
if (!(Test-Path -LiteralPath (Join-Path $source 'maintenance/KotorinToys.Maintenance.exe') -PathType Leaf)) {
    throw '更新・アンインストール用のKotorinToys.Maintenanceがありません。'
}
$certificate = Get-Item -LiteralPath "Cert:/CurrentUser/My/$CertificateThumbprint"
if (!$certificate.HasPrivateKey -or $certificate.GetNameInfo([Security.Cryptography.X509Certificates.X509NameType]::SimpleName, $false) -cne 'KotorinChunChun') {
    throw 'EchoTypeの開発用署名証明書を確認できません。'
}
$compiler = Join-Path $parent 'artifacts/dependencies/inno-7.1.0/ISCC.exe'
if ((Get-FileHash -LiteralPath $compiler -Algorithm SHA256).Hash -ne 'D06EBD38F38E3CEE60A3C50CC45BD449D77E0BC6A5CABC607EA9886808E4DE1A') {
    throw 'KotorinToysの固定Inno Setupコンパイラーと一致しません。'
}

$template = Get-Content -LiteralPath (Join-Path $parent 'installers/product.iss') -Raw
$setupSection = [regex]'(?m)^\[Setup\](?=\r?$)'
if ($setupSection.Matches($template).Count -ne 1) { throw '共通InnoテンプレートのSetupセクションを特定できません。' }
$directives = '[Setup]', 'SignTool=EchoTypeDev', 'SignedUninstaller=yes', 'VersionInfoVersion={#ProductVersion}',
    'SetupIconFile={#ProductIcon}'
$script = $setupSection.Replace($template, ($directives -join "`r`n"), 1)
$run = 'installer-' + [Guid]::NewGuid().ToString('N')
$output = Join-Path $root "dev/history/v$($numeric.ToString(3))/logs/$run"
New-Item -ItemType Directory -Path $output -Force | Out-Null
$staged = Join-Path $output 'payload'
Copy-Item -LiteralPath $source -Destination $staged -Recurse
$inno = Join-Path $output 'EchoType.iss'
$script | Set-Content -LiteralPath $inno -Encoding utf8BOM

function Assert-EchoTypeSignature([string]$Path) {
    $signature = Get-AuthenticodeSignature -LiteralPath $Path
    if ($signature.Status -ne 'Valid' -or $signature.SignerCertificate.Thumbprint -ne $CertificateThumbprint -or
        $null -eq $signature.TimeStamperCertificate) {
        throw "開発用証明書の有効な署名と時刻印を確認できません。$Path"
    }
}

$timeStamp = 'http://timestamp.digicert.com'
$signArguments = @('sign', '/sha1', $CertificateThumbprint, '/fd', 'sha256', '/tr', $timeStamp, '/td', 'sha256')
$launcher = Join-Path $staged 'EchoType.exe'
& $signer @signArguments $launcher | Out-Host
Assert-EchoTypeSignature $launcher
$signCommand = '$q' + $signer.Replace('$', '$$') + '$q ' + ($signArguments -join ' ') + ' $f'
$icon = Join-Path $root 'src/EchoType.App/Assets/EchoType.ico'
$arguments = @('--quiet-progress', '--no-ide-signtools', "--signtool=EchoTypeDev=$signCommand", '--define=ProductName=EchoType',
    '--define=ProductAppId=KotorinToys.EchoType', "--define=ProductVersion=$version", "--define=ProductIcon=$icon",
    "--define=Payload=$staged", "--define=OutputDirectory=$output", $inno)
& $compiler @arguments | Tee-Object -FilePath (Join-Path $output 'compile.log') | Out-Host

$name = "EchoType-$version-setup.exe"
$installer = Join-Path $output $name
Assert-EchoTypeSignature $installer
$setupInfo = [Diagnostics.FileVersionInfo]::GetVersionInfo($installer)
if ([version]::new($setupInfo.FileMajorPart, $setupInfo.FileMinorPart, $setupInfo.FileBuildPart, $setupInfo.FilePrivatePart) -ne
    [version]::new($numeric.Major, $numeric.Minor, $numeric.Build, [Math]::Max(0, $numeric.Revision))) {
    throw 'セットアップのファイル版が製品版と一致しません。'
}
$hash = (Get-FileHash -LiteralPath $installer -Algorithm SHA256).Hash.ToLowerInvariant()
"$hash  $name" | Set-Content -LiteralPath (Join-Path $output 'EchoType-SHA256SUMS.txt') -Encoding utf8
Write-Output $output
