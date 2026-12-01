#Requires -Version 7.0
param([switch]$SelfTest)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Security.Cryptography.ProtectedData

function Protect-ApiKey([System.Security.SecureString]$Key) {
    if ($Key.Length -lt 1 -or $Key.Length -gt 4096) { throw 'APIキーは4096文字以内で入力してください。' }
    $pointer = [System.Runtime.InteropServices.Marshal]::SecureStringToBSTR($Key)
    $plain = [byte[]]::new(2 * $Key.Length)
    try {
        [System.Runtime.InteropServices.Marshal]::Copy($pointer, $plain, 0, $plain.Length)
        for ($i = 0; $i -lt $plain.Length; $i += 2) {
            if ($plain[$i] -lt 33 -or $plain[$i] -gt 126 -or $plain[$i + 1] -ne 0) {
                throw 'APIキーに空白や改行が含まれています。発行したキーを貼り付けてください。'
            }
        }
        return ,([System.Security.Cryptography.ProtectedData]::Protect(
            $plain, $null, [System.Security.Cryptography.DataProtectionScope]::CurrentUser))
    }
    finally {
        [Array]::Clear($plain)
        [System.Runtime.InteropServices.Marshal]::ZeroFreeBSTR($pointer)
    }
}

function Save-ApiKey([string]$Directory, [string]$Provider, [byte[]]$Encrypted) {
    $temporary = Join-Path $Directory ([Guid]::NewGuid().ToString('N') + '.tmp')
    $destination = Join-Path $Directory ($Provider + '.dpapi')
    try {
        [IO.File]::WriteAllBytes($temporary, $Encrypted)
        [IO.File]::Move($temporary, $destination, $true)
    }
    finally {
        if ([IO.File]::Exists($temporary)) { [IO.File]::Delete($temporary) }
    }
}

if ($SelfTest) {
    $temporaryDirectory = Join-Path ([IO.Path]::GetTempPath()) ('echotype-key-test-' + [Guid]::NewGuid().ToString('N'))
    [IO.Directory]::CreateDirectory($temporaryDirectory) | Out-Null
    $fixture = ConvertTo-SecureString 'fixture-key' -AsPlainText -Force
    try {
        Save-ApiKey $temporaryDirectory 'OpenAI' (Protect-ApiKey $fixture)
        $protected = [IO.File]::ReadAllBytes((Join-Path $temporaryDirectory 'OpenAI.dpapi'))
        $plain = [System.Security.Cryptography.ProtectedData]::Unprotect(
            $protected, $null, [System.Security.Cryptography.DataProtectionScope]::CurrentUser)
        try {
            if ([Text.Encoding]::Unicode.GetString($plain) -cne 'fixture-key') { throw 'DPAPIの往復検証に失敗しました。' }
        }
        finally { [Array]::Clear($plain) }
        Write-Output 'OK DPAPI CurrentUser'
    }
    finally {
        $fixture.Dispose()
        [IO.File]::Delete((Join-Path $temporaryDirectory 'OpenAI.dpapi'))
        [IO.Directory]::Delete($temporaryDirectory)
    }
    return
}

if ([Threading.Thread]::CurrentThread.GetApartmentState() -ne 'STA') { throw 'pwsh -Sta -File で起動してください。' }
Add-Type -AssemblyName PresentationFramework
$directory = 'C:\AI\env\EchoType'

$window = [Windows.Window]::new()
$window.Title = 'EchoType APIキー'
$window.Width = 480
$window.SizeToContent = 'Height'
$window.ResizeMode = 'NoResize'
$window.WindowStartupLocation = 'CenterScreen'
$window.Topmost = $true
$panel = [Windows.Controls.StackPanel]::new()
$panel.Margin = [Windows.Thickness]::new(16)
$window.Content = $panel
$boxes = [ordered]@{}
foreach ($provider in @('OpenAI', 'Gemini')) {
    $label = [Windows.Controls.Label]::new()
    $label.Content = "$provider APIキー"
    $panel.Children.Add($label) | Out-Null
    $box = [Windows.Controls.PasswordBox]::new()
    $label.Target = $box
    $box.MinHeight = 32
    $box.MaxLength = 4096
    $box.ToolTip = '空欄にすると保存済みのキーを保持します。'
    $panel.Children.Add($box) | Out-Null
    $boxes[$provider] = $box
}
$status = [Windows.Controls.TextBlock]::new()
$status.Margin = [Windows.Thickness]::new(0, 8, 0, 0)
$status.TextWrapping = 'Wrap'
$panel.Children.Add($status) | Out-Null
$buttons = [Windows.Controls.StackPanel]::new()
$buttons.Orientation = 'Horizontal'
$buttons.HorizontalAlignment = 'Right'
$buttons.Margin = [Windows.Thickness]::new(0, 12, 0, 0)
$panel.Children.Add($buttons) | Out-Null
foreach ($text in @('閉じる', '保存')) {
    $button = [Windows.Controls.Button]::new()
    $button.Content = $text
    $button.Width = 100
    $button.Height = 32
    $button.Margin = [Windows.Thickness]::new(8, 0, 0, 0)
    $buttons.Children.Add($button) | Out-Null
    if ($text -eq '閉じる') { $button.IsCancel = $true }
    else { $button.IsDefault = $true; $save = $button }
}
$save.Add_Click({
    $pending = [ordered]@{}
    try {
        foreach ($provider in $boxes.Keys) {
            $secure = $boxes[$provider].SecurePassword
            try {
                if ($secure.Length -gt 0) { $pending[$provider] = Protect-ApiKey $secure }
            }
            finally { $secure.Dispose() }
        }
        if ($pending.Count -eq 0) { $status.Text = '保存するAPIキーを入力してください。'; return }
        [IO.Directory]::CreateDirectory($directory) | Out-Null
        foreach ($provider in $pending.Keys) {
            Save-ApiKey $directory $provider $pending[$provider]
            $boxes[$provider].Clear()
        }
        $status.Text = "保存しました。 $directory"
    }
    catch {
        $status.Text = '保存できませんでした。入力値と保存先へのアクセス権を確認してください。'
    }
})
$window.Add_Loaded({ $boxes['OpenAI'].Focus() | Out-Null })
$window.ShowDialog() | Out-Null
