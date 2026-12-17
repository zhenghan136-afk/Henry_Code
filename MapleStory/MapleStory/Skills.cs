using System.Runtime.InteropServices;

namespace MapleStory;

public partial class Form1
{
    private readonly DataGridView grid = new();
    private readonly Panel editTools = new();
    private Rectangle _strip;
    private Size _client;
    private bool _selecting, _test;
    private CancellationTokenSource? _skillCts;
    private string _skillMessage = "請先校準技能列，再擷取每個圖示。";
    private static readonly Dictionary<string, ushort> KeyMap = new(PotionKeyMap) { ["Space"] = 32, ["Page Up"] = 33, ["Delete"] = 46 };
    private sealed class Skill(Bitmap image)
    {
        public readonly IconMatcher Icon = new(image);
        public int Missing, Attempts;
        public bool Failed, Present, Acknowledged;
        public long CheckAt, Expiry;
    }

    private void BuildSkills(Control page)
    {
        Put(page, monitor, 16, 6, 178);
        Put(page, sound, 205, 6, 143);
        Put(page, floating, 360, 6, 136);
        ActionButton(page, "解除警報", 650, 6, 131, (_, _) => ClearAlarm());
        ActionButton(page, "重新嘗試", 791, 6, 151, (_, _) =>
        {
            foreach (DataGridViewRow row in grid.Rows)
                if (row.Tag is Skill s && s.Failed) ResetSkill(row);
            ClearAlarm();
        });
        Put(page, editTools, 14, 49, 935, 43);
        ActionButton(editTools, "校準技能列", 0, 1, 164, async (_, _) => await SelectSkill(true));
        ActionButton(editTools, "預覽新增", 173, 1, 152, async (_, _) => await PreviewIcons());
        ActionButton(editTools, "重新擷取", 334, 1, 149, async (_, _) => await SelectSkill(false, true));
        ActionButton(editTools, "刪除選取", 492, 1, 150, (_, _) =>
        {
            if (grid.CurrentRow is not { } row) return;
            var image = (Bitmap)row.Cells[0].Value;
            grid.Rows.Remove(row);
            image.Dispose();
        });
        ActionButton(editTools, "手動框選", 653, 1, 105, async (_, _) => await SelectSkill(false));
        ActionButton(editTools, "測試辨識（不送鍵）", 765, 1, 160, (_, _) => { _test = true; monitor.Checked = true; });
        Put(page, grid, 16, 96, 925, 203);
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
        grid.Columns.Add(new DataGridViewComboBoxColumn { HeaderText = "按鍵", DataSource = KeyMap.Keys.Order().ToArray(), Width = 120 });
        grid.Columns.Add(new DataGridViewCheckBoxColumn { HeaderText = "補放", Width = 64 });
        grid.Columns.Add("duration", "持續秒數");
        grid.Columns.Add("result", "狀態 / 估計剩餘");
        grid.Columns[5].Width = 215;
        grid.Columns.Add("score", "相似度");
        grid.Columns.Add("fails", "失敗");
        grid.Columns[7].Width = 77;
        foreach (DataGridViewColumn c in grid.Columns)
        {
            c.SortMode = DataGridViewColumnSortMode.NotSortable;
            if (c.Index >= 5) c.ReadOnly = true;
        }
        Field(page, "偵測 (ms)", scan, 308, 16);
        Field(page, "確認 (ms)", verify, 308, 342);
        Caption(page, "失敗上限", 694, 308, 114);
        Put(page, limit, 818, 310, 120);
        Put(page, skillInfo, 16, 352, 925, 48);
        Caption(page, "雙擊編輯名稱及持續秒數。首次看見圖示時剩餘時間未知。測試模式需切回遊戲，取消勾選即可結束。", 16, 410, 930);
        monitor.CheckedChanged += MonitorChanged;
        FormClosed += (_, _) => { foreach (DataGridViewRow r in grid.Rows) ((Bitmap)r.Cells[0].Value).Dispose(); };
    }

    private readonly Label skillInfo = new() { ForeColor = Blue, Text = "先校準完整技能列，再框選單一圖示。可用 Esc 取消。" };
    private void AddSkill(Bitmap bmp, string name, string key, bool auto, int duration)
    {
        int index = grid.Rows.Add(bmp, name, key, auto, duration.ToString(), "待機", "—", "0");
        grid.Rows[index].Tag = new Skill(bmp);
        ScheduleSave();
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
        editTools.Enabled = monitor.Enabled = false;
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
            else AddSkill(bmp, $"技能 {grid.Rows.Count + 1}", "A", false, 240);
            ScheduleSave();
            SkillStatus($"已擷取，共 {grid.Rows.Count} 個圖示。請設定快捷鍵並測試辨識。");
        }
        catch (Exception ex) { SkillStatus(ex.Message); MessageBox.Show(ex.Message); }
        finally { editTools.Enabled = monitor.Enabled = true; }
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

