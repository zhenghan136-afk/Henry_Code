using System.Diagnostics;

namespace MapleStory;

// Each entry is one full active second. Pausing keeps the statistics but
// starts a new uninterrupted observation period for the low-EXP alert.
internal sealed class ExpSession
{
    private readonly long[] totals = new long[86401];
    public long Seconds { get; private set; }
    public long Total => totals[Seconds % totals.Length];
    public long Gain(int seconds) => Total - totals[Math.Max(0, Seconds - seconds) % totals.Length];
    public long Estimate(int sample, int horizon) => Seconds == 0 ? 0 :
        (long)Math.Round(Gain(sample) * (double)horizon / Math.Min(Seconds, sample));
    public bool Low { get; private set; }
    private long since;
    public void RestartAlert() { since = Seconds; Low = false; }
    // 短暫讀不到的秒數照常計入時間，但不判斷門檻，等下一筆有效讀值再決定。
    public void Skip(int seconds)
    {
        for (; seconds > 0; seconds--)
        {
            long total = Total;
            Seconds++;
            totals[Seconds % totals.Length] = total;
        }
    }
    public bool Add(int value, int period, int minimum, bool enabled)
    {
        long next = Total + value;
        Seconds++;
        totals[Seconds % totals.Length] = next;
        bool wasLow = Low;
        Low = enabled && Seconds - since >= period && Gain(period) < minimum;
        return Low && !wasLow;
    }
}

public partial class Form1
{
    private ExpSession exp = new();
    private readonly Stopwatch expClock = new();
    private readonly NumericUpDown expRate = Number(2500, 0, 100000000),
        expPeriod = Number(120, 1, 86400), expMinimum = Number(1, 1, int.MaxValue);
    private readonly CheckBox expNotify = Toggle("低經驗提醒"), expFloat = Toggle("顯示經驗浮窗");
    private readonly Label[] expValues = new Label[6];
    private readonly Label expStatus = new(), expProgress = new();
    private readonly Panel expBar = new() { BackColor = Color.FromArgb(59, 60, 77) };
    private readonly Label expFill = new() { BackColor = Color.Turquoise };
    private Button expStart = null!;
    private ExpWindow? expWindow;
    private static readonly Color ExpBlue = Color.FromArgb(100, 206, 255);

    private void BuildExperience(TabPage page)
    {
        page.UseVisualStyleBackColor = false;
        page.BackColor = Color.FromArgb(19, 20, 32);
        page.ForeColor = Color.White;
        Put(page, expStatus, 0, 0, 964, 40);
        expStatus.TextAlign = ContentAlignment.MiddleCenter;
        var rateLabel = Caption(page, "每秒模擬 EXP", 22, 53, 125);
        Put(page, useGameExp, 22, 406, 180);
        var select = ActionButton(page, "框選 EXP", 22, 50, 128, async (_,_) => await SelectExp());
        var auto = ActionButton(page, "自動定位", 161, 50, 130, (_,_) =>
        {
            expArea = Rectangle.Empty;
            expClient = Size.Empty;
            ResetExperience();
            ScheduleSave();
        });
        void SwitchSource()
        {
            select.Visible = auto.Visible = useGameExp.Checked;
            expRate.Visible = rateLabel.Visible = !useGameExp.Checked;
            attackOnly.Enabled = useGameExp.Checked;
            ResetExperience();
        }
        useGameExp.CheckedChanged += (_,_) => SwitchSource();
        Put(page, expRate, 150, 56, 142);
        expStart = ActionButton(page, "開始模擬", 315, 50, 145, (_, _) =>
        {
            if (expClock.IsRunning) PauseExperience();
            else
            {
                if (useGameExp.Checked && !TargetReady())
                {
                    expStatus.Text = "請還原遊戲或按本頁「選取視窗」";
                    return;
                }
                expClock.Start();
                RenderExperience();
            }
        });
        var reset = ActionButton(page, "重新計算", 472, 50, 122, RestartExperience);
        foreach (var button in new[] { expStart, reset })
        {
            button.BackColor = Color.FromArgb(25, 94, 156);
            button.ForeColor = Color.White;
            button.Height = 40;
        }
        Put(page, expFloat, 610, 53, 180);
        ActionButton(page, "重設浮窗位置", 800, 51, 141, (_, _) =>
        {
            expFloat.Checked = true;
            expWindow?.Place(Screen.FromControl(this).WorkingArea);
        });
        string[] names = ["EXP／分", "統計時間", "總累積 EXP", "近 10 分累積", "預估 10 分", "預估 60 分"];
        for (int i = 0; i < names.Length; i++)
        {
            var card = Put(page, new Panel { BackColor = Color.FromArgb(38, 39, 58) },
                21 + i % 3 * 312, 104 + i / 3 * 101, 298, 90);
            var title = Caption(card, names[i], 0, 6, 298);
            title.TextAlign = ContentAlignment.MiddleCenter;
            title.ForeColor = Color.FromArgb(186, 193, 215);
            var value = expValues[i] = Put(card, new Label(), 0, 36, 298, 46);
            value.Font = new Font(Font.FontFamily, 16, FontStyle.Bold);
            value.TextAlign = ContentAlignment.MiddleCenter;
            value.ForeColor = i == 1 ? Color.White : ExpBlue;
        }
        Put(page, expProgress, 22, 303, 930);
        Put(page, expBar, 22, 340, 920, 10);
        Put(expBar, expFill, 0, 0, 0, 10);
        Put(page, expNotify, 22, 367, 155);
        Put(page, attackOnly, 799, 367, 158);
        attackOnly.CheckedChanged += (_,_) => exp.RestartAlert();
        Caption(page, "觀察秒數", 192, 367, 95);
        Put(page, expPeriod, 288, 370, 114);
        Caption(page, "最低累積 EXP", 438, 367, 141);
        Put(page, expMinimum, 582, 370, 183);
        Put(page, expHint, 212, 406, 444);
        ActionButton(page, "選取視窗", 665, 406, 130, (sender, _) => ChooseTarget((Button)sender!));
        ActionButton(page, "重置", 810, 406, 130, (_, _) => ResetExperience());
        expHint.ForeColor = Color.LightSteelBlue;
        foreach (var number in new[] { expRate, expPeriod, expMinimum }) number.ThousandsSeparator = true;
        void Changed(object? sender, EventArgs args) { exp.RestartAlert(); RenderExperience(); }
        expNotify.CheckedChanged += Changed;
        expPeriod.ValueChanged += Changed;
        expMinimum.ValueChanged += Changed;
        expFloat.CheckedChanged += (_, _) => RenderExperience();
        pulse.Tick += (_, _) => TickExperience();
        FormClosed += (_, _) => expWindow?.Dispose();
        SwitchSource();
    }

