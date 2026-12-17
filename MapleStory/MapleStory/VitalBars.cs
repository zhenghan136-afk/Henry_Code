namespace MapleStory;

public partial class Form1
{
    private sealed record Bar(Rectangle Area, Size Client, float Hue, float Saturation);
    private Bar? _hp;
    private CancellationTokenSource? _hpCts;
    private readonly CheckBox hpEnabled = Toggle("啟用自動補血"), showHp = Toggle("顯示 HP", true),
        startHp = Toggle("啟動助手時開啟 HP 監控"), hpWarn = Toggle("連續補血未回升時提醒", true);
    private readonly NumericUpDown hpPercent = Number(50, 1, 100), hpPoll = Number(200,100,5000), hpCooldown = Number(500,100,10000);
    private readonly ComboBox hpKey = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly Label hpStatus = new() { Text = "HP 尚未校準" };
    private readonly ProgressBar hpBar = new();
    private readonly Button hpCalibrate = new() { Text = "校準 HP 範圍" };
    private bool _hpStale, _hpMuted;

    // HP 與 MP 共用同一頁、同一套欄位排列，左右對照設定；右側一欄是合併後的狀態浮窗。
    private void BuildVitalsPage(Control page)
    {
        const int width = 290;
        hpKey.Items.AddRange(PotionKeyMap.Keys.Cast<object>().ToArray());
        chkMpMonitor.Text = "啟用自動補魔";

        void Column(int x, string title, Color accent, CheckBox enabled, ProgressBar bar,
            (string Caption, Control Input)[] fields, CheckBox warn, Button calibrate, Label status)
        {
            Caption(page, title, x, 12, width, true).ForeColor = accent;
            Put(page, enabled, x, 52, width);
            Put(page, bar, x, 92, width, 20);
            int y = 124;
            foreach (var (caption, input) in fields)
            {
                Caption(page, caption, x, y, 138);
                Put(page, input, x + 140, y + 2, width - 140);
                y += 42;
            }
            Put(page, warn, x, y + 2, width);
            Put(page, calibrate, x, y + 42, width, 40);
            Put(page, status, x, y + 88, width, 60);
        }

        Column(20, "HP  ·  自動補血", Color.FromArgb(196, 36, 52), hpEnabled, hpBar,
            new (string, Control)[] { ("補血低於 (%)", hpPercent), ("補血按鍵", hpKey), ("偵測間隔 (ms)", hpPoll), ("補血冷卻 (ms)", hpCooldown) },
            hpWarn, hpCalibrate, hpStatus);
        Column(335, "MP  ·  自動補魔", Blue, chkMpMonitor, mpBar,
            new (string, Control)[] { ("補魔低於 (%)", numMpThreshold), ("補魔按鍵", cmbMpPotionKey), ("偵測間隔 (ms)", mpPoll), ("補魔冷卻 (ms)", mpCooldown) },
            potionWarning, btnCalibrateMp, lblMpStatus);
        hpCalibrate.Click += async (_, _) => await Calibrate(true);
        hpEnabled.CheckedChanged += async (_, _) => await ChangeMonitor(true);

        const int ox = 650;
        Caption(page, "狀態浮窗", ox, 12, width, true);
        Put(page, showHp, ox, 52, width);
        Put(page, showMp, ox, 92, width);
        Put(page, chkOverlay, ox, 132, width);
        Put(page, new Label { Text = "技能警報依「技能監控」頁的「浮動提醒」顯示在同一個浮窗。", ForeColor = Color.DimGray }, ox, 170, width, 48);
        Put(page, lockOverlay, ox, 228, width, 40);
        lockOverlay.Click += (_, _) => ToggleOverlayLock();
        ActionButton(page, "重設浮窗位置", ox, 276, width, (_, _) => ResetOverlayPosition());
        Put(page, new Label
        {
            Text = "HP、MP、Set 3 倒數與警報合併在同一個浮窗，依啟用項目自動增減行數，格式為「目前 / 門檻」。" +
                   "解鎖時可直接拖曳，位置自動儲存；鎖定後滑鼠點擊會穿透到遊戲。\n校準前請先補滿再框選紅色 / 藍色橫條。",
            ForeColor = Color.DimGray
        }, ox, 322, width, 130);
        RefreshOverlay();
    }