    private async void MonitorChanged(object? sender, EventArgs args)
    {
        if (!monitor.Checked)
        {
            if (_skillCts != null) { monitor.Enabled = false; _skillCts.Cancel(); }
            return;
        }
        grid.EndEdit();
        if (_closing || _skillCts != null) return;
        using var cts = new CancellationTokenSource();
        _skillCts = cts;
        grid.ReadOnly = true;
        editTools.Enabled = txtWindowTitle.Enabled = false;
        try
        {
            if (_strip.IsEmpty) throw new InvalidOperationException("請先按「校準技能列」，框選整排技能。");
            if (grid.Rows.Count == 0) throw new InvalidOperationException("已校準範圍，尚無圖示。請按「預覽新增」，點選需要監控的圖示中央。");
            foreach (DataGridViewRow row in grid.Rows)
            {
                if (!int.TryParse(row.Cells[4].Value?.ToString(), out int sec) || sec < 1 || sec > 86400 ||
                    !KeyMap.ContainsKey(row.Cells[2].Value?.ToString() ?? ""))
                    throw new InvalidOperationException("請設定按鍵及 1～86400 秒的持續時間。");
                var bmp = (Bitmap)row.Cells[0].Value;
                if (bmp.Width > _strip.Width || bmp.Height > _strip.Height)
                    throw new InvalidOperationException("校準範圍小於技能圖示，請重新校準。");
                ResetSkill(row);
            }
            RefreshWindowKeyword();
            await WatchSkills(cts.Token);
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested) { SkillStatus("技能監控已停止"); }
        catch (Exception ex) { SkillStatus(ex.Message); }
        finally
        {
            _skillCts = null;
            _skillUntil = 0;
            _test = false;
            grid.ReadOnly = false;
            foreach (DataGridViewColumn c in grid.Columns) c.ReadOnly = c.Index == 0 || c.Index >= 5;
            monitor.Checked = false;
            monitor.Enabled = editTools.Enabled = true;
            txtWindowTitle.Enabled = !HasActiveWork;
            FinishCloseIfIdle();
        }
    }

    private async Task WatchSkills(CancellationToken token)
    {
        while (true)
        {
            await Task.Delay((int)scan.Value, token);
            if (_selecting) continue;
            if (!IsGameWindowActive(out var hwnd)) { SkillStatus("等待遊戲視窗回到前景"); continue; }
            var bounds = GetGameClientScreenRect(hwnd);
            var area = _strip;
            area.Offset(bounds.Location);
            if (_client != bounds.Size || !bounds.Contains(area) || !VisibleArea(hwnd, area))
            { SkillStatus("技能列被遮蔽或尺寸已變更，已暫停判定。"); continue; }

            var rows = grid.Rows.Cast<DataGridViewRow>().ToArray();
            var icons = rows.Select(r => ((Skill)r.Tag!).Icon).ToArray();
            int[] scores;
            try
            {
                scores = await Task.Run(() =>
                {
                    using var bmp = CaptureStrip(area);
                    var frame = new IconMatcher(bmp);
                    return icons.Select(i => frame.Score(i, token)).ToArray();
                }, token);
            }
            catch (System.ComponentModel.Win32Exception ex) { SkillStatus(ex.Message); continue; }
            token.ThrowIfCancellationRequested();
            if (GetForegroundWindow() != hwnd || bounds != GetGameClientScreenRect(hwnd) || !VisibleArea(hwnd, area)) continue;
            SkillStatus(_test ? "測試辨識中，技能監控不送鍵" : $"已辨識 {scores.Count(v => v >= 90)} / {rows.Length} 個圖示");
            for (int i = 0; i < rows.Length; i++)
            {
                var row = rows[i];
                var s = (Skill)row.Tag!;
                row.Cells[6].Value = scores[i] + "%";
                if (scores[i] >= 90)
                {
                    if ((s.Missing >= 2 || s.CheckAt != 0) && !s.Present)
                        s.Expiry = Now + Convert.ToInt32(row.Cells[4].Value) * 1000L;
                    s.Missing = s.Attempts = 0;
                    s.CheckAt = 0;
                    s.Failed = s.Acknowledged = false;
                    s.Present = true;
                    row.Cells[7].Value = "0";
                    row.Cells[5].Value = s.Expiry > Now ? $"生效中 · 約 {(s.Expiry - Now)/1000} 秒" : "生效中";
                    continue;
                }
                if (++s.Missing < 2) { row.Cells[5].Value = "確認中"; continue; }
                s.Present = false;
                if (s.Failed) continue;
                if (s.CheckAt > Now) { row.Cells[5].Value = "等待生效"; continue; }
                if (s.CheckAt != 0)
                {
                    s.CheckAt = 0;
                    row.Cells[7].Value = s.Attempts.ToString();
                    if (s.Attempts >= limit.Value)
                    {
                        s.Failed = true;
                        row.Cells[5].Value = "補放失敗 · 已停用";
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
                if (Manual || _paused || Now < _skillUntil || _set3Cts != null) continue;
                ushort key = KeyMap[(string)row.Cells[2].Value];
                _skillUntil = Now + (int)verify.Value;
                await SendKeyHardwareAsync(key, token, hwnd, skill: true);
                token.ThrowIfCancellationRequested();
                if (GetForegroundWindow() != hwnd || Manual || _paused) break;
                s.Attempts++;
                s.CheckAt = _skillUntil = Now + (int)verify.Value;
                row.Cells[5].Value = "補放中";
            }
        }
    }
}
