namespace MapleStory;

public partial class Form1
{
    private static readonly Color Blue = Color.FromArgb(20, 94, 218), Mist = Color.FromArgb(232, 241, 255);
    private static NumericUpDown Number(int value, int min, int max) =>
        new() { Minimum = min, Maximum = max, Value = value };
    private static CheckBox Toggle(string caption, bool on = false) => new() { Text = caption, Checked = on };
    private readonly CheckBox manual = Toggle("手動操作優先", true), move = Toggle("Set 1 定時左右移動"),
        monitor = Toggle("獨立技能監控"), sound = Toggle("聲音警報", true), floating = Toggle("浮動提醒", true),
        potionWarning = Toggle("連續補魔未回升時提醒", true);
    private readonly NumericUpDown resume = Number(300, 0, 5000), moveSeconds = Number(60, 1, 86400),
        stride = Number(120, 25, 1500), mpPoll = Number(200, 100, 5000), mpCooldown = Number(500, 100, 10000),
        scan = Number(500, 200, 5000), verify = Number(2000, 500, 15000), limit = Number(3, 1, 10);
    private readonly ComboBox direction = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly ProgressBar mpBar = new();
    // 主控制台上的 HP / MP 摘要，只顯示讀值，設定一律在「HP / MP 監控」頁
    private readonly ProgressBar homeHpBar = new(), homeMpBar = new();
    private readonly Label homeHpText = new(), homeMpText = new();
    private TabControl? _tabs;
    private TabPage? _vitalsPage;
    private readonly Label step = new(), time = new(), detail = new(), tip = new(), banner = new(), summary = new();
    private readonly Button pause = new();
    private readonly System.Windows.Forms.Timer pulse = new() { Interval = 200 };

    private static T Put<T>(Control parent, T c, int x, int y, int w, int h = 34) where T : Control
    {
        c.AutoSize = false;
        c.SetBounds(x, y, w, h);
        if (c is Label l) l.TextAlign = ContentAlignment.MiddleLeft;
        if (c is Button b)
        {
            b.UseVisualStyleBackColor = false;
            b.FlatStyle = FlatStyle.Flat;
            b.FlatAppearance.BorderSize = 0;
            b.BackColor = Mist;
            b.ForeColor = Blue;
            b.Cursor = Cursors.Hand;
        }
        parent.Controls.Add(c);
        return c;
    }

    private static Label Caption(Control parent, string text, int x, int y, int w, bool title = false)
    {
        var label = Put(parent, new Label { Text = text }, x, y, w);
        if (title) { label.Font = new Font(parent.Font.FontFamily, 12, FontStyle.Bold); label.ForeColor = Blue; }
        return label;
    }

    private static Button ActionButton(Control parent, string text, int x, int y, int w, EventHandler click)
    {
        var button = Put(parent, new Button { Text = text }, x, y, w);
        button.Click += click;
        return button;
    }

    private static void Field(Control parent, string caption, Control control, int y, int x = 22)
    {
        Caption(parent, caption, x, y, 157);
        Put(parent, control, x + 160, y + 2, 154);
    }