    private void RestartExperience(object? sender, EventArgs e)
    {
        if (_closing || _selecting) return;
        if (useGameExp.Checked && !TargetReady())
        {
            expStatus.Text = "尚未選取可用視窗，已保留原統計";
            expWindow?.ShowTargetError();
            return;
        }
        ResetExperience();
        expClock.Start();
        RenderExperience();
    }

    private void TickExperience()
    {
        if (expWindow is { IsDisposed: false } && expFloat.Checked && !_closing)
            expWindow.Visible = !_selecting;
        if (useGameExp.Checked) { if (expClock.IsRunning) { WatchExpAlert(); SampleGameExp(); } return; }
        if (!expClock.IsRunning || expClock.ElapsedMilliseconds / 1000 <= exp.Seconds) return;
        long end = expClock.ElapsedMilliseconds / 1000;
        while (exp.Seconds < end)
            if (exp.Add((int)expRate.Value, (int)expPeriod.Value, (int)expMinimum.Value, expNotify.Checked)
                && sound.Checked) PlayWarning();
        RenderExperience();
    }

    private void PauseExperience()
    {
        if (!useGameExp.Checked) TickExperience();
        expClock.Stop();
        InterruptExp("");
        RenderExperience();
    }

    private void RenderExperience()
    {
        string state = expClock.IsRunning ? "進行中" : exp.Seconds == 0 ? "待機" : "已暫停";
        bool live = useGameExp.Checked;
        expStart.Text = expClock.IsRunning ? "暫停" : exp.Seconds > 0 ? "繼續" : live ? "開始統計" : "開始模擬";
        expHint.Text = "重新計算會清零並開始，重置會清零並停止。";
        expStatus.BackColor = exp.Low ? Color.Firebrick : Color.FromArgb(42, 83, 119);
        expStatus.Text = exp.Low
            ? $"{(live ? "經驗提醒" : "模擬提醒")}　近 {expPeriod.Value} 秒增加 {exp.Gain((int)expPeriod.Value):N0} EXP，低於 {expMinimum.Value:N0} EXP"
            : live ? $"遊戲讀值 · {state}　{LiveStatus()}" : $"模擬模式 · {state}　僅使用下方輸入的數值，未讀取遊戲畫面";
        long t = exp.Seconds;
        string Value(long n) => t == 0 ? "—" : n.ToString("N0");
        string[] values = [Value(exp.Estimate(60, 60)), $"{t / 3600:00}:{t / 60 % 60:00}:{t % 60:00}",
            Value(exp.Total), Value(exp.Gain(600)), Value(exp.Estimate(600, 600)), Value(exp.Estimate(600, 3600))];
        for (int i = 0; i < values.Length; i++) expValues[i].Text = values[i];
        int sampled = (int)Math.Min(600, t);
        expFill.Width = expBar.Width * sampled / 600;
        int percent = sampled / 6;
        expProgress.Text = $"10 分鐘取樣   {percent}%　 ·　" + (t < 600 ? "依目前取樣時間推估" : "每秒更新最近 10 分鐘");
        if (!expFloat.Checked || _closing) { expWindow?.Hide(); return; }
        if (expWindow == null || expWindow.IsDisposed)
        {
            expWindow = new ExpWindow(RestartExperience);
            expWindow.SetReading(live, previousExp, retryExp);
            expWindow.Place(Screen.FromControl(this).WorkingArea);
            if (expPosition is Point p && Screen.AllScreens.Any(s=>s.WorkingArea.Contains(new Rectangle(p,expWindow.Size))))
                expWindow.Location = p;
            expWindow.LocationChanged += (_,_) => { expPosition = expWindow.Location; ScheduleSave(); };
            expWindow.FormClosed += (_, _) => expFloat.Checked = false;
        }
        expWindow.UpdateData(values, percent, exp.Low ? "低於門檻" : live && expClock.IsRunning && previousExp == null ? "等待讀值" : state, exp.Low, live);
        expWindow.SetReading(live, previousExp, retryExp);
        if (!_selecting && !expWindow.Visible) expWindow.Show();
    }

