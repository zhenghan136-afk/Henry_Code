using System.Diagnostics;

namespace MapleStory;

public partial class Form1
{
    private static void Check(bool ok, string name)
    {
        if (!ok) throw new Exception("FAILED " + name);
        Console.WriteLine("PASS " + name);
    }

    // 沿用 Review05.ps1 的項目，改為直接編譯原始碼，不依賴特定建置資料夾。
    internal static void CheckSupplyRules()
    {
        var result = new SupplyResult();
        for (int i = 1; i <= 4; i++)
        {
            result.Sent(20);
            Check(result.Observe(20, 50) == (i == 3), $"未回升第 {i} 次{(i == 3 ? "響鈴" : "不響鈴")}");
        }
        result.Sent(20);
        Check(!result.Observe(21, 50) && result.Failures == 0, "回升後清除次數");
        result.Sent(20);
        result.Reset();
        Check(!result.Observe(20, 50) && result.Failures == 0, "中斷的讀值不計次");
        foreach (var color in new[] { Color.Red, Color.Blue })
        {
            using var image = new Bitmap(100, 6);
            var bar = new Bar(new Rectangle(0, 0, 100, 6), image.Size, color.GetHue(), color.GetSaturation());
            Check(MeasureBar(image, bar) is null, $"{color.Name} 全空為無讀值");
            for (int y = 0; y < 6; y++) image.SetPixel(0, y, color);
            Check(MeasureBar(image, bar) == 1, $"{color.Name} 剩 1% 仍可讀");
        }
        Check(AttackReadyAt(10000) == 11800, "放開 A 後等待 1800 ms");
    }

    internal static void CheckEmptyMp()
    {
        var guard = new MpEmptyGuard();
        Check(guard.Decide(false, hpReadable: false, frameLost: false) == MpAction.Pause, "HP、MP 都讀不到時暫停");
        Check(guard.Decide(false, hpReadable: true, frameLost: true) == MpAction.Pause, "MP 白框消失時暫停");
        for (int i = 1; i <= 3; i++)
        {
            Check(guard.Decide(false, true, false) == MpAction.Refill, $"MP 見底，補魔第 {i} 次");
            guard.Sent();
        }
        Check(guard.Decide(false, false, false) == MpAction.Pause && guard.Refills == 3, "短暫中斷不清除次數");
        Check(guard.Decide(false, true, false) == MpAction.StopWithAlert, "3 次後停止並響鈴");
        Check(guard.Decide(false, true, false) == MpAction.Stopped && guard.IsStopped, "之後不再響鈴或送鍵");
        Check(guard.Decide(true, true, false) == MpAction.Normal && !guard.IsStopped, "讀到 MP 後自動恢復");
        Check(guard.Decide(false, true, false) == MpAction.Refill, "恢復後再次見底可重新補魔");

        // 依實際畫面配色繪製：空的部分是白到灰的漸層，上下各 3 px 白框。
        using var empty = DrawMp(0);
        using var full = DrawMp(300);
        var bar = new Bar(new Rectangle(0, 0, 317, 33), new Size(317, 33), 205, 1);
        using (var inside = empty.Clone(new Rectangle(0, 16, 317, 33), empty.PixelFormat))
            Check(MeasureBar(inside, bar) is null, "白灰色的空 MP 條為無讀值");
        Check(MpEmptyGuard.HasFrame(empty, 16) && MpEmptyGuard.HasFrame(full, 16), "見底或有魔力時都找得到白框");
        using var covered = new Bitmap(317, 65);
        using (var g = Graphics.FromImage(covered)) g.Clear(Color.FromArgb(40, 50, 60));
        Check(!MpEmptyGuard.HasFrame(covered, 16), "被深色視窗遮住時找不到白框");
    }

