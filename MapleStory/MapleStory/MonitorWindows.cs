using System.Runtime.InteropServices;

namespace MapleStory;

public partial class Form1
{
    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hwnd);
    private readonly CheckBox showMp = Toggle("補魔時顯示 MP 浮窗", true);
    private CountdownOverlayForm? _mpPopup, _hpPopup;
    private Point? _mpPosition, _hpPosition;
    private readonly Button lockMp = new(), lockHp = new();
    private bool _lockMp, _lockHp;

    private void ToggleLock(bool hp)
    {
        if (hp) _lockHp = !_lockHp; else _lockMp = !_lockMp;
        ScheduleSave();
        RefreshMpPopup();
    }

    private void RefreshMpPopup()
    {
        RefreshBarPopup(true, ref _hpPopup);
        RefreshBarPopup(false, ref _mpPopup);
    }

    private void RefreshBarPopup(bool hp, ref CountdownOverlayForm? popup)
    {
        string name = hp ? "HP" : "MP";
        bool locked = hp ? _lockHp : _lockMp;
        (hp ? lockHp : lockMp).Text = locked ? $"解鎖 {name} 浮窗以拖曳" : $"鎖定 {name} 浮窗（點擊穿透）";
        if (_closing || _selecting || (hp ? _hpCts == null || !showHp.Checked : _mpMonitorCts == null || !showMp.Checked))
        {
            popup?.Hide();
            return;
        }
        if (popup == null)
        {
            var screen = Screen.FromControl(this).WorkingArea;
            var saved = hp ? _hpPosition : _mpPosition;
            popup = new CountdownOverlayForm
            {
                Text = $"{name} 浮窗",
                BackColor = hp ? Color.FromArgb(140, 25, 48) : Color.FromArgb(12, 52, 109),
            };
            popup.FitText($"{name}  100% / 100%");
            var size = popup.Size;
            popup.Location = saved is Point pos && Screen.AllScreens.Any(s => s.WorkingArea.Contains(new Rectangle(pos,size)))
                ? pos : new Point(screen.Left + 22, screen.Top + screen.Height/2 - (hp ? 2 : 1)*(popup.Height+12) - 55);
            popup.LocationChanged += (sender, _) =>
            {
                var location = ((Form)sender!).Location;
                if (hp) _hpPosition = location; else _mpPosition = location;
                ScheduleSave();
            };
        }
        if (popup.ClickThrough != locked) popup.ClickThrough = locked;
        int threshold = (int)(hp ? hpPercent : numMpThreshold).Value;
        int current = (hp ? hpBar : mpBar).Value;
        bool valid = IsGameWindowActive(out _) && (hp ? hpStatus : lblMpStatus).Text.StartsWith("目前 " + name);
        popup.SetText($"{name}  {(valid ? current.ToString() : "--")}% / {threshold}%");
        popup.SetHighlighted(valid && current < threshold);
        if (!popup.Visible) popup.Show();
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
        editTools.Enabled = monitor.Enabled = false;
        var previous = WindowState;
        try
        {
            WindowState = FormWindowState.Minimized;
            SetForegroundWindow(hwnd);
            await Task.Delay(600);
            if (_closing) return;
            var bounds = GetGameClientScreenRect(hwnd);
            var area = _strip;
            area.Offset(bounds.Location);
            if (_client != bounds.Size || !bounds.Contains(area))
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
            editTools.Enabled = monitor.Enabled = true;
            FinishCloseIfIdle();
        }
    }
}
