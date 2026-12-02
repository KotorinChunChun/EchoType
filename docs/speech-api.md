# クラウド音声認識の設定

1. Windowsの通知領域でEchoTypeを右クリックし、［設定］→［接続・モデル管理］→［接続を追加］を開きます。
2. 「接続方式」で **OpenAI** または **Gemini** を選びます。［APIキーを取得］で公式の作成ページが開きます。
3. 作成したキーをPowerShellの入力画面で保存します。接続名、公式URL、既定モデルはEchoType側で自動で入ります。接続追加と接続管理の画面で［保存］を押します。
4. 設定画面の「登録済みモデル」で、使うモデルの「確定」列を選びます。「即時表示」を使う場合は「即時表示を有効にする」をオンにし、「即時表示」列でもモデルを選びます。
5. ［マイクをテスト］で入力レベルを確認し、［確定をテスト］または［即時表示をテスト］でAPIの応答を確認します。確定モデルで結果が返ることを確認するには、［文字起こしを試す］を押して短く話します。設定を使うには［保存して閉じる］を押します。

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

［マイクをテスト］はこのPC内で入力レベルだけを測ります。接続テストは短い無音データをAPIへ送り、［文字起こしを試す］は約3秒の試験録音を画面に表示した確定認識先へ送ります。試験録音は録音キューに追加されません。API側の利用枠や請求設定が適用されます。

## 認証・権限エラー

- OpenAIから「APIキーを無効と判定しました」と表示されたら、[OpenAI Platformのキー管理](https://platform.openai.com/api-keys)で対象プロジェクトのキーを発行し、上の入力画面で保存し直します。
- GeminiからAPIを有効にするよう表示されたら、キーを発行したGoogle Cloudプロジェクトで[Generative Language API](https://console.cloud.google.com/apis/library/generativelanguage.googleapis.com)を有効にします。キーのAPI制限を変更する場合は、[認証情報](https://console.cloud.google.com/apis/credentials)で同APIを許可します。
