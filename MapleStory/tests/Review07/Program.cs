// 離線檢查：不載入 Form.Load、不註冊快捷鍵、不讀寫個人設定，也不送出按鍵。
// 執行：dotnet run --project tests/Review07
// 加上實際 MP 條截圖可一併檢查白框：dotnet run --project tests/Review07 -- MPBefore.png
using MapleStory;

internal static class Review07
{
    [STAThread]
    static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        Form1.CheckSupplyRules();
        Form1.CheckEmptyMp();
        if (args.Length == 1) Form1.CheckRealFrame(args[0]);
        Form1.CheckAlerts();
        Form1.CheckMonitorStart();
        Form1.CheckImport();
        Form1.CheckExpWindow();
        Form1.CheckTargetProblem();
        Console.WriteLine("ALL PASS");
    }
}