    private static Bitmap DrawMp(int filled)
    {
        var image = new Bitmap(317, 65);
        using var g = Graphics.FromImage(image);
        g.Clear(Color.FromArgb(46, 56, 60));
        g.FillRectangle(Brushes.White, 0, 13, 317, 39);
        for (int y = 0; y < 33; y++)
        {
            int shade = y < 10 ? 255 : y < 20 ? 238 : y < 24 ? 201 : 135;
            using var gray = new Pen(Color.FromArgb(shade, shade, shade));
            using var blue = new Pen(Color.FromArgb(0, y < 20 ? 170 : 100, y < 20 ? 255 : 160));
            g.DrawLine(gray, 0, 16 + y, 316, 16 + y);
            if (filled > 0) g.DrawLine(blue, 0, 16 + y, filled, 16 + y);
        }
        return image;
    }

    // 截圖格式同 ExpSmoke --supply-live：左右各 5 px、上方 39 px、下方 3 px。
    internal static void CheckRealFrame(string path)
    {
        using var image = new Bitmap(path);
        var bar = new Rectangle(5, 39, image.Width - 10, image.Height - 42);
        int margin = Math.Min(3, MpEmptyGuard.FrameMargin(bar));
        using var crop = image.Clone(Rectangle.Inflate(bar, 0, margin), image.PixelFormat);
        Check(MpEmptyGuard.HasFrame(crop, margin), "實際截圖找得到 MP 白框");
    }

    // 1 秒一筆模擬 30 分鐘零收益，回傳處於提醒狀態的秒數與提醒次數。
    private static (int Low, int Alerts) Simulate(int recastEvery, int missEvery, int missLength = 1, int seconds = 1800)
    {
        using var form = new Form1();
        form.currentTemplate = 1;
        form.sound.Checked = false;
        form.expNotify.Checked = true;
        form.expPeriod.Value = 120;
        form.expMinimum.Value = 1;
        using var cts = new CancellationTokenSource();
        form._cts = cts;
        long start = Now;
        int low = 0, alerts = 0;
        for (int t = 1; t <= seconds; t++)
        {
            long now = start + t * 1000L;
            bool recast = recastEvery > 0 && t > 5 && t % recastEvery < 3;
            if (recast && form._attackDown) form._attackReleasedAt = now;
            form._attackDown = !recast;
            form._skillUntil = recast ? now + 500 : 0;
            bool missed = missEvery > 0 && t > missEvery && t % missEvery < missLength;
            bool before = form.exp.Low;
            form.AcceptExp(missed ? null : new ExpReading(119765647, 4287), now);
            if (form.exp.Low) low++;
            if (form.exp.Low && !before) alerts++;
        }
        form._attackDown = false;
        form._skillUntil = 0;
        form._cts = null;
        return (low, alerts);
    }

