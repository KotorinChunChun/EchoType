# クラウド音声認識の設定

1. Windowsの通知領域でEchoTypeを右クリックし、［設定］→［接続・モデル管理］→［接続を追加］を開きます。
2. 「接続方式」で **OpenAI** または **Gemini** を選びます。［APIキーを取得］で公式の作成ページが開きます。
3. 作成したキーをPowerShellの入力画面で保存します。接続名、公式URL、既定モデルはEchoType側で自動で入ります。接続追加と接続管理の画面で［保存］を押します。
4. 設定画面の「登録済みモデル」で、使うモデルの「確定」列を選びます。「即時表示」を使う場合は「即時表示を有効にする」をオンにし、「即時表示」列でもモデルを選びます。
5. ［確定をテスト］または［即時表示をテスト］で接続を確認し、［保存して閉じる］を押します。

| 接続方式 | APIキーを作成する場所 | 既定モデル |
| --- | --- | --- |
| OpenAI | [OpenAI PlatformのAPIキー](https://platform.openai.com/api-keys) | `gpt-transcribe` |
| Gemini | [Google AI StudioのAPIキー](https://aistudio.google.com/apikey) | `gemini-3.5-flash` |

## APIキーの入力画面

```powershell
cd C:\develop\KotorinToys\tools\EchoType
pwsh -NoProfile -Sta -File .\dev\scripts\Set-SpeechApiKeys.ps1
```

OpenAIとGeminiの欄に発行済みのキーを貼り付けて［保存］を押します。入力は伏字で表示され、空欄にしたサービスの保存済みキーは保持されます。キーは `C:\AI\env\EchoType` の `OpenAI.dpapi` と `Gemini.dpapi` に、入力したWindowsユーザーのDPAPIで暗号化されます。EchoTypeは認識を実行するたびに保存先から選択中のサービスのキーを読み込みます。

録音は選んだ接続先のAPIへ送信されます。接続テストでは短い無音データを送り、API側の利用枠や請求設定が適用されます。
