# MapleStory 助手交接指南

**交接版本為 CastRecovery。最優先處理 Set 1 空打與多技能補放失敗。** 目前已確認部分技能補放後會重新送出 A，但尚未證實八招都能在無人介入下自然到期、補放成功並恢復命中。

## 建議閱讀順序

1. [修改建議與優先順序](01-修改建議與優先順序.md)　選擇工作項目，查看程式位置與完成條件。
2. [CastRecovery 實測紀錄](02-CastRecovery實測紀錄.md)　查看原始測試條件、時間線、成功與失敗項目。這是交接時的留存副本。
3. [驗收清單與測試範本](03-驗收清單與測試範本.md)　重現問題並記錄每次修改的結果。

**第一個工作項目建議從 A1 開始。** 先記錄一次完整補放，分辨技能未送出、已送出但未確認圖示、重新按下 A 後未命中，再決定要改哪段程式。暫時保留各項原設定，方便對照。

## 檔案與版本

| 用途 | 位置 |
|---|---|
| 方案與主專案 | [MapleStory.sln](../MapleStory.sln) · [MapleStory.csproj](../MapleStory/MapleStory.csproj) |
| 使用說明 | [專案 README](../README.md) |
| 交接原始碼快照 | [CastRecovery-source-20261219-115916.zip](../snapshots/CastRecovery-source-20261219-115916.zip) |
| 已編譯版本 | [Release-CastRecovery](../MapleStory/bin/Release-CastRecovery/) 下的 MapleStory.exe，部署時保留同目錄相依檔案 |
| 個人資料與校準 | `%LOCALAPPDATA%\MapleStoryHelper\settings.json`，不含在原始碼快照或交接資料夾內 |

交接給另一台電腦時，請一併提供原始碼快照。需要沿用角色時，另從「設定與備份」匯出設定。匯入會取代所有角色，請先備份目的端資料。更換解析度或遊戲介面縮放後，先測試辨識與校準。

## 建置與交付

在 Windows 安裝 .NET 8 SDK，從專案根目錄執行以下指令。輸出到獨立目錄以保留交接版本。

```powershell
dotnet build MapleStory/MapleStory.csproj -c Debug -t:Rebuild -warnaserror -o MapleStory/bin/Debug-Review
dotnet build MapleStory/MapleStory.csproj -c Release -t:Rebuild -warnaserror -o MapleStory/bin/Release-Review
```

上次 CastRecovery 的兩種組態均為 0 錯誤、0 警告。本次僅整理文件。每次交付請附上實測結果、未通過項目與還原方式。