    // 先擷取遊戲畫面，再從使用者實際看到的同一幀取樣。
    private async Task<(Bitmap Image, Rectangle Area, Size Client)?> SelectSnapshot(string title)
    {
        if (_selecting || _closing) return null;
        RefreshWindowKeyword();
        var hwnd = FindGameWindow();
        if (hwnd == IntPtr.Zero) throw new InvalidOperationException("找不到遊戲視窗，請檢查標題關鍵字。");
        var previous = WindowState;
        _selecting = true;
        try
        {
            WindowState = FormWindowState.Minimized;
            SetForegroundWindow(hwnd);
            await Task.Delay(500);
            if (_closing) return null;
            var bounds = GetGameClientScreenRect(hwnd);
            if (GetForegroundWindow() != hwnd || bounds.Width < 16 || bounds.Height < 16)
                throw new InvalidOperationException("請先切回遊戲，確認視窗未最小化後再試。");
            using var snapshot = CaptureStrip(bounds);
            using var selector = new RegionSelectorForm(bounds, snapshot) { Text = title };
            if (selector.ShowDialog() != DialogResult.OK || _closing) return null;
            var area = selector.SelectedRectangle;
            if (area.Width < 9 || area.Height < 2 || !new Rectangle(Point.Empty,snapshot.Size).Contains(area) || (long)area.Width*area.Height > 600000)
                throw new InvalidOperationException("框選範圍無效，請在遊戲畫面內重新拖曳。");
            return (snapshot.Clone(area, snapshot.PixelFormat), area, bounds.Size);
        }
        finally
        {
            _selecting = false;
            if (!_closing) { WindowState = previous; Activate(); }
            txtWindowTitle.Enabled = !HasActiveWork;
            FinishCloseIfIdle();
        }
    }

    private async Task Calibrate(bool hp)
    {
        string name = hp ? "HP" : "MP";
        var status = hp ? hpStatus : lblMpStatus;
        MessageBox.Show($"請先補滿 {name}，再拖曳框選{(hp ? "紅色" : "藍色")}橫條。按 Esc 取消並保留原設定。");
        try
        {
            if (await SelectSnapshot($"框選 {name}") is not { } picked) return;
            using var bmp = picked.Image;
            var bar = LearnBar(bmp, picked.Area.Location, picked.Client, hp);
            if (hp) _hp = bar;
            else
            {
                _mpBarRelativeRect = bar.Area;
                _mpCalibratedClientSize = bar.Client;
                _mpRefHue = bar.Hue;
                _mpRefSaturation = bar.Saturation;
                _mpBarCalibrated = true;
            }
            status.Text = $"{name} 校準成功  {bar.Area.Width} × {bar.Area.Height} px";
            ScheduleSave();
        }
        catch (Exception ex) { status.Text = ex.Message; MessageBox.Show(ex.Message); }
    }

    private static bool Matches(Color c, float hue, float saturation)
    {
        float delta = Math.Abs(c.GetHue() - hue);
        return Math.Min(delta,360-delta) <= 28 && c.GetSaturation() >= saturation*0.45f &&
            c.GetBrightness() is >= 0.12f and <= 0.97f;
    }

    private static Bar LearnBar(Bitmap bmp, Point origin, Size client, bool hp)
    {
        // 紅色色相會橫跨 0/360 度。即使框到兩條也只學習指定的顏色。
        double hue = 0, sat = 0;
        int count = 0;
        for (int y=0; y<bmp.Height; y++)
        for (int x=0; x<bmp.Width; x++)
        {
            var c = bmp.GetPixel(x,y);
            float h = c.GetHue();
            if (hp && h > 330) h -= 360;
            if (Math.Abs(h - (hp ? 0 : 205)) > 30 || c.GetSaturation() < .4 || c.GetBrightness() is < .15f or > .95f) continue;
            hue += h;
            sat += c.GetSaturation();
            count++;
        }
        if (count < 20) throw new InvalidOperationException(hp ? "找不到紅色 HP 條。" : "找不到藍色 MP 條。");
        float reference = (float)((hue/count+360)%360), saturation = (float)(sat/count);
        var rows = new int[bmp.Height];
        var cols = new int[bmp.Width];
        for (int y=0; y<bmp.Height; y++)
        for (int x=0; x<bmp.Width; x++)
            if (Matches(bmp.GetPixel(x,y),reference,saturation)) { rows[y]++; cols[x]++; }
        int minY = Math.Max(1,cols.Max()/3), minX = Math.Max(8,rows.Max()/3);
        int left = Array.FindIndex(cols,n=>n>=minY), right = Array.FindLastIndex(cols,n=>n>=minY);
        int top = Array.FindIndex(rows,n=>n>=minX), bottom = Array.FindLastIndex(rows,n=>n>=minX);
        if (top < 0 || bottom <= top || right-left < 8 || right-left < 2*(bottom-top))
            throw new InvalidOperationException("找不到完整橫條，請靠近血條重新框選。");
        return new Bar(new Rectangle(origin.X+left,origin.Y+top,right-left+1,bottom-top+1),client,reference,saturation);
    }

    private static double MeasureBar(Bitmap bmp, Bar bar)
    {
        for (int x=bmp.Width-1; x>=0; x--)
        {
            int count = 0;
            for (int y=0; y<bmp.Height; y++)
                if (Matches(bmp.GetPixel(x,y),bar.Hue,bar.Saturation)) count++;
            if (count >= Math.Max(1,bmp.Height/3)) return 100.0*(x+1)/bmp.Width;
        }
        return 0;
    }

