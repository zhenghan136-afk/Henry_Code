using System.Runtime.InteropServices;

namespace MapleStory;

public partial class Form1
{
    private readonly DataGridView grid = new();
    private readonly Panel editTools = new();
    private Rectangle _strip;
    private Size _client;
    private bool _selecting, _test, _syncSkills;
    private Button testSkills = null!, toggleSkills = null!, acknowledge = null!, retry = null!;
    private readonly NumericUpDown castGap = Number(500, 200, 3000);
    private readonly Queue<string> skillHistory = new();
    // 獨立於技能間隔。辨識中斷時限時放行，避免永久卡住 Set 1。
    private long yieldAttackUntil;
    private bool resumeAttackAfterSkills;
    private bool YieldingAttack => Now < yieldAttackUntil;
    private string lastBlock = "";

    private void RecordSkill(string text)
    {
        if (skillHistory.Count >= 200) skillHistory.Dequeue();
        skillHistory.Enqueue($"{DateTime.Now:HH:mm:ss.fff}  {text}");
    }

    private void ShowSkillHistory() => ShowHistory("本次技能紀錄", skillHistory);

    private void ShowHistory(string title, Queue<string> history)
    {
        using var dialog = new Form { Text = title, Width = 620, Height = 440,
            StartPosition = FormStartPosition.CenterParent, Font = Font };
        dialog.Controls.Add(new TextBox { Dock = DockStyle.Fill, ReadOnly = true, Multiline = true,
            ScrollBars = ScrollBars.Vertical, Lines = history.Reverse().ToArray() });
        dialog.ShowDialog(this);
    }
    private CancellationTokenSource? _skillCts;
    private string _skillMessage = "先施放技能，再按「掃描遊戲視窗」。";
    private static readonly Dictionary<string, ushort> KeyMap = new(PotionKeyMap) { ["Space"] = 32, ["Page Up"] = 33, ["Delete"] = 46 };
    private sealed class Skill(Bitmap image)
    {
        public readonly IconMatcher Icon = new(image);
        public int Missing, Attempts;
        public bool Failed, Present, Acknowledged;
        public long CheckAt, Expiry, ShowUntil;
        public string LastCast = "", SentAt = "";
    }

