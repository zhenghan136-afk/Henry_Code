using System.Runtime.InteropServices;

namespace MapleStory;

public partial class Form1
{
    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hwnd);

    // HP、MP、Set 3 倒數與警報合併成同一個浮窗，只需要調整一次位置、鎖定一次。
    private readonly CheckBox showVitals = Toggle("顯示 HP／MP 浮窗", true);
    private readonly CheckBox showMp = Toggle("顯示 MP", true);
    private StatusOverlayForm? _statusOverlay;
    private Point? _overlayPosition;
    private bool _overlayLocked;
    private readonly Button lockOverlay = new();
    private string _set3OverlayText = "倒數：未開始";
    private bool _set3OverlayHighlight;
    private string? _alertText;

    private static readonly Color HpAccent = Color.FromArgb(255, 96, 104), MpAccent = Color.FromArgb(88, 160, 255),
        Set3Accent = Color.FromArgb(255, 196, 64), AlertAccent = Color.FromArgb(255, 122, 60);

    private void ToggleOverlayLock()
    {
        _overlayLocked = !_overlayLocked;
        ScheduleSave();
        RefreshOverlay();
    }

    private void ResetOverlayPosition()
    {
        if (_statusOverlay != null) _statusOverlay.Location = DefaultOverlayLocation(_statusOverlay.Size);
        _overlayPosition = null;
        ScheduleSave();
    }

    // 目前讀值；未監控或讀值無效（遊戲不在前景、量測失敗）時回傳 null。
    private int? VitalReading(bool hp)
    {
        if (hp ? _hpCts == null : _mpMonitorCts == null) return null;
        string name = hp ? "HP" : "MP";
        bool valid = IsGameWindowActive(out _) && (hp ? hpStatus : lblMpStatus).Text.StartsWith("目前 " + name);
        return valid ? (hp ? hpBar : mpBar).Value : null;
    }

    private OverlayRow VitalRow(bool hp)
    {
        int threshold = (int)(hp ? hpPercent : numMpThreshold).Value;
        if ((hp ? _hpCts : _mpMonitorCts) == null)
            return new OverlayRow(hp ? "HP" : "MP", $"未監控 · 門檻 {threshold}%", hp ? HpAccent : MpAccent, false);
        if (!hp && _mpGuard.IsStopped)
            return new OverlayRow("MP", "見底 · 已暫停補魔", MpAccent, true);
        int? current = VitalReading(hp);
        return new OverlayRow(hp ? "HP" : "MP", $"{(current?.ToString() ?? "--")}% / {threshold}%",
            hp ? HpAccent : MpAccent, current < threshold);
    }

    private long _previewUntil;
    private readonly Button previewOverlay = new() { Text = "預覽浮窗（15 秒）" };

    private void ToggleOverlayPreview()
    {
        _previewUntil = _previewUntil > Now ? 0 : Now + 15000;
        RefreshOverlay();
    }

    private void RefreshOverlay()
    {
        lockOverlay.Text = _overlayLocked ? "解鎖浮窗以勾選或拖曳" : "鎖定浮窗（點擊穿透）";
        bool preview = _previewUntil > Now;
        previewOverlay.Text = preview ? "結束預覽" : "預覽浮窗（15 秒）";
        var rows = new List<OverlayRow>();
        // 框選畫面時一律隱藏，避免浮窗被拍進校準快照
        if (!_closing && !_selecting)
        {
            if (preview)
                rows.Add(new OverlayRow("預覽", "模擬數值 · 不會觸發補給", Set3Accent, false));
            if (preview && _hpCts == null) rows.Add(new OverlayRow("HP", "85%（模擬）", HpAccent, false));
            if (preview && _mpMonitorCts == null) rows.Add(new OverlayRow("MP", "60%（模擬）", MpAccent, false));
            if (showVitals.Checked && showHp.Checked && (!preview || _hpCts != null)) rows.Add(VitalRow(true));
            if (showVitals.Checked && showMp.Checked && (!preview || _mpMonitorCts != null)) rows.Add(VitalRow(false));
            if (chkOverlay.Checked && (currentTemplate == 3 || _set3CountdownTimer.Enabled))
                rows.Add(new OverlayRow("Set 3", _set3OverlayText, Set3Accent, _set3OverlayHighlight));
            if (_alertText != null && floating.Checked)
                rows.Add(new OverlayRow("警報", _alertText, AlertAccent, true));
        }
        if (rows.Count == 0)
        {
            _statusOverlay?.Hide();
            return;
        }
        if (_statusOverlay == null || _statusOverlay.IsDisposed)
        {
            var overlay = new StatusOverlayForm();
            overlay.SupplyChanged += (hp, enabled) =>
            {
                var monitor = hp ? hpEnabled : chkMpMonitor;
                if (!_closing && !_selecting && !_overlayLocked && monitor.Enabled &&
                    (!enabled || Now >= _previewUntil))
                    monitor.Checked = enabled;
                RefreshOverlay();
            };
            overlay.SetRows(rows);
            var size = overlay.Size;
            overlay.Location = _overlayPosition is Point pos && Screen.AllScreens.Any(s => s.WorkingArea.Contains(new Rectangle(pos, size)))
                ? pos : DefaultOverlayLocation(size);
            overlay.LocationChanged += (_, _) =>
            {
                _overlayPosition = overlay.Location;
                ScheduleSave();
            };
            _statusOverlay = overlay;
        }
        _statusOverlay.SyncSupply(hpEnabled.Checked, chkMpMonitor.Checked,
            hpEnabled.Enabled && (!preview || hpEnabled.Checked),
            chkMpMonitor.Enabled && (!preview || chkMpMonitor.Checked));
        _statusOverlay.SetRows(rows);
        if (_statusOverlay.ClickThrough != _overlayLocked) _statusOverlay.ClickThrough = _overlayLocked;
        if (!_statusOverlay.Visible) _statusOverlay.Show();
    }

    // 已知版面的小地圖約佔左上四分之一高度，預留間距給不同縮放。
    private static Point LeftBelowMap(Rectangle area, Size size)
    {
        int x = area.Left + Math.Min(20, Math.Max(0, area.Width - size.Width));
        int y = area.Top + Math.Min(area.Height * 31 / 100, Math.Max(0, area.Height - size.Height - 12));
        return new Point(x,y);
    }

    private Point DefaultOverlayLocation(Size size)
    {
        IntPtr gameHwnd = FindGameWindow();
        if (gameHwnd != IntPtr.Zero)
        {
            Rectangle clientRect = GetGameClientScreenRect(gameHwnd);
            var visible = Rectangle.Intersect(clientRect, Screen.FromHandle(gameHwnd).WorkingArea);
            if (visible.Width >= size.Width && visible.Height >= size.Height)
                return LeftBelowMap(visible, size);
        }
        Rectangle screen = Screen.FromControl(this).WorkingArea;
        return LeftBelowMap(screen, size);
    }

    private static bool HasPattern(Bitmap sample)
    {
        int min = 255, max = 0;
        for (int j = 0; j < sample.Height; j += 2)
        for (int i = 0; i < sample.Width; i += 2)
        {
            var color = sample.GetPixel(i,j);
            int v = (color.R + color.G + color.B) / 3;
            min = Math.Min(min, v);
            max = Math.Max(max, v);
        }
        return max - min >= 35;
    }

    private async Task PreviewIcons()
    {
        if (_strip.IsEmpty) { SkillStatus("請先框選完整技能列。"); return; }
        if (HasActiveWork || _set3CountdownTimer.Enabled) { SkillStatus("請先停止模式和監控再擷取。"); return; }
        RefreshWindowKeyword();
        var hwnd = FindGameWindow();
        if (hwnd == IntPtr.Zero) { SkillStatus("找不到遊戲視窗。"); return; }
        _selecting = true;
        editTools.Enabled = testSkills.Enabled = false;
        var previous = WindowState;
        try
        {
            WindowState = FormWindowState.Minimized;
            SetForegroundWindow(hwnd);
            await Task.Delay(600);
            if (_closing) return;
            var bounds = GetGameClientScreenRect(hwnd);
            var area = SkillArea(bounds);
            if (area.IsEmpty || !bounds.Contains(area))
            { SkillStatus("遊戲尺寸已變更，請重新校準技能列。"); return; }
            if (GetForegroundWindow() != hwnd || !VisibleArea(hwnd, area))
            { SkillStatus("技能列被遮蔽。請先切回遊戲，再回助手按預覽新增。"); return; }
            using var snapshot = CaptureStrip(area);
            WindowState = previous;
            Activate();
            using var dialog = new Form { Text = "技能列預覽", StartPosition = FormStartPosition.CenterParent,
                Font = Font, BackColor = Color.White, MinimizeBox = false, MaximizeBox = false,
                FormBorderStyle = FormBorderStyle.FixedDialog };
            int width = Math.Min(Math.Max(780, snapshot.Width + 40), Screen.FromControl(this).WorkingArea.Width - 90);
            int height = Math.Clamp(snapshot.Height, 130, 350);
            dialog.ClientSize = new Size(width, height + 175);
            var label = Put(dialog, new Label { Text = "點選圖示中央即可加入，可連續選取。新增項目預設不自動補放。" }, 20, 8, width - 40, 52);
            var view = Put(dialog, new PictureBox { Image = snapshot, SizeMode = PictureBoxSizeMode.Zoom,
                Cursor = Cursors.Cross, BackColor = Mist }, 20, 65, width - 40, height);
            var side = Number(Math.Clamp(snapshot.Height / 3, 16, 48), 16, Math.Min(180, Math.Min(snapshot.Width, snapshot.Height)));
            Field(dialog, "擷取邊長 (px)", side, height + 90);
            ActionButton(dialog, "完成", width - 180, height + 88, 154, (_, _) => dialog.Close()).Height = 52;
            view.MouseClick += (_, e) =>
            {
                if (e.Button != MouseButtons.Left) return;
                double scale = Math.Min((double)view.Width / snapshot.Width, (double)view.Height / snapshot.Height);
                int x = (int)((e.X - view.Width / 2.0) / scale + snapshot.Width / 2.0);
                int y = (int)((e.Y - view.Height / 2.0) / scale + snapshot.Height / 2.0);
                int n = (int)side.Value;
                var crop = new Rectangle(x - n/2, y - n/2, n, n);
                if (!new Rectangle(Point.Empty, snapshot.Size).Contains(crop))
                { label.Text = "超出技能列，請點圖示中央或調小邊長。"; return; }
                using var sample = snapshot.Clone(crop, snapshot.PixelFormat);
                if (!HasPattern(sample)) { label.Text = "選取區域缺少圖案，請重新點選。"; return; }
                AddSkill(new Bitmap(sample), $"技能 {grid.Rows.Count + 1}", "A", false, 240);
                label.Text = $"清單已有 {grid.Rows.Count} 個圖示。可繼續點選，或按完成後測試辨識。";
            };
            dialog.ShowDialog(this);
            SkillStatus($"清單共有 {grid.Rows.Count} 個圖示。請測試辨識後設定按鍵。");
        }
        catch (Exception ex) { SkillStatus(ex.Message); }
        finally
        {
            _selecting = false;
            if (!_closing) WindowState = previous;
            editTools.Enabled = testSkills.Enabled = true;
            FinishCloseIfIdle();
        }
    }
}
