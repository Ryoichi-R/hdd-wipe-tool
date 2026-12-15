# 開発への参加

## 前提環境

Windows、.NET SDK 10.0.204、PowerShell 7.6 以上が必要です。

## 変更の確認

ルートで次をすべて成功させてから変更を提案してください。

```powershell
dotnet restore --locked-mode
dotnet build -c Release --no-restore
dotnet test -c Release --no-build
dotnet format --verify-no-changes
pwsh -NoProfile -File tests/HddWipeTool.Integration.Tests/Test-Guards.ps1
```

試験は合成した対象で行います。実機のディスクや既存の仮想ディスクを使う試験は追加しないでください。VHD の作成を伴う結合試験は、隔離した Windows 環境で、失っても問題のない場合だけ実行してください。

## 受け入れない変更

- 実機の消去を有効にする変更、またはその設定や起動引数の追加
- 対象の再照合、同意、復旧確認を省略する変更
- 失敗や結果不明を成功と表示する変更

依存パッケージを追加・更新する場合は、理由とライセンスを説明し、ロックファイルも更新してください。利用者に影響する変更は CHANGELOG.md に記載してください。

## 報告

Issue には個人情報、機器識別子、未加工の履歴を含めないでください。脆弱性は公開の Issue ではなく [SECURITY.md](SECURITY.md) の手順で報告してください。