    private void BuildSkills(Control page)
    {
        toggleSkills = ActionButton(page, "開始技能監控", 16, 6, 178, (_,_) =>
        {
            if (_skillCts != null) StopSkills();
            else if (!_selecting && grid.EndEdit()) StartSkills(false);
        });
        testSkills = ActionButton(page, "只測辨識（不送鍵）", 785, 308, 160, (_,_) =>
        {
            if (_test) StopSkills();
            else if (_skillCts == null && !_selecting) StartSkills(true);
            else SkillStatus("請先停止技能監控，再測試辨識。");
        });
        Put(page, sound, 202, 6, 128);
        Put(page, floating, 336, 6, 123);
        ActionButton(page, "施放紀錄", 465, 6, 125, (_, _) => ShowSkillHistory());
        acknowledge = ActionButton(page, "關閉本次警報", 600, 6, 158, (_, _) => ClearAlarm());
        retry = ActionButton(page, "重試失敗技能", 770, 6, 165, (_, _) =>
        {
            foreach (DataGridViewRow row in grid.Rows)
                if (row.Tag is Skill s && s.Failed) ResetSkill(row);
            ClearAlarm();
        });
        Put(page, editTools, 14, 49, 935, 43);
        var more = Put(page,new Panel(),14,307,765,42);
        var timing = Put(page,new Panel(),14,351,937,44);
        var primary = ActionButton(editTools,"掃描遊戲視窗",0,1,205,async (_,_)=>await ScanSkills());
        primary.BackColor = Blue;
        primary.ForeColor = Color.White;
        Caption(editTools,"勾選技能，點按鍵欄直接按鍵，再按「開始技能監控」",220,1,550);
        var advanced = Put(editTools, Toggle("進階設定"), 785,1,145);

        acknowledge.Visible = retry.Visible = testSkills.Visible = more.Visible = timing.Visible = false;
        advanced.CheckedChanged += (_,_) =>
        {
            testSkills.Visible = more.Visible = timing.Visible = advanced.Checked;
            grid.Columns[4].Visible = grid.Columns[6].Visible = grid.Columns[7].Visible = advanced.Checked;
            grid.Height = (advanced.Checked ? more.Top : skillInfo.Top) - grid.Top - 6;
            grid.Columns[5].FillWeight = advanced.Checked ? 215 : 350;
        };
        editTools.EnabledChanged += (_,_)=> more.Enabled=editTools.Enabled;
        ActionButton(more, "校準技能列", 0, 1, 164, async (_, _) => await SelectSkill(true));
        ActionButton(more, "預覽新增", 173, 1, 152, async (_, _) => await PreviewIcons());
        ActionButton(more, "重新擷取", 334, 1, 149, async (_, _) => await SelectSkill(false, true));
        ActionButton(more, "刪除選取", 492, 1, 150, (_, _) =>
        {
            if (grid.CurrentRow is { } row) ConfirmDeleteSkill(row);
        });
        ActionButton(more, "手動框選", 653, 1, 105, async (_, _) => await SelectSkill(false));

        Put(page, grid, 16, 96, 925, 295);
        grid.BackgroundColor = Color.White;
        grid.GridColor = Mist;
        grid.RowHeadersVisible = grid.AllowUserToAddRows = grid.AllowUserToDeleteRows = grid.MultiSelect = false;
        grid.RowTemplate.Height = 35;
        grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        grid.DefaultCellStyle.SelectionBackColor = Mist;
        grid.DefaultCellStyle.SelectionForeColor = Blue;
        grid.Columns.Add(new DataGridViewImageColumn { HeaderText = "圖示", Width = 60, ImageLayout = DataGridViewImageCellLayout.Zoom, ReadOnly = true });
        grid.Columns.Add("skill", "技能名稱");
        grid.Columns[1].Width = 143;
        for (ushort k = 65; k <= 90; k++) KeyMap[((char)k).ToString()] = k;
        grid.Columns.Add(new DataGridViewComboBoxColumn { HeaderText = "按鍵", DataSource = KeyMap.Keys.Order().Prepend(NoKey).ToArray(), Width = 120 });
        grid.Columns.Add(new DataGridViewComboBoxColumn
        {
            HeaderText = "執行方式", Width = 126, ValueType = typeof(bool),
            DisplayMember = "Title", ValueMember = "Auto",
            DataSource = new[] { new { Title = "僅提醒", Auto = false }, new { Title = "自動施放", Auto = true } }
        });
        grid.Columns.Add("duration", "持續秒數");
        grid.Columns.Add("result", "狀態 / 估計剩餘");
        grid.Columns[5].Width = 350;
        grid.Columns.Add("score", "相似度");
        grid.Columns.Add("fails", "失敗");
        grid.Columns[7].Width = 77;
        grid.Columns.Add(new DataGridViewCheckBoxColumn { HeaderText = "監控", Width = 65, DisplayIndex = 0 });
        grid.Columns[4].Visible = grid.Columns[6].Visible = grid.Columns[7].Visible = false;
        grid.Columns[6].Width = 80;
        grid.Columns[7].Width = 58;
        var delete = new DataGridViewButtonColumn
        {
            Name = "deleteSkill", HeaderText = "操作", Text = "刪除",
            UseColumnTextForButtonValue = true, Width = 74, ReadOnly = true,
            FlatStyle = FlatStyle.Flat,
            DefaultCellStyle = new DataGridViewCellStyle
            {
                ForeColor = Color.Firebrick, SelectionForeColor = Color.Firebrick,
                BackColor = Color.MistyRose, SelectionBackColor = Color.MistyRose
            }
        };
        grid.Columns.Add(delete);
        grid.CellContentClick += (_, e) =>
        {
            if (e.RowIndex >= 0 && e.ColumnIndex == delete.Index)
                ConfirmDeleteSkill(grid.Rows[e.RowIndex]);
        };
        grid.CellClick += (_, e) =>
        {
            if (e.RowIndex >= 0 && e.ColumnIndex == 5 && grid.Rows[e.RowIndex].Tag is Skill { Failed: true })
                ResetSkill(grid.Rows[e.RowIndex]);
        };
        grid.EditMode = DataGridViewEditMode.EditOnEnter;
        foreach (DataGridViewColumn c in grid.Columns)
        {
            c.SortMode = DataGridViewColumnSortMode.NotSortable;
            if (c.Index is >= 5 and <= 7) c.ReadOnly = true;
        }
        void Timing(string label, NumericUpDown input, int x)
        {
            Caption(timing, label, x, 1, 110);
            Put(timing, input, x + 112, 3, 109);
        }
        Timing("偵測 (ms)", scan, 2);
        Timing("施放間隔 (ms)", castGap, 234);
        Timing("生效確認 (ms)", verify, 466);
        Timing("失敗上限", limit, 698);
        Put(page, skillInfo, 16, 397, 925, 53);
        grid.CellValueChanged += SkillEdited;
        FormClosed += (_, _) => { foreach (DataGridViewRow r in grid.Rows) ((Bitmap)r.Cells[0].Value).Dispose(); };
    }

