namespace MapleStory;

public partial class Form1
{
    private static readonly Color Blue = Color.FromArgb(20, 94, 218), Mist = Color.FromArgb(232, 241, 255);
    private static NumericUpDown Number(int value, int min, int max) =>
        new() { Minimum = min, Maximum = max, Value = value };
    private static CheckBox Toggle(string caption, bool on = false) => new() { Text = caption, Checked = on };
    private readonly CheckBox manual = Toggle("手動操作優先", true), move = Toggle("Set 1 定時左右移動"),
        sound = Toggle("聲音警報", true), floating = Toggle("浮動提醒", true),
        potionWarning = Toggle("補魔 3 次未回升時響鈴", true);
    private readonly NumericUpDown resume = Number(300, 0, 5000), moveSeconds = Number(60, 1, 86400),
        stride = Number(120, 25, 1500), mpPoll = Number(200, 100, 5000), mpCooldown = Number(500, 100, 10000),
        scan = Number(200, 200, 5000), verify = Number(1500, 500, 15000), limit = Number(3, 1, 10);
    private readonly ComboBox direction = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly ProgressBar mpBar = new();
    private readonly ProgressBar homeHpBar = new(), homeMpBar = new();
    private readonly Label homeHpText = new(), homeMpText = new();
    private readonly Panel movement = new();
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
        var skills = Page("技能監控");
        var settings = Page("設定與備份");
        BuildExperience(Page("經驗統計"));
        BuildVitalsPage(home, settings);
        BuildSettingsPage(settings);
        Caption(this, "MapleStory  助手", 22, 12, 198, true);
        Put(this, lblStatus, 228, 12, 320);
        lblStatus.ForeColor = Color.SeaGreen;
        BuildProfiles();
        Field(home, "行為模式", cmbTemplate, 8);
        Put(home, holdAttack, 22, 44, 320);
        holdAttack.CheckedChanged += (_, _) => UpdateAttackControls();
        Put(home, lblSet1Interval, 22, 80, 158);
        Put(home, numSet1Interval, 182, 82, 154);
        Put(home, btnCastSet3, 22, 48, 145);
        Put(home, lblSet3Countdown, 172, 48, 183);
        Put(home, manual, 22, 116, 310);
        Field(home, "恢復延遲 (ms)", resume, 152);
        Put(home, move, 22, 190, 330);
        Put(home, movement, 0, 226, 355, 180);
        direction.Items.AddRange(new[] { "左 → 右", "右 → 左" });
        direction.SelectedIndex = 0;
        Field(movement, "間隔 (秒)", moveSeconds, 0);
        Field(movement, "每次按住 (ms)", stride, 36);
        Field(movement, "先後順序", direction, 72);
        Field(movement, "放開 A 後等待 (ms)", moveWait, 108);
        Put(movement, moveStatus, 22, 144, 330);
        move.CheckedChanged += (_, _) => { if (!move.Checked) _autoMove?.Cancel(); };
        BuildZakum(home);
        var flow = Put(home, new Panel { BackColor = Color.FromArgb(247, 250, 255) }, 365, 258, 584, 197);
        Put(flow, step, 10, 2, 564, 31);
        step.BackColor = Mist;
        step.ForeColor = Blue;
        Put(flow, detail, 16, 34, 556, 64);
        Put(flow, summary, 16, 98, 556, 47);
        Put(flow, tip, 16, 145, 556, 51);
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
        foreach (DataGridViewColumn column in grid.Columns) column.FillWeight = column.Width;
        grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
        grid.RowTemplate.Height = (int)(32 * scale);
        grid.ColumnHeadersHeight = (int)(28 * scale);
        if (scale != 1) Scale(new SizeF(scale, scale));
        var screen = Screen.FromControl(this).WorkingArea;
        ClientSize = new Size(Math.Min((int)(1006 * scale), screen.Width - 40), Math.Min((int)(697 * scale), screen.Height - 70));
    }

    private void RefreshDashboard()
    {
        PruneReleasedKeys();
        bool running = _cts != null || _set3Cts != null;
        move.Visible = currentTemplate == 1;
        movement.Visible = move.Visible && move.Checked;
        pause.Enabled = running;
        pause.Text = _paused ? "繼續" : "暫停";
        btnStop.Enabled = running || _set3CountdownTimer.Enabled;
        btnStart.Enabled = !running && currentTemplate != 3;
        if (!running) _paused = false;
        time.Text = "執行時間    " + (running ? TimeSpan.FromMilliseconds(Now - _started) : TimeSpan.Zero).ToString(@"hh\:mm\:ss");
        string state = !running ? "待機中" : _paused ? "已暫停" : !_lastFocusState ? "等待遊戲視窗" :
            Manual ? "手動操作中" : (YieldingAttack || Now < _skillUntil) ? "技能補放中" : _lastAction;
        long moveLeft = (_moveRemaining + 999) / 1000;
        moveStatus.Text = !move.Checked ? "定時移動未勾選" : currentTemplate != 1 || _cts == null ? "啟動 Set 1 後開始倒數" :
            _autoMove != null ? _lastAction : $"{(Blocked || !_lastFocusState || _selecting ? "倒數暫停" : "移動倒數")} {moveLeft} 秒   {_lastMove}";
        if (running && (_paused || Manual || (YieldingAttack || Now < _skillUntil)))
            lblStatus.Text = $"狀態：{state}";
        else if (running && _lastFocusState && Now - _started >= 3000)
            lblStatus.Text = $"狀態：執行中 - Set {currentTemplate}";
        else if (running && !_lastFocusState) lblStatus.Text = "已暫停（遊戲視窗非使用中）";
        step.Text = $"    {state}     /     循環  {_cycles:N0}";
        if (currentTemplate == 1) step.Text += _lastArrowTiming;
        detail.Text = currentTemplate switch
        {
            1 => (holdAttack.Checked ? "01    持續按住 A" :
                $"01    連按 A，攻擊間隔 {numSet1Interval.Value} ms") +
                $"\n02    左右鍵優先，鬆開 {resume.Value} ms 後恢復攻擊" +
                (move.Checked ? $"\n03    {direction.Text}    ·    移動倒數  {(_cts == null ? (long)moveSeconds.Value : moveLeft)} 秒" : ""),
            2 => "01    F → 空白 → D → C → X → 等待與移動\n02    左移 → 空白 → D → F → C → X\n03    依排程右移、按 9 並重複循環",
            _ => "01    F5 施放    A → F → X → C\n02    倒數結束後提醒，未操作將自動補放"
        };
        string hpText = VitalSummary(true, homeHpBar, homeHpText), mpText = VitalSummary(false, homeMpBar, homeMpText);
        summary.Text = $"HP  {hpText}    /    MP  {mpText}     /     技能  {(_skillCts != null ? "監控中" : "未啟用")}\n{_skillMessage}";
        tip.Text = (manual.Checked ? $"手動操作時暫停模式與補放，放開按鍵 {resume.Value} ms 後恢復。\n" : "") +
            "HP、MP 監控不受手動接管影響。「停止」結束模式，F11 停止全部。";
        RefreshAlarm();
        RefreshOverlay();
        RefreshZakum();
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
