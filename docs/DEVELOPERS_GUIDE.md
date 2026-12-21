# ビルドと開発検証

PowerShell 7 と .NET 10 SDK を使います。

```powershell
cd C:\develop\KotorinToys\tools\EchoType
pwsh -NoProfile -File dev/scripts/build.ps1
```

出力先は `release/v<製品版>` です。例えば初回版は `release/v0.1.0`、その訂正版は `release/v0.1.0.1` になります。依存を取得済みでネット接続できない場合は `-Offline` を指定します。[署名付きセットアップと訂正公開の手順](../dev/RELEASE_RULE.md)も参照できます。

```powershell
cd C:\develop\KotorinToys\tools\EchoType
pwsh -NoProfile -File dev/scripts/build.ps1 -Configuration Debug
.\release\Debug\EchoType.exe
```

通常の起動は同じホットキーを使う旧機能の停止後に行います。画面確認には非表示デスクトップを使う検証コマンドを使用できます。右辺の試験出力はテストのビルド出力下に生成されます。

```powershell
dotnet build tests/EchoType.Tests -p:RestoreLockedMode=true
$test = '.\tests\EchoType.Tests\bin\Debug\net10.0-windows\EchoType.Tests.exe'
& $test
& $test --isolated-app (Resolve-Path 'release/v0.1.0/EchoType.exe').Path
& $test --isolated queue
& $test --isolated focus
# 操作中の作業がないWindowsの対話デスクトップで実行する
& $test --confirm-interactive
```

## 管理起動試験

テストをビルドしてから、隔離先に展開した製品の EXE を指定します。以下は発行フォルダーを使う例です。

```powershell
cd C:\develop\KotorinToys\tools\EchoType
$test = '.\tests\EchoType.Tests\bin\Debug\net10.0-windows\EchoType.Tests.exe'
$version = (Get-Content tool.json -Raw | ConvertFrom-Json).version
& $test --isolated-management (Resolve-Path "release/v$version/EchoType.exe").Path
if ($LASTEXITCODE -ne 0) { throw '管理起動試験に失敗しました。' }
& $test --isolated management-timeout
if ($LASTEXITCODE -ne 0) { throw '管理窓口が開かない場合の終了試験に失敗しました。' }
```

1. 毎回専用の保存先と非表示デスクトップを作り、子プロセスを Windows ジョブに所属させてから実行します。起動時の .NET エラーは標準エラーに出力し、表示されたログのパスで確認できます。
2. 管理窓口の接続先 PID と応答を照合します。通常の管理窓口は使いません。状態取得後の検査に失敗しても、専用の窓口から停止を要求します。
3. 管理窓口が開かないときもジョブを閉じ、子プロセスの終了を確認します。`management-timeout` は管理窓口を持たない試験プロセスでこの経路を検証します。実際の製品が応答しない場合は試験失敗です。

## 保存先とモデル

設定の［接続・モデル管理］から接続名・方式・URL・必要なAPIキーとモデルを登録します。設定画面の「登録済みモデル」で「確定」と「即時表示」を個別に選びます。TranscriptionServerの既定URLは `http://127.0.0.1:8769/v1/audio/transcriptions` です。サーバーの起動準備が完了した後、接続の編集画面で［モデル一覧を取得］を押し、取得した候補からモデルを登録します。

OpenAIとGeminiの設定手順は[クラウド音声認識の設定](speech-api.md)を参照してください。

「Windows標準（デバッグ）」はモデル一覧から直接選択できます。OSにある日本語の認識エンジンを使用します。検証用WAVでの認識は `& $test --windows-speech-smoke $wav` で確認できます。

ループバックではHTTP、別のPCへはHTTPSを使います。認識の受付状態とlocal／lan認証の一時トークンは `/api/health` で確認し、`/v1/models` の文字起こし候補を表示します。認識時は選んだモデルIDを変更せずに `/v1/audio/transcriptions` へ送ります。一時トークンは設定に保存しません。

### 合成音声が送信予定欄に入ることを確認する

試験用に1〜10秒の24kHz・16bit・モノラルPCM WAVを用意します。サーバーのモデル一覧から導入済みの文字起こしモデルのIDを選びます。テストは非表示デスクトップと隔離設定を使い、録音キーと合成WAVを通常の録音処理へ渡します。合成WAVの認識結果が送信予定欄に反映された時点で終了します。

```powershell
cd C:\develop\KotorinToys\tools\EchoType
dotnet build tests/EchoType.Tests
$test = '.\tests\EchoType.Tests\bin\Debug\net10.0-windows\EchoType.Tests.exe'
$endpoint = 'http://127.0.0.1:8769/v1/audio/transcriptions'
$model = '<モデル一覧から選んだID>'
$wav = (Resolve-Path '<試験用の合成WAV>').Path
& $test --transcription-server-smoke $endpoint $model $wav
```

製品データは `%LOCALAPPDATA%\EchoType` に保存し、SQLite の本文・設定・辞書と一時音声は Windows の同一ユーザー用 DPAPI で保護します。`--data-root` は別の EchoType 環境を指定します。移行時の `--source-root` は旧版のデータルートを指定します。`--smoke-ui` は試験専用データルートを要求し、マイクとグローバルキー監視を停止した状態で画面を検証して終了します。

入力先監視時は Win32 のフォーカス情報を確認し、UIA による本文の取得や前面化は明示操作時に行います。対話デスクトップ試験では検証用の別プロセスに作った編集欄をターゲットに指定し、決定による実書き込みと別窓への誤入力防止を確認します。

録音キーから出るオーバーレイは元のウィンドウにフォーカスを残します。キーボードで本文を編集する場合は［編集］を押します。通知領域の［設定］で［最小表示］と［録音開始音］を切り替えられます。最小表示の［詳細］は現在の画面だけを通常表示に切り替えます。`--isolated queue` はオーバーレイの非アクティブ化、表示切り替え、試験録音が通常のキューに混ざらないことも確認します。