    private void BuildDashboard()
    {
        SuspendLayout();
        AutoScaleMode = AutoScaleMode.None;
        Font = new Font("Microsoft JhengHei UI", 10.5f);
        BackColor = Color.FromArgb(241, 246, 253);
        ForeColor = Color.FromArgb(26, 44, 75);
        AutoScroll = true;
        StartPosition = FormStartPosition.CenterScreen;
        var tabs = new TabControl { SizeMode = TabSizeMode.Fixed, ItemSize = new Size(145, 40) };
        Put(this, tabs, 16, 60, 972, 516);
        TabPage Page(string text)
        {
            var p = new TabPage(text) { BackColor = Color.White };
            tabs.TabPages.Add(p);
            return p;
        }
        var home = Page("主控制台");
        var behavior = Page("行為設定");
        _tabs = tabs;
        _vitalsPage = Page("HP / MP 監控");
        var skills = Page("技能監控");
        BuildVitalsPage(_vitalsPage);
        BuildSettingsPage(Page("設定與備份"));
        Caption(this, "MapleStory  助手", 22, 12, 198, true);
        Put(this, lblStatus, 228, 12, 350);
        lblStatus.ForeColor = Color.SeaGreen;
        lblWindowTitle.Text = "視窗關鍵字";
        Put(this, lblWindowTitle, 602, 12, 110);
        Put(this, txtWindowTitle, 718, 16, 264);
        Caption(home, "基本設定", 22, 12, 170, true);
        Field(home, "行為模式", cmbTemplate, 59);
        lblSet1Interval.Text = "攻擊間隔 (ms)";
        Put(home, lblSet1Interval, 22, 107, 158);
        Put(home, numSet1Interval, 182, 109, 154);
        Put(home, btnCastSet3, 22, 107, 155);
        Put(home, lblSet3Countdown, 182, 107, 198);
        Put(home, manual, 22, 153, 310);
        Field(home, "恢復延遲 (ms)", resume, 194);
        Caption(home, "HP / MP", 22, 244, 170, true);
        Caption(home, "HP", 22, 286, 50).ForeColor = Color.FromArgb(196, 36, 52);
        Put(home, homeHpBar, 76, 293, 168, 19);
        Put(home, homeHpText, 252, 286, 100);
        Caption(home, "MP", 22, 326, 50).ForeColor = Blue;
        Put(home, homeMpBar, 76, 333, 168, 19);
        Put(home, homeMpText, 252, 326, 100);
        ActionButton(home, "HP / MP 監控設定", 22, 376, 314, (_, _) =>
        {
            if (_tabs != null && _vitalsPage != null) _tabs.SelectedTab = _vitalsPage;
        }).Height = 44;
        var flow = Put(home, new Panel { BackColor = Color.FromArgb(247, 250, 255) }, 383, 14, 561, 438);
        Caption(flow, "指令流程", 20, 12, 280, true);
        Put(flow, step, 18, 60, 523, 54);
        step.BackColor = Mist;
        step.ForeColor = Blue;
        Put(flow, detail, 23, 123, 515, 98);
        Put(flow, summary, 23, 226, 515, 56);
        Caption(flow, "操作提示", 22, 298, 250, true);
        Put(flow, tip, 22, 338, 518, 86);
        Put(behavior, move, 22, 20, 330);
        direction.Items.AddRange(new[] { "左 → 右", "右 → 左" });
        direction.SelectedIndex = 0;
        Field(behavior, "間隔 (秒)", moveSeconds, 78);
        Field(behavior, "每次按住 (ms)", stride, 128);
        Field(behavior, "先後順序", direction, 178);
        Caption(behavior, "移動後可能偏離原位，請先在安全位置測試。", 22, 236, 480);
        Caption(behavior, "Set 3  ·  技能倒數", 520, 20, 320, true);
        Put(behavior, new Label { Text = "切到 Set 3 可使用 F5 施放。倒數會顯示在合併狀態浮窗，" +
            "在「HP / MP 監控」頁勾選「顯示 Set 3 倒數」即可。" }, 520, 70, 420, 80);
        Caption(behavior, "暫停保留模式進度，技能辨識和補魔持續，補放暫停。F11 停止全部。", 22, 350, 900);
        lblMpThreshold.Visible = lblMpPotionKey.Visible = false;
        Put(this, banner, 21, 581, 959, 38);
        banner.ForeColor = Color.Firebrick;
        BuildSkills(skills);
        btnStart.Text = "開始";
        btnStop.Text = "停止";
        Put(this, btnStart, 18, 628, 145, 47);
        btnStart.BackColor = Blue;
        btnStart.ForeColor = Color.White;
        Put(this, pause, 174, 628, 143, 47);
        pause.Click += (_, _) => _paused = !_paused;
        Put(this, btnStop, 329, 628, 143, 47);
        var emergency = ActionButton(this, "F11   緊急停止", 486, 628, 220, (_, _) => ExecuteEmergencyStop());
        emergency.Height = 47;
        emergency.BackColor = Color.FromArgb(204, 37, 52);
        emergency.ForeColor = Color.White;
        Put(this, time, 739, 628, 235, 47);
        pause.Text = "暫停";
        pause.Enabled = false;
        moveSeconds.ValueChanged += (_, _) => _moveRemaining = (int)moveSeconds.Value * 1000L;
        pulse.Tick += (_, _) => RefreshDashboard();
        FormClosed += (_, _) => { pulse.Dispose(); _set3CountdownTimer.Dispose(); _statusOverlay?.Close(); };
        ResumeLayout(false);
        float scale = DeviceDpi / 96f;
        grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
        foreach (DataGridViewColumn column in grid.Columns) column.FillWeight = column.Width;
        grid.RowTemplate.Height = (int)(32 * scale);
        grid.ColumnHeadersHeight = (int)(28 * scale);
        if (scale != 1) Scale(new SizeF(scale, scale));
        var screen = Screen.FromControl(this).WorkingArea;
        ClientSize = new Size(Math.Min((int)(1006 * scale), screen.Width - 40), Math.Min((int)(697 * scale), screen.Height - 70));
    }