    private sealed class ExpWindow : Form
    {
        private readonly Label[] numbers = new Label[4];
        private readonly Label note = new(), fill = new(), reading = new();
        private readonly Panel track = new();
        protected override bool ShowWithoutActivation => true;
        protected override CreateParams CreateParams
        {
            get { var p = base.CreateParams; p.ExStyle |= 0x08000080; return p; }
        }
        private readonly Button restart;
        public void ShowTargetError() => reading.Text = "請先選取遊戲，已保留統計";

        public ExpWindow(EventHandler onRestart)
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            BackColor = Color.FromArgb(30, 31, 44);
            ForeColor = Color.White;
            Font = new Font("Microsoft JhengHei UI", 10.5f);
            AutoScaleMode = AutoScaleMode.None;
            ClientSize = new Size(330, 192);
            string[] labels = ["統計時間", "EXP／分", "預估 10 分", "近 10 分累積"];
            for (int i = 0; i < 4; i++)
            {
                Caption(this, labels[i], 18, 7 + i * 31, 110);
                var n = numbers[i] = Put(this, new Label(), 130, 7 + i * 31, 182);
                n.TextAlign = ContentAlignment.MiddleRight;
                n.ForeColor = ExpBlue;
            }
            Put(this, track, 18, 139, 294, 8);
            track.BackColor = Color.FromArgb(59, 60, 77);
            Put(track, fill, 0, 0, 0, 8);
            fill.BackColor = Color.Turquoise;
            Put(this, note, 18, 153, 202);
            note.TextAlign = ContentAlignment.MiddleLeft;
            restart = ActionButton(this, "重新計算", 222, 155, 90, onRestart);
            restart.Height = 30;
            restart.TabStop = false;
            restart.BackColor = Color.FromArgb(25, 94, 156);
            restart.ForeColor = Color.White;
            Put(this, reading, 8, 187, 314, 32);
            reading.TextAlign = ContentAlignment.MiddleCenter;
            Scale(new SizeF(DeviceDpi / 96f, DeviceDpi / 96f));
        }
        public void SetReading(bool live, ExpReading? sample, bool retry)
        {
            reading.Text = retry ? "讀值待確認" : sample?.ToString() ?? "等待有效讀值";
            reading.Visible = live;
            ClientSize = new Size(ClientSize.Width, (int)((live ? 225 : 192) * DeviceDpi / 96f));
        }
        public void Place(Rectangle area) => Location = new Point(area.Right - Width - 24, area.Top + 60);
        public void UpdateData(string[] values, int percent, string state, bool low, bool live)
        {
            int[] order = [1, 0, 4, 3];
            for (int i = 0; i < 4; i++) numbers[i].Text = values[order[i]];
            fill.Width = track.Width * percent / 100;
            note.Text = $"{(live ? "遊戲" : "模擬")} · {state}　取樣 {percent}%";
            note.ForeColor = low ? Color.OrangeRed : Color.LightSteelBlue;
        }
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x21) { m.Result = (IntPtr)3; return; } // MA_NOACTIVATE
            if (m.Msg == 0x84)
            {
                var point = PointToClient(new Point(unchecked((int)m.LParam.ToInt64())));
                m.Result = (IntPtr)(restart != null && restart.Bounds.Contains(point) ? 1 : 2);
                return;
            }
            base.WndProc(ref m);
        }
    }
}