    private async Task ChangeMonitor(bool hp)
    {
        var toggle = hp ? hpEnabled : chkMpMonitor;
        var active = hp ? _hpCts : _mpMonitorCts;
        if (!toggle.Checked)
        {
            if (active != null) { toggle.Enabled = false; active.Cancel(); }
            return;
        }
        if (active != null || _closing) return;
        var keyBox = hp ? hpKey : cmbMpPotionKey;
        var threshold = hp ? hpPercent : numMpThreshold;
        var calibrate = hp ? hpCalibrate : btnCalibrateMp;
        var status = hp ? hpStatus : lblMpStatus;
        string name = hp ? "HP" : "MP";
        Bar? bar = hp ? _hp : _mpBarCalibrated ? new Bar(_mpBarRelativeRect,_mpCalibratedClientSize,_mpRefHue,_mpRefSaturation) : null;
        if (bar == null || !PotionKeyMap.TryGetValue(keyBox.Text,out ushort key))
        {
            toggle.Checked = false;
            status.Text = bar == null ? $"請先校準 {name} 範圍。" : $"請選擇 {name} 藥水按鍵。";
            MessageBox.Show(status.Text);
            return;
        }
        RefreshWindowKeyword();
        using var cts = new CancellationTokenSource();
        if (hp) _hpCts = cts; else _mpMonitorCts = cts;
        keyBox.Enabled = threshold.Enabled = calibrate.Enabled = txtWindowTitle.Enabled = false;
        string stopped = $"{name} 監控已停止";
        status.Text = $"{name} 等待量測";
        try { await MonitorBar(hp, bar, key, (int)threshold.Value, cts.Token); }
        catch (OperationCanceledException) when (cts.IsCancellationRequested) { }
        catch (Exception ex) { stopped += "：" + ex.Message; }
        finally
        {
            if (hp) { _hpCts = null; _hpStale = _hpMuted = false; }
            else { _mpMonitorCts = null; ResetPotion(); }
            RefreshOverlay();
            toggle.Checked = false;
            toggle.Enabled = keyBox.Enabled = threshold.Enabled = calibrate.Enabled = true;
            txtWindowTitle.Enabled = !HasActiveWork;
            status.Text = stopped;
            FinishCloseIfIdle();
        }
    }

    private async Task MonitorBar(bool hp, Bar bar, ushort key, int threshold, CancellationToken token)
    {
        var status = hp ? hpStatus : lblMpStatus;
        var progress = hp ? hpBar : mpBar;
        string name = hp ? "HP" : "MP";
        double previous = -1;
        int unchanged = 0;
        while (true)
        {
            await Task.Delay((int)(hp ? hpPoll : mpPoll).Value,token);
            if (_selecting || !IsGameWindowActive(out var hwnd)) { status.Text = $"{name} 等待量測"; continue; }
            var bounds = GetGameClientScreenRect(hwnd);
            var area = bar.Area;
            area.Offset(bounds.Location);
            if (bounds.Size != bar.Client || !bounds.Contains(area)) { status.Text = $"{name} 尺寸不符，請停止後重新校準"; continue; }
            if (!VisibleArea(hwnd,area)) { status.Text = $"{name} 被遮蔽，已暫停"; continue; }
            double percent;
            try
            {
                double Read()
                {
                    using var bmp = CaptureStrip(area);
                    return MeasureBar(bmp,bar);
                }
                percent = await Task.Run(Read,token);
                // 避免遊戲重繪時短暫的空白畫面被當作血量或魔量耗盡。
                if (percent < threshold)
                {
                    await Task.Delay(55,token);
                    if (_selecting || hwnd != GetForegroundWindow() || bounds != GetGameClientScreenRect(hwnd)
                        || !VisibleArea(hwnd,area)) continue;
                    percent = await Task.Run(Read,token);
                }
            }
            catch (System.ComponentModel.Win32Exception ex) { status.Text = ex.Message; continue; }
            token.ThrowIfCancellationRequested();
            if (_selecting || hwnd != GetForegroundWindow() || bounds != GetGameClientScreenRect(hwnd) || !VisibleArea(hwnd,area)) continue;
            progress.Value = (int)Math.Round(percent);
            status.Text = $"目前 {name} {progress.Value}%";
            if (percent >= threshold)
            {
                if (hp) { previous = -1; unchanged = 0; _hpStale = _hpMuted = false; }
                else ResetPotion();
                continue;
            }
            await SendKeyHardwareAsync(key,token,hwnd);
            if (hp)
            {
                if (percent > previous) { unchanged = 0; _hpMuted = false; }
                else unchanged++;
                _hpStale = unchanged >= 3;
                previous = percent;
            }
            else CheckPotion(percent);
            await Task.Delay((int)(hp ? hpCooldown : mpCooldown).Value,token);
        }
    }
}