    private readonly Label skillInfo = new() { ForeColor = Blue, Text = "先施放技能，再按「掃描遊戲視窗」。" };
    private void AddSkill(Bitmap bmp, string name, string key, bool auto, int duration)
    {
        int index = grid.Rows.Add(bmp, name, key, auto, duration.ToString(), "未監控", "—", "0", false);
        grid.Rows[index].Tag = new Skill(bmp);
        ScheduleSave();
    }

    private void ConfirmDeleteSkill(DataGridViewRow row)
    {
        if (_closing || row.DataGridView != grid || !grid.EndEdit()) return;
        string name = row.Cells[1].Value?.ToString() ?? "未命名";
        string message = $"確定刪除第 {row.Index + 1} 列「{name}」（按鍵 {row.Cells[2].Value}）嗎？\n此技能的圖示與設定也會移除。";
        if (MessageBox.Show(this, message, "刪除技能", MessageBoxButtons.YesNo,
            MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes)
            RemoveSkill(row);
    }

    private void RemoveSkill(DataGridViewRow row)
    {
        if (_closing || row.DataGridView != grid) return;
        var image = (Bitmap)row.Cells[0].Value;
        grid.Rows.Remove(row); // RowsRemoved 會排程自動儲存
        image.Dispose();
        if (_skillCts != null && !grid.Rows.Cast<DataGridViewRow>().Any(r => _test || EnabledSkill(r)))
            _skillCts.Cancel();
        RefreshAlarm();
        RefreshOverlay();
        SkillStatus($"已刪除技能，剩餘 {grid.Rows.Count} 個圖示。");
    }

    private static void ResetSkill(DataGridViewRow row)
    {
        row.Tag = new Skill((Bitmap)row.Cells[0].Value);
        row.Cells[5].Value = "待機";
        row.Cells[7].Value = "0";
    }

    private static Bitmap CaptureStrip(Rectangle area)
    {
        var bmp = new Bitmap(area.Width, area.Height);
        try
        {
            using var g = Graphics.FromImage(bmp);
            g.CopyFromScreen(area.Location, Point.Empty, area.Size);
            return bmp;
        }
        catch { bmp.Dispose(); throw; }
    }

    private async Task SelectSkill(bool region, bool replace = false)
    {
        var row = grid.CurrentRow;
        if (replace && row == null) { SkillStatus("請先選擇要替換的技能。"); return; }
        editTools.Enabled = testSkills.Enabled = false;
        try
        {
            if (await SelectSnapshot(region ? "框選技能列" : "框選單一技能") is not { } picked) return;
            using var image = picked.Image;
            var relative = picked.Area;
            if (relative.Width < 16 || relative.Height < 16)
                throw new InvalidOperationException("選取範圍太小，請至少框選 16 × 16。");
            if (region)
            {
                _strip = relative;
                _client = picked.Client;
                ScheduleSave();
                SkillStatus($"技能列已校準 {relative.Width} × {relative.Height}。按「預覽新增」挑選圖示，或用「手動框選」直接新增。");
                return;
            }
            if (relative.Width > 180 || relative.Height > 180)
                throw new InvalidOperationException("請只框一個圖示，整排請使用「校準技能列」。");
            if (!_strip.IsEmpty && _client != picked.Client)
                throw new InvalidOperationException("遊戲尺寸已變更，請先重新校準技能列。");
            var expanded = _strip.IsEmpty
                ? Rectangle.Intersect(new Rectangle(Point.Empty,picked.Client), Rectangle.Inflate(relative, 360, 10))
                : Rectangle.Union(_strip,relative);
            if ((long)expanded.Width * expanded.Height > 600000)
                throw new InvalidOperationException("與原技能列相距過遠，請先重新校準技能列。");
            // 保留中央圖案，避開手動框選時的背景和下方倒數。
            int w = Math.Clamp(relative.Width*2/3,16,64), h = Math.Clamp(relative.Height*2/3,16,64);
            var crop = new Rectangle((image.Width-w)/2,(image.Height-h)/3,w,h);
            var bmp = image.Clone(crop,image.PixelFormat);
            if (!HasPattern(bmp))
            {
                bmp.Dispose();
                throw new InvalidOperationException("選取區域沒有清楚圖案，請靠近單一技能圖示框選。");
            }
            _strip = expanded;
            _client = picked.Client;
            if (replace && row != null)
            {
                var old = (Bitmap)row.Cells[0].Value;
                row.Cells[0].Value = bmp;
                ResetSkill(row);
                old.Dispose();
            }
            else AddSkill(bmp, $"技能 {grid.Rows.Count + 1}", NoKey, false, 240);
            ScheduleSave();
            SkillStatus($"已擷取，共 {grid.Rows.Count} 個圖示。請設定快捷鍵並測試辨識。");
        }
        catch (Exception ex) { SkillStatus(ex.Message); MessageBox.Show(ex.Message); }
        finally { editTools.Enabled = testSkills.Enabled = true; }
    }

    [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(Point p);
    [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr hwnd, uint flag);
    private static bool VisibleArea(IntPtr hwnd, Rectangle r)
    {
        for (int y = r.Top; y < r.Bottom; y += 20)
        for (int x = r.Left; x < r.Right; x += 20)
            if (GetAncestor(WindowFromPoint(new Point(x,y)), 2) != hwnd) return false;
        return true;
    }

    private void SkillStatus(string message) => skillInfo.Text = _skillMessage = message;

    private void SkillBlocked(string reason)
    {
        foreach (DataGridViewRow row in grid.Rows)
        {
            if (row.Tag is not Skill skill) continue;
            skill.Missing = 0;
            if (skill.CheckAt == 0) continue;
            // 中斷期間無法驗證這一次施放，保留之前已確認的失敗。
            skill.CheckAt = 0;
            skill.Attempts = Math.Max(0, skill.Attempts - 1);
            row.Cells[5].Value = "等待重新辨識";
        }
        if (lastBlock != reason) RecordSkill(reason);
        lastBlock = reason;
        SkillStatus(reason);
    }
    private void SkillEdited(object? sender, DataGridViewCellEventArgs e)
    {
        if (_loading || _syncSkills || _closing || _test || e.RowIndex < 0 ||
            e.ColumnIndex is not (2 or 3 or 8)) return;
        var row = grid.Rows[e.RowIndex];
        if (row.Tag is not Skill) return;
        _syncSkills = true;
        try
        {
            if (e.ColumnIndex == 3 && Convert.ToBoolean(row.Cells[3].Value))
            {
                if (KeyMap.ContainsKey(row.Cells[2].Value?.ToString() ?? ""))
                    row.Cells[8].Value = true;
                else
                {
                    row.Cells[3].Value = false;
                    SkillStatus("請先選擇技能按鍵，再選自動施放。");
                }
            }
            if (e.ColumnIndex == 2 && !KeyMap.ContainsKey(row.Cells[2].Value?.ToString() ?? ""))
                row.Cells[3].Value = false;
            ResetSkill(row);
            row.Cells[5].Value = EnabledSkill(row) ? (_skillCts == null ? "已選取" : "等待辨識") : "未監控";
            row.Cells[6].Value = "—";
        }
        finally { _syncSkills = false; }
        if (_skillCts != null && !grid.Rows.Cast<DataGridViewRow>().Any(EnabledSkill)) StopSkills();
    }

    private void StopSkills() => _skillCts?.Cancel();

    private async void StartSkills(bool test)
    {
        if (_closing || _skillCts != null || !TargetReady()) return;
        if (_strip.IsEmpty || !grid.Rows.Cast<DataGridViewRow>().Any(r => test || EnabledSkill(r)))
        {
            SkillStatus("請先掃描技能，勾選要監控的圖示。");
            return;
        }
        using var cts = new CancellationTokenSource();
        _skillCts = cts;
        _test = test;
        lastBlock = "";
        RecordSkill(test ? "開始辨識測試" : "開始監控");
        toggleSkills.Text = test ? "結束測試" : "停止技能監控";
        testSkills.Text = test ? "結束測試" : "只測辨識（不送鍵）";
        testSkills.Enabled = test;
        if (test) grid.ReadOnly = true;
        grid.Columns[4].ReadOnly = true;
        editTools.Enabled = txtWindowTitle.Enabled = false;
        try
        {
            foreach (DataGridViewRow row in grid.Rows)
            {
                if (!test && !EnabledSkill(row)) continue;
                ResetSkill(row);
            }
            RefreshWindowKeyword();
            SkillStatus(test ? "測試中，不送鍵。請切回遊戲。" : "技能監控已開啟，請切回遊戲。");
            await WatchSkills(cts.Token);
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested) { SkillStatus("技能監控已停止"); }
        catch (Exception ex) { StopSkills(); SkillStatus("技能監控異常停止：" + ex.Message); RecordSkill(_skillMessage); if (sound.Checked && !test) PlayWarning(); }
        finally
        {
            RecordSkill("停止監控");
            _skillCts = null;
            _skillUntil = yieldAttackUntil = 0;
            _test = false;
            if (grid.ReadOnly) grid.ReadOnly = false;
            foreach (DataGridViewColumn c in grid.Columns) c.ReadOnly = c.Index == 0 || c.Index is >= 5 and <= 7 || c is DataGridViewButtonColumn;
            testSkills.Text = "只測辨識（不送鍵）";
            testSkills.Enabled = editTools.Enabled = true;
            txtWindowTitle.Enabled = !HasActiveWork;
            FinishCloseIfIdle();
            toggleSkills.Text = "開始技能監控";
            foreach (DataGridViewRow row in grid.Rows)
                row.Cells[5].Value = EnabledSkill(row) ? "已選取" : "未監控";
        }
    }

    private async Task WatchSkills(CancellationToken token)
    {
        bool queued = false;
        while (true)
        {
            int delay = (int)scan.Value;
            if (queued && _skillUntil > Now)
                delay = (int)Math.Min(delay, Math.Max(1, _skillUntil - Now));
            await Task.Delay(delay, token);
            if (_selecting) { SkillBlocked("正在框選"); continue; }
            if (!IsGameWindowActive(out var hwnd)) { SkillBlocked("等待遊戲視窗回到前景"); continue; }
            var bounds = GetGameClientScreenRect(hwnd);
            var area = SkillArea(bounds);
            if (area.IsEmpty || !bounds.Contains(area))
            { SkillBlocked("遊戲尺寸已變更，請重新掃描技能列。"); continue; }
            if (!VisibleArea(hwnd, area)) { SkillBlocked("技能列被遮蔽，請移開遮擋視窗。"); continue; }
            bool hovering = area.Contains(Cursor.Position);

            var rows = grid.Rows.Cast<DataGridViewRow>().Where(r => _test || EnabledSkill(r)).OrderBy(r => ((Skill)r.Tag!).Attempts).ToArray();
            var icons = rows.Select(r => ((Skill)r.Tag!).Icon).ToArray();
            int[] scores;
            try
            {
                scores = await Task.Run(() =>
                {
                    using var bmp = CaptureStrip(area);
                    var frame = new IconMatcher(bmp);
                    if (frame.HasAnnouncement(Math.Min(_strip.Height, area.Height > 150 ? area.Height / 2 : area.Height))) return Array.Empty<int>();
                    return icons.Select(i => frame.Score(i, token)).ToArray();
                }, token);
            }
            catch (System.ComponentModel.Win32Exception ex) { SkillBlocked(ex.Message); continue; }
            token.ThrowIfCancellationRequested();
            if (_selecting || GetForegroundWindow() != hwnd || bounds != GetGameClientScreenRect(hwnd) || !VisibleArea(hwnd, area))
            { SkillBlocked("視窗或辨識區域已變更"); continue; }
            if (scores.Length != rows.Length)
            {
                SkillBlocked("遊戲公告遮住技能列，等待公告離開。");
                continue;
            }
            if (lastBlock.Length != 0) RecordSkill("恢復辨識");
            lastBlock = "";
            hovering |= area.Contains(Cursor.Position);
            SkillStatus(_test ? "測試辨識中，不送鍵" : $"已辨識 {scores.Count(v => v >= 90)} / {rows.Length} 個圖示");
            // 每幀重建候選，依嘗試次數排序，已生效及移除的技能不會再送鍵。
            var queue = new List<(DataGridViewRow Row, ushort Key)>();
            for (int i = 0; i < rows.Length; i++)
            {
                var row = rows[i];
                if (row.DataGridView != grid) continue;
                var s = (Skill)row.Tag!;
                if ((!_test && !EnabledSkill(row)) || s.Icon != icons[i]) continue;
                if (!int.TryParse(row.Cells[4].Value?.ToString(), out int duration) || duration is < 1 or > 86400 ||
                    icons[i].Width > area.Width || icons[i].Height > area.Height)
                { row.Cells[5].Value = "請檢查秒數或重新校準"; continue; }
                row.Cells[6].Value = scores[i] + "%";
                if (scores[i] >= 90)
                {
                    if ((s.Missing >= 2 || s.CheckAt != 0) && !s.Present)
                        s.Expiry = Now + duration * 1000L;
                    if (s.CheckAt != 0)
                    {
                        RecordSkill($"{row.Cells[1].Value} 圖示已出現");
                        s.ShowUntil = Now + 60000;
                        s.LastCast = $"補放成功 {s.SentAt} → {DateTime.Now:HH:mm:ss.fff}";
                        row.Cells[5].ToolTipText = $"送鍵 {s.SentAt}，第 {s.Attempts} 次，{s.LastCast}";
                        SkillStatus($"{row.Cells[2].Value} 送鍵 {s.SentAt}，第 {s.Attempts} 次");
                    }
                    s.Missing = s.Attempts = 0;
                    s.CheckAt = 0;
                    s.Failed = s.Acknowledged = false;
                    s.Present = true;
                    row.Cells[7].Value = "0";
                    row.Cells[5].Value = s.LastCast.Length > 0 && Now < s.ShowUntil ? s.LastCast : s.Expiry > Now ? $"生效中 · 約 {(s.Expiry-Now)/1000} 秒" : "生效中";
                    continue;
                }
                if (++s.Missing < (hovering ? 3 : 2)) { row.Cells[5].Value = "確認中"; continue; }
                s.Present = false;
                s.LastCast = "";
                if (s.Failed) continue;
                if (s.CheckAt > Now) { row.Cells[5].Value = "等待生效"; continue; }
                if (s.CheckAt != 0)
                {
                    s.CheckAt = 0;
                    row.Cells[7].Value = s.Attempts.ToString();
                    if (s.Attempts >= limit.Value)
                    {
                        RecordSkill($"{row.Cells[1].Value} 已達失敗上限");
                        s.Failed = true;
                        row.Cells[5].Value = "補放失敗 · 點此重試";
                        continue;
                    }
                }
                row.Cells[5].Value = "未偵測到";
                if (_test) continue;
                if (!Convert.ToBoolean(row.Cells[3].Value))
                {
                    // 由共用警報處理，避免多個技能同時發聲。
                    continue;
                }
                if (!KeyMap.TryGetValue(row.Cells[2].Value?.ToString() ?? "",out ushort key))
                { row.Cells[5].Value = "請指定按鍵"; continue; }
                queue.Add((row,key));
                row.Cells[5].Value = Manual ? "等待手動操作結束" : _paused ? "已暫停" :
                    _set3Cts != null ? "等待 Set 3" : $"排隊第 {queue.Count} 位";
            }
            queued = queue.Count > 0;
            bool casting = queued || rows.Any(r => r.DataGridView == grid && EnabledSkill(r) && r.Tag is Skill { CheckAt: > 0 });
            if (!_test && currentTemplate == 1 && _cts != null && casting && !Manual && !_paused)
            {
                yieldAttackUntil = Now + Math.Max(3000, (int)scan.Value * 2 + 1000);
                // 連按模式下 A 大多已放開，仍要等最後一次攻擊結束滿 1800 ms 才送技能。
                ReleaseAttack();
                long settled = AttackReadyAt(_attackReleasedAt);
                if (settled > Now)
                {
                    if (!resumeAttackAfterSkills)
                    {
                        resumeAttackAfterSkills = true;
                        RecordSkill("暫停 A，等待攻擊動作結束");
                    }
                    _skillUntil = Math.Max(_skillUntil, settled);
                    continue; // 重新辨識後才決定要送的技能，避免使用舊畫面。
                }
            }
            else yieldAttackUntil = 0;
            if (queued && !Blocked && _set3Cts == null)
            {
                var (pending, pendingKey) = queue[0];
                var s = (Skill)pending.Tag!;
                _skillUntil = Now + (int)castGap.Value;
                bool withAttack = currentTemplate == 1 && _cts != null && holdAttack.Checked;
                var sent = DateTime.Now;
                if (!await SendKeyHardwareAsync(pendingKey, token, hwnd, hold: withAttack ? 90 : 25, skillValid: () => _set3Cts == null && pending.DataGridView == grid && pending.Tag == s && EnabledSkill(pending)))
                {
                    _skillUntil = 0;
                    continue;
                }
                token.ThrowIfCancellationRequested();
                if (pending.DataGridView != grid || !EnabledSkill(pending) || pending.Tag != s) continue;
                s.Attempts++;
                RecordSkill($"{pending.Cells[1].Value} 送出 {pending.Cells[2].Value}，第 {s.Attempts} 次");
                s.SentAt = sent.ToString("HH:mm:ss.fff");
                // 長按攻擊時留足施法動畫時間，重試時再延長。
                int gap = (int)castGap.Value;
                if (withAttack) gap = Math.Max(gap, s.Attempts == 1 ? 1500 : 2000);
                _skillUntil = Now + gap;
                s.CheckAt = Now + (int)verify.Value;
                pending.Cells[5].Value = "補放中";
            }
        }
    }
}
