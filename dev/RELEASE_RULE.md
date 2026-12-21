# 配布手順

PowerShell 7 で `pwsh -NoProfile -File dev/scripts/build.ps1` を実行します。`Directory.Build.props` の `Version`、`tool.json` の `version` と `executable` に同じ製品版を指定します。ビルドは `release/v<製品版>` へ発行し、製品定義とREADMEも同梱します。配布物、モデル、実データはGitの対象外です。

[開発者ガイド](../docs/DEVELOPERS_GUIDE.md)の契約試験と分離デスクトップでの起動試験を行います。KotorinToysの `dev/scripts/prepare-inno.ps1` で固定版のInno Setupを準備し、配布入力の `maintenance` フォルダーに検証済みの `KotorinToys.Maintenance` 発行物を置きます。Windows SDKのSignToolと、現在のWindowsユーザーに登録済みのEchoType開発用証明書を指定します。

```powershell
cd C:\develop\KotorinToys\tools\EchoType
pwsh -NoProfile -File dev/scripts/build-installer.ps1 -Payload 'release/v<製品版>' `
  -KotorinToysRoot 'C:\develop\KotorinToys' -SignTool '<Windows SDKのsigntool.exeのパス>' `
  -CertificateThumbprint '<既存の開発用証明書の拇印>'
```

署名・時刻印付きの `EchoType-<製品版>-setup.exe` と `EchoType-SHA256SUMS.txt` は、版系列の `dev/history/vX.Y.Z/logs/<実行識別子>/` に出力します。Innoの製品IDは `KotorinToys.EchoType` です。セットアップとアンインストーラーの署名、台帳との照合、初回導入と上書きでの版・設定・履歴を公開前に確認します。

## 自己完結版からの上書き確認

v0.1.0 の公開セットアップから展開したファイル一式を隔離先に用意します。旧版の `hostfxr.dll` を残したまま新しい発行物を重ねてください。旧版を空のフォルダーに置き換える試験だけでは、同梱ローダーの誤選択を検出できません。

旧版を展開した直後と新しい発行物を重ねた後に、それぞれ[管理起動試験](../docs/DEVELOPERS_GUIDE.md#管理起動試験)を実行します。発行した `EchoType.exe` をテストの `--isolated-management` に渡し、管理応答の版・無表示・正常停止と試験PIDの終了を確認します。非表示の試験版を直接起動すると、.NET の読み込み失敗時には管理窓口が開かず、停止要求が届きません。

管理起動試験は毎回別の保存先を使います。同一の合成データを使った設定・辞書・履歴の引き継ぎは別途検証してください。フレームワーク依存版は [AppHostDotNetSearch](https://learn.microsoft.com/ja-jp/dotnet/core/project-sdk/msbuild-props#apphostdotnetsearch) で環境変数とシステムに導入した .NET を探します。

## 訂正公開

[KotorinToys共通の訂正公開手順](https://github.com/KotorinChunChun/KotorinToys/blob/main/docs/development/corrected-releases.md)に従います。軽微な不具合や配布物を修正するときは同じ `vX.Y.Z` ブランチを使い、初回は `vX.Y.Z.1`、以降は第4成分を1つ増やします。一度公開した番号は再利用せず、公開前の作り直しは同じ番号を使います。修正は `main` にも反映します。

公開前に旧Releaseの本文と通常版・開発版の区分を控え、旧Releaseを取り下げます。旧タグは保持し、本体の取り下げ台帳と公開索引に反映します。訂正版では旧版の配布区分を引き継ぎ、現在の仕様・資産・Microsoft Edgeでのダウンロード手順に合わせて本文を更新します。KotorinToysで初めて4成分の非MSIX版を公開する前に、4成分対応済みの本体を利用者へ届けます。