    private void RefreshDashboard()
    {
        bool running = _cts != null || _set3Cts != null;
        pause.Enabled = running;
        pause.Text = _paused ? "繼續" : "暫停";
        btnStop.Enabled = running || _set3CountdownTimer.Enabled;
        btnStart.Enabled = !running && currentTemplate != 3;
        if (!running) _paused = false;
        time.Text = "執行時間    " + (running ? TimeSpan.FromMilliseconds(Now - _started) : TimeSpan.Zero).ToString(@"hh\:mm\:ss");
        string state = !running ? "待機中" : _paused ? "已暫停" : Manual ? "手動操作中" :
            Now < _skillUntil ? "技能補放中" : !_lastFocusState ? "等待遊戲視窗" : _lastAction;
        if (running && (_paused || Manual || Now < _skillUntil))
            lblStatus.Text = $"狀態：{state}";
        else if (running && _lastFocusState && Now - _started >= 3000)
            lblStatus.Text = $"狀態：執行中 - Set {currentTemplate}";
        else if (running && !_lastFocusState) lblStatus.Text = "已暫停（遊戲視窗非使用中）";
        step.Text = $"    {state}     /     循環  {_cycles:N0}";
        detail.Text = currentTemplate switch
        {
            1 => "01    按下 A    →    放開 A    →    等待間隔    →    重複攻擊\n" +
                (_cts == null ? "02    F 技能約每 270 秒施放" : $"02    F 技能倒數    {Math.Max(0, _nextF - Now)/1000} 秒") +
                (move.Checked ? $"\n03    {direction.Text}    ·    移動倒數  {(_cts == null ? (long)moveSeconds.Value : _moveRemaining/1000)} 秒" : ""),
            2 => "01    F → 空白 → D → C → X → 等待與移動\n02    左移 → 空白 → D → F → C → X\n03    依排程右移、按 9 並重複循環",
            _ => "01    F5 施放    A → F → X → C\n02    倒數結束後提醒，未操作將自動補放"
        };
        string hpText = VitalSummary(true, homeHpBar, homeHpText), mpText = VitalSummary(false, homeMpBar, homeMpText);
        summary.Text = $"HP  {hpText}    /    MP  {mpText}     /     技能  {(monitor.Checked ? "監控中" : "未啟用")}\n{_skillMessage}";
        tip.Text = (manual.Checked ? $"手動操作時暫停模式與補放，放開按鍵 {resume.Value} ms 後恢復。\n" : "") +
            "HP、MP 監控不受手動接管影響。「停止」結束模式，F11 停止全部。\n按鍵送出不代表遊戲已命中。";
        RefreshAlarm();
        RefreshOverlay();
    }

    // 同步主控制台的 HP / MP 摘要列，回傳給流程摘要使用的同一段文字
    private string VitalSummary(bool hp, ProgressBar bar, Label text)
    {
        bool on = hp ? _hpCts != null : _mpMonitorCts != null;
        int? current = VitalReading(hp);
        int threshold = (int)(hp ? hpPercent : numMpThreshold).Value;
        bar.Value = current ?? 0;
        string value = !on ? "未啟用" : current is int v ? $"{v}% / {threshold}%" : $"--% / {threshold}%";
        text.Text = value;
        text.ForeColor = current < threshold ? Color.Firebrick : ForeColor;
        return value;
    }
}
