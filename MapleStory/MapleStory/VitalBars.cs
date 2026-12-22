namespace MapleStory;

public partial class Form1
{
    private sealed record Bar(Rectangle Area, Size Client, float Hue, float Saturation);
    private Bar? _hp;
    private CancellationTokenSource? _hpCts;
    private readonly CheckBox hpEnabled = Toggle("啟用自動補血"), showHp = Toggle("顯示 HP", true),
        startHp = Toggle("按「開始」時開啟 HP 監控"), hpWarn = Toggle("補血 3 次未回升時響鈴", true);
    private readonly NumericUpDown hpPercent = Number(50, 1, 100), hpPoll = Number(200,100,5000), hpCooldown = Number(500,100,10000);
    private readonly ComboBox hpKey = new BindingCombo() { DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly Label hpStatus = new() { Text = "HP 尚未校準" };
    private readonly ProgressBar hpBar = new();
    private readonly Button hpCalibrate = new() { Text = "校準 HP 範圍" };
    private readonly Button scanBoth = new() { Text = "掃描遊戲視窗（HP + MP）" }, pickBoth = new() { Text = "一起框選 HP + MP" };
    private readonly SupplyResult _hpResult = new(), _mpResult = new();
    private readonly MpEmptyGuard _mpGuard = new();
    private readonly Queue<string> supplyHistory = new();

    private void RecordSupply(string text)
    {
        if (supplyHistory.Count >= 200) supplyHistory.Dequeue();
        supplyHistory.Enqueue($"{DateTime.Now:HH:mm:ss.fff}  {text}");
    }

    // 每次成功送鍵只等待一次有效讀值；失焦、遮蔽及截圖失敗不計次。
    private sealed class SupplyResult
    {
        private double? _before;
        public int Failures { get; private set; }
        public void Reset()
        {
            _before = null;
            Failures = 0;
        }
        public void Sent(double percent) => _before = percent;
        public bool Observe(double percent, int threshold)
        {
            if (percent >= threshold || (_before.HasValue && percent > _before.Value))
            {
                Reset();
                return false;
            }
            if (!_before.HasValue) return false;
            _before = null;
            return ++Failures == 3;
        }
    }

    private void BuildVitalsPage(Control home, Control page)
    {
        hpKey.Items.AddRange(PotionKeyMap.Keys.Cast<object>().ToArray());
        chkMpMonitor.Text = "啟用自動補魔";
        void Column(int x, CheckBox enabled, ProgressBar bar, Label reading, params Control[] inputs)
        {
            Put(home, enabled, x, 5, 160);
            Put(home, reading, x + 164, 5, 115);
            Put(home, bar, x, 41, 274, 14);
            string[] names = { "低於 (%)", "補給按鍵", "偵測間隔 (ms)", "補給冷卻 (ms)" };
            for (int i = 0; i < inputs.Length; i++)
            {
                Caption(home, names[i], x, 61 + 40*i, 125);
                Put(home, inputs[i], x + 126, 63 + 40*i, 148);
            }
        }
        Column(370, hpEnabled, homeHpBar, homeHpText, hpPercent, hpKey, hpPoll, hpCooldown);
        Column(666, chkMpMonitor, homeMpBar, homeMpText, numMpThreshold, cmbMpPotionKey, mpPoll, mpCooldown);
        // Main-page shortcuts mirror the effective visibility, including the master switch.
        var hpQuick = Put(home, Toggle("顯示 HP 浮窗"), 370, 221, 274);
        var mpQuick = Put(home, Toggle("顯示 MP 浮窗"), 666, 221, 274);
        void SyncVisibility()
        {
            hpQuick.Checked = showVitals.Checked && showHp.Checked;
            mpQuick.Checked = showVitals.Checked && showMp.Checked;
        }
        void UpdateVisibility(object? sender, EventArgs args)
        {
            bool hp = hpQuick.Checked, mp = mpQuick.Checked;
            showHp.Checked = hp;
            showMp.Checked = mp;
            showVitals.Checked = true;
            _previewUntil = 0;
            RefreshOverlay();
        }
        hpQuick.Click += UpdateVisibility;
        mpQuick.Click += UpdateVisibility;
        foreach (var option in new[] { showVitals, showHp, showMp })
            option.CheckedChanged += (_, _) => SyncVisibility();
        SyncVisibility();
        Caption(page, "HP / MP 校準", 350, 10, 300, true);
        Put(page, scanBoth, 350, 52, 290);
        Put(page, pickBoth, 654, 52, 285);
        Put(page, hpCalibrate, 350, 95, 290);
        Put(page, btnCalibrateMp, 654, 95, 285);
        Put(page, hpStatus, 350, 132, 290, 64);
        Put(page, lblMpStatus, 654, 132, 285, 64);
        Put(page, hpWarn, 350, 200, 290);
        Put(page, potionWarning, 654, 200, 285);
        Caption(page, "狀態浮窗", 350, 248, 250, true);
        Put(page, showVitals, 654, 248, 285);
        showVitals.CheckedChanged += (_, _) =>
        {
            showHp.Enabled = showMp.Enabled = showVitals.Checked;
            _previewUntil = 0;
            if (!_loading) RefreshOverlay();
        };
        Put(page, showHp, 350, 288, 145);
        Put(page, showMp, 500, 288, 145);
        Put(page, chkOverlay, 654, 288, 285);
        Put(page, lockOverlay, 350, 333, 290);
        ActionButton(page, "重設浮窗位置", 654, 333, 285, (_, _) => ResetOverlayPosition());
        Put(page, previewOverlay, 350, 376, 290);
        previewOverlay.Click += (_, _) => ToggleOverlayPreview();
        Caption(page, "勾選即顯示，不會啟動補藥", 654, 376, 186);
        ActionButton(page, "補藥紀錄", 846, 376, 93, (_, _) =>
            ShowHistory("本次補藥紀錄（回升可能來自寵物補藥或自然恢復）", supplyHistory));
        hpCalibrate.Click += async (_, _) => await Calibrate(true);
        hpEnabled.CheckedChanged += async (_, _) => await ChangeMonitor(true);
        scanBoth.Click += async (_, _) => await CalibratePair(true);
        pickBoth.Click += async (_, _) => await CalibratePair(false);
        lockOverlay.Click += (_, _) => ToggleOverlayLock();
        RefreshOverlay();
    }

    // 先擷取遊戲畫面，再從使用者實際看到的同一幀取樣。
    private async Task<(Bitmap Image, Rectangle Area, Size Client)?> SelectSnapshot(string title, bool whole = false, bool pair = false)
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
            if (whole) return (CaptureStrip(bounds), new Rectangle(Point.Empty, bounds.Size), bounds.Size);
            using var snapshot = CaptureStrip(bounds);
            using var selector = new RegionSelectorForm(bounds, snapshot) { Text = title };
            if (selector.ShowDialog() != DialogResult.OK || _closing) return null;
            var area = selector.SelectedRectangle;
            if (area.Width < 9 || area.Height < 2 || !new Rectangle(Point.Empty,snapshot.Size).Contains(area) || !pair && (long)area.Width*area.Height > 600000)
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

    // 完全找不到填滿色時回傳 null：多半是過圖黑屏、介面隱藏或角色死亡，補給鍵按了也沒用。
    // 只要還有一格血，最左側就會有填滿行，所以低血量仍能正常讀到。
    private static double? MeasureBar(Bitmap bmp, Bar bar)
    {
        for (int x=bmp.Width-1; x>=0; x--)
        {
            int count = 0;
            for (int y=0; y<bmp.Height; y++)
                if (Matches(bmp.GetPixel(x,y),bar.Hue,bar.Saturation)) count++;
            if (count >= Math.Max(1,bmp.Height/3)) return 100.0*(x+1)/bmp.Width;
        }
        return null;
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
        if (!TargetReady()) { toggle.Checked = false; return; }
        var keyBox = hp ? hpKey : cmbMpPotionKey;
        var threshold = hp ? hpPercent : numMpThreshold;
        var calibrate = hp ? hpCalibrate : btnCalibrateMp;
        var status = hp ? hpStatus : lblMpStatus;
        string name = hp ? "HP" : "MP";
        if (!PotionKeyMap.TryGetValue(keyBox.Text,out ushort key))
        {
            toggle.Checked = false;
            status.Text = $"請選擇 {name} 藥水按鍵。";
            MessageBox.Show(status.Text);
            return;
        }
        RefreshWindowKeyword();
        using var cts = new CancellationTokenSource();
        var result = hp ? _hpResult : _mpResult;
        result.Reset();
        if (!hp) _mpGuard.Reset();
        if (hp) _hpCts = cts; else _mpMonitorCts = cts;
        scanBoth.Enabled = pickBoth.Enabled = calibrate.Enabled = txtWindowTitle.Enabled = false;
        string stopped = $"{name} 監控已停止";
        status.Text = $"{name} 等待量測";
        try { await MonitorBar(hp, key, (int)threshold.Value, cts.Token); }
        catch (OperationCanceledException) when (cts.IsCancellationRequested) { }
        catch (Exception ex) { stopped += "（異常）：" + ex.Message; if (sound.Checked) PlayWarning(); }
        finally
        {
            if (hp) _hpCts = null;
            else { _mpMonitorCts = null; _mpGuard.Reset(); }
            result.Reset();
            scanBoth.Enabled = pickBoth.Enabled = _hpCts == null && _mpMonitorCts == null;
            RefreshAlarm();
            toggle.Checked = false;
            toggle.Enabled = calibrate.Enabled = true;
            RefreshOverlay();
            txtWindowTitle.Enabled = !HasActiveWork;
            status.Text = stopped;
            FinishCloseIfIdle();
        }
    }

    private async Task MonitorBar(bool hp, ushort key, int threshold, CancellationToken token)
    {
        var status = hp ? hpStatus : lblMpStatus;
        var progress = hp ? hpBar : mpBar;
        string name = hp ? "HP" : "MP";
        var result = hp ? _hpResult : _mpResult;
        string last = "";
        double? before = null;

        string sentTime = "";
        bool frameSeen = false;
        Bar? frameOf = null;
        int sends = 0;
        void Interrupt(string message)
        {
            before = null;
            last = "";
            result.Reset();
            status.Text = message;
        }
        void Show(string message) => status.Text = message + last;
        while (true)
        {
            await Task.Delay((int)(hp ? hpPoll : mpPoll).Value,token);
            var binding = (hp ? hpKey : cmbMpPotionKey).Text;
            if (!PotionKeyMap.TryGetValue(binding, out ushort nextKey)) return;
            int nextThreshold = (int)(hp ? hpPercent : numMpThreshold).Value;
            if (key != nextKey || threshold != nextThreshold)
            {
                Interrupt($"{name} 設定已變更");
                if (!hp) _mpGuard.Reset();
            }
            key = nextKey;
            threshold = nextThreshold;
            if (_selecting || !IsGameWindowActive(out var hwnd)) { Interrupt($"{name} 等待量測"); continue; }
            var bounds = GetGameClientScreenRect(hwnd);
            var bar = SavedBar(hp);
            if (bar == null || bounds.Size != bar.Client)
            {
                Interrupt($"{name} 等待辨識，請保持兩條白框可見");
                await AutoScan(hwnd, bounds, token);
                continue;
            }
            var area = bar.Area;
            area.Offset(bounds.Location);
            if (bounds.Size != bar.Client || !bounds.Contains(area)) { Interrupt($"{name} 尺寸不符，請停止後重新校準"); continue; }
            if (!VisibleArea(hwnd,area)) { Interrupt($"{name} 被遮蔽，已暫停"); continue; }
            if (frameOf != bar) { frameOf = bar; frameSeen = false; }
            double? reading;
            bool hpReadable = false, frameLost = false;
            try
            {
                double? Read()
                {
                    using var bmp = CaptureStrip(area);
                    return MeasureBar(bmp,bar);
                }
                // MP 沒有顏色時，立刻確認 HP 條是否讀得到。HP 校準不符或被遮住都視為無法判斷。
                bool HpReadable()
                {
                    if (_hp is not { } other || other.Client != bounds.Size) return false;
                    var hpArea = other.Area;
                    hpArea.Offset(bounds.Location);
                    if (!bounds.Contains(hpArea) || !VisibleArea(hwnd,hpArea)) return false;
                    using var bmp = CaptureStrip(hpArea);
                    return MeasureBar(bmp,other) is not null;
                }
                bool FrameVisible()
                {
                    int margin = MpEmptyGuard.FrameMargin(area);
                    var outer = Rectangle.Inflate(area,0,margin);
                    if (!bounds.Contains(outer)) return false;
                    using var bmp = CaptureStrip(outer);
                    return MpEmptyGuard.HasFrame(bmp,margin);
                }
                reading = await Task.Run(Read,token);
                bool hpFirst = !hp && reading is null && await Task.Run(HpReadable,token);
                // 避免遊戲重繪時短暫的空白畫面被當作血量或魔量耗盡。
                if (reading is null) Interrupt($"{name} 等待重新量測");
                if (reading is null || reading < threshold)
                {
                    await Task.Delay(55,token);
                    if (_selecting || hwnd != GetForegroundWindow() || bounds != GetGameClientScreenRect(hwnd)
                        || !VisibleArea(hwnd,area)) { Interrupt($"{name} 量測中斷"); continue; }
                    reading = await Task.Run(Read,token);
                }
                if (!hp && reading is null)
                {
                    // 前後兩次都沒有 MP 顏色、HP 都讀得到，才視為見底。
                    hpReadable = hpFirst && await Task.Run(HpReadable,token);
                    frameLost = frameSeen && !await Task.Run(FrameVisible,token);
                }
                else if (!hp && !frameSeen) frameSeen = await Task.Run(FrameVisible,token);
            }
            catch (System.ComponentModel.Win32Exception ex) { Interrupt(ex.Message); continue; }
            token.ThrowIfCancellationRequested();
            if (_selecting || hwnd != GetForegroundWindow() || bounds != GetGameClientScreenRect(hwnd) || !VisibleArea(hwnd,area)) { Interrupt($"{name} 量測中斷"); continue; }
            var action = hp ? MpAction.Normal : _mpGuard.Decide(reading is not null, hpReadable, frameLost);
            bool empty = action == MpAction.Refill;
            if (action is MpAction.StopWithAlert or MpAction.Stopped)
            {
                Interrupt($"MP 見底，補 {MpEmptyGuard.MaxRefills} 次仍讀不到，已暫停補魔。請檢查藥水或重新校準，讀到魔力後自動恢復");
                if (action == MpAction.StopWithAlert)
                {
                    RecordSupply($"MP 補 {MpEmptyGuard.MaxRefills} 次仍讀不到，暫停補魔");
                    if (sound.Checked) PlayWarning();
                }
                continue;
            }
            if (reading is null && !empty)
            {
                // 不送鍵、不計未回升次數，畫面恢復後下一輪自動繼續。
                Interrupt(hp || _hp != null ? $"{name} 讀不到狀態條，暫停補給" : "MP 讀不到，校準 HP 後才能判斷是否見底");
                continue;
            }
            double percent = reading ?? 0;
            if (binding != (hp ? hpKey : cmbMpPotionKey).Text || threshold != (hp ? hpPercent : numMpThreshold).Value)
            { Interrupt($"{name} 設定已變更"); continue; }
            progress.Value = (int)Math.Round(percent);
            if (before.HasValue)
            {
                last = $"\n{sentTime} 送鍵後 {before.Value:F1}% → {percent:F1}%";
                RecordSupply($"{name} 送鍵後 {before.Value:F1}% → {percent:F1}%");
                before = null;
            }
            Show($"目前 {name} {progress.Value}%");
            // 見底由 _mpGuard 計次並停止，不和一般的未回升提醒重複。
            if (empty) result.Reset();
            else if (result.Observe(percent, threshold) && sound.Checked && (hp ? hpWarn : potionWarning).Checked) PlayWarning();
            if (percent >= threshold) continue;
            if (result.Failures > 0) Show($"目前 {name} {progress.Value}%  未回升 {result.Failures} 次");
            if (!await SendKeyHardwareAsync(key,token,hwnd, supplyValid: () => binding == (hp ? hpKey : cmbMpPotionKey).Text && threshold == (hp ? hpPercent : numMpThreshold).Value)) continue;
            if (empty) _mpGuard.Sent(); else result.Sent(percent);
            RecordSupply($"{name} 送出 {binding}，本次監控第 {++sends} 次，送鍵前 {(empty ? "見底" : $"{percent:F1}%")}");
            before = percent;
            sentTime = DateTime.Now.ToString("HH:mm:ss");
            await Task.Delay((int)(hp ? hpCooldown : mpCooldown).Value,token);
        }
    }
}