    internal static void CheckAlerts()
    {
        foreach (var (name, recast, miss, length) in new[]
        {
            ("持續攻擊", 0, 0, 1), ("每 60 秒補放", 60, 0, 1), ("每 90 秒補放", 90, 0, 1),
            ("每 60 秒漏讀一筆", 0, 60, 1), ("每 60 秒漏讀 8 秒", 0, 60, 8), ("補放加漏讀", 60, 45, 2),
        })
        {
            var (low, alerts) = Simulate(recast, miss, length);
            Check(low > 1500 && alerts == 1, $"{name}，提醒 {low} 秒，響鈴 {alerts} 次");
        }
        var longGap = Simulate(0, 60, 15);
        Check(longGap.Low == 0, "每 60 秒缺讀 15 秒，會重新觀察而不提醒");

        // 第 120 秒漏讀，恢復後確認達標：不誤報，差額只計一次。
        var session = new ExpSession();
        for (int i = 0; i < 119; i++) Check2(!session.Add(0, 120, 1, true));
        session.Skip(1);
        Check(!session.Low && !session.Add(500, 120, 1, true) && session.Total == 500 && session.Seconds == 121,
            "第 120 秒漏讀，恢復達標不誤報");

        var limit = new ExpSession();
        for (int i = 0; i < 119; i++) limit.Add(0, 120, 30000, true);
        Check(limit.Add(29999, 120, 30000, true), "累積 29,999 低於 30,000 時提醒");
        limit = new ExpSession();
        for (int i = 0; i < 119; i++) limit.Add(0, 120, 30000, true);
        Check(!limit.Add(30000, 120, 30000, true), "剛好 30,000 不提醒");

        using var form = new Form1();
        form.currentTemplate = 1;
        form.sound.Checked = false;
        form.expNotify.Checked = true;
        form.expPeriod.Value = 10;
        using var cts = new CancellationTokenSource();
        form._cts = cts;
        form._attackDown = true;
        long begin = Now - 20000;
        void Read(int t, long value) => form.AcceptExp(new ExpReading(value, 4287), begin + t * 1000L);
        for (int t = 1; t <= 20; t++) Read(t, 119765647);
        Check(form.exp.Low, "低於門檻時進入提醒");
        long total = form.exp.Seconds;
        form.WatchExpAlert();
        Check(form.exp.Low, "攻擊中且讀值正常時不重設");
        form._paused = true;
        form.WatchExpAlert();
        Check(!form.exp.Low && form.exp.Seconds == total, "暫停後重新觀察，統計保留");
        form._paused = false;
        for (int t = 21; t <= 29; t++) Read(t, 119765647);
        Check(!form.exp.Low, "恢復後未滿觀察時間不提醒");
        Read(30, 119765647);
        Check(form.exp.Low, "恢復後滿觀察時間再提醒");
        form._cts = null;
        form._attackDown = false;
        form.WatchExpAlert();
        Check(!form.exp.Low, "停止 Set 1 後重新觀察");
    }

    private static void Check2(bool ok) { if (!ok) throw new Exception("FAILED early alert"); }

    private sealed class QuietWindow : Form { protected override bool ShowWithoutActivation => true; }

    internal static void CheckMonitorStart()
    {
        using var form = new Form1();
        using var game = new QuietWindow { Text = "MapleStory test", Size = new Size(220, 100), ShowInTaskbar = false };
        game.Show();
        using var self = Process.GetCurrentProcess();
        form.sound.Checked = false;
        form.txtWindowTitle.Text = "MapleStory test";
        form.hpKey.SelectedItem = "Insert";
        form.cmbMpPotionKey.Items.Add("Page Down");
        form.cmbMpPotionKey.SelectedIndex = -1;
        form.hpPoll.Value = form.mpPoll.Value = 5000;
        form.startHp.Checked = form.startMp.Checked = true;
        form.startSkills.Checked = false;
        void Pump() { for (int i = 0; i < 30; i++) { Application.DoEvents(); Thread.Sleep(5); } }

        Check(form.BindTarget(game.Handle, (uint)self.Id, self.StartTime), "綁定測試視窗");
        Check(form.TargetReady() && form._hpCts == null && form._mpMonitorCts == null, "選取視窗不會開啟監控");
        form.btnStart_Click(form, EventArgs.Empty);
        Check(form._hpCts != null, "按開始會開啟已勾選的 HP 監控");
        Check(form._mpMonitorCts == null && form._skillCts == null, "未指定按鍵的 MP、未勾選的技能不會開啟");
        Check(form._lastAction.Contains("已開啟 HP") && form._lastAction.Contains("未開啟 MP（未指定按鍵）"), "狀態列顯示結果與原因");
        var first = form._hpCts;
        form.StartSelectedMonitors();
        Check(ReferenceEquals(first, form._hpCts), "已在執行的監控不會重複啟動");
        form.ExecuteEmergencyStop();
        Pump();
        Check(form._cts == null && form._hpCts == null, "F11 停止模式與監控");
        form.TargetReady();
        Pump();
        Check(form._hpCts == null, "F11 後不會自動恢復");
        game.Close();
    }
}
