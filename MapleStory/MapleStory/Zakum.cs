namespace MapleStory;

public partial class Form1
{
    // 勾選即倒數，歸零後等待重設。
    // 它只是提醒，不會送出任何按鍵，所以不受 F11、暫停或手動接管影響。
    private readonly CheckBox zakum = Toggle("炎魔 黑水");
    private ZakumTimerForm? _zakumForm;
    private Point? _zakumPosition;
    private const int ZakumHotkeyId = 7779;
    private readonly ComboBox zakumKey = new BindingCombo() { DropDownStyle = ComboBoxStyle.DropDownList };
    private Keys _registeredZakumKey;

    private void BuildZakum(Control home)
    {
        Put(home, zakum, 22, 410, 126);
        Caption(home, "40 秒重設鍵", 150, 410, 106);
        Put(home, zakumKey, 258, 413, 78);
        zakumKey.Items.AddRange(new object[] { NoKey, "F1", "F2", "F3", "F4", "F6", "F7", "F8", "F9", "F10" });
        zakumKey.SelectedItem = "F8";
        zakum.CheckedChanged += ZakumChanged;
        zakumKey.SelectedIndexChanged += (_, _) => { BindZakumKey(); ScheduleSave(); };
        hpKey.SelectedIndexChanged += (_, _) => BindZakumKey();
        cmbMpPotionKey.SelectedIndexChanged += (_, _) => BindZakumKey();
        grid.CellValueChanged += (_, e) => { if (e.ColumnIndex == 2) BindZakumKey(); };
        grid.RowsRemoved += (_, _) => BindZakumKey();
    }

    private void BindZakumKey()
    {
        if (_registeredZakumKey != Keys.None)
        {
            UnregisterHotKey(Handle, ZakumHotkeyId);
            _registeredZakumKey = Keys.None;
        }
        if (!zakum.Checked || _closing || _loading) return;
        string name = zakumKey.Text;
        if (!Enum.TryParse<Keys>(name, out var key)) { _zakumForm?.SetShortcut(""); return; }
        bool conflict = hpKey.Text == name || cmbMpPotionKey.Text == name ||
            grid.Rows.Cast<DataGridViewRow>().Any(r => r.Cells[2].Value as string == name);
        const uint noRepeat = 0x4000;
        if (!conflict && RegisterHotKey(Handle, ZakumHotkeyId, noRepeat, (uint)key))
        {
            _registeredZakumKey = key;
            _zakumForm?.SetShortcut(name);
        }
        else _zakumForm?.SetShortcut(null);
    }

    private void ZakumChanged(object? sender, EventArgs e)
    {
        if (!zakum.Checked)
        {
            BindZakumKey();
            _zakumForm?.Stop();
            _zakumForm?.Hide();
            return;
        }
        if (_zakumForm == null || _zakumForm.IsDisposed)
        {
            var form = new ZakumTimerForm();
            var size = form.Size;
            form.Location = _zakumPosition is Point pos && Screen.AllScreens.Any(s => s.WorkingArea.Contains(new Rectangle(pos, size)))
                ? pos : DefaultZakumLocation(size);
            form.LocationChanged += (_, _) =>
            {
                _zakumPosition = form.Location;
                ScheduleSave();
            };
            _zakumForm = form;
        }
        BindZakumKey();
        _zakumForm.Restart();
        RefreshZakum();
    }

    // 由儀表板每 200 ms 呼叫：框選校準畫面時暫時隱藏，避免被拍進快照（倒數照常進行）
    private void RefreshZakum()
    {
        if (_zakumForm == null || _zakumForm.IsDisposed) return;
        bool show = zakum.Checked && !_selecting && !_closing;
        if (show && !_zakumForm.Visible) _zakumForm.Show();
        else if (!show && _zakumForm.Visible) _zakumForm.Hide();
    }

    // 預設擺在遊戲視窗客戶區上方中央；找不到遊戲視窗就擺在主螢幕上方中央
    private Point DefaultZakumLocation(Size size)
    {
        IntPtr gameHwnd = FindGameWindow();
        Rectangle area = Screen.FromControl(this).WorkingArea;
        if (gameHwnd != IntPtr.Zero)
        {
            Rectangle client = GetGameClientScreenRect(gameHwnd);
            if (client.Width > size.Width && client.Height > size.Height) area = client;
        }
        return new Point(area.X + (area.Width - size.Width) / 2, area.Y + 120);
    }
}
