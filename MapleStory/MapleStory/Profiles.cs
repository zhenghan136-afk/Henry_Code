namespace MapleStory;

public partial class Form1
{
    private readonly Dictionary<string, Preferences> _others = new(StringComparer.OrdinalIgnoreCase);
    private string _profileName = "預設";
    private readonly ComboBox profiles = new() { DropDownStyle = ComboBoxStyle.DropDownList };

    private readonly Label bindingWarning = new() { ForeColor = Color.Firebrick };
    private void CheckBindings()
    {
        if (_loading) return;
        var keys = grid.Rows.Cast<DataGridViewRow>()
            .Where(r => EnabledSkill(r) && r.Cells[3].Value is true)
            .Select(r => r.Cells[2].Value as string)
            .Append(hpKey.Text).Append(cmbMpPotionKey.Text);
        var duplicates = keys.Where(k => !string.IsNullOrEmpty(k) && k != NoKey)
            .GroupBy(k => k).Where(g => g.Count() > 1).Select(g => g.Key).ToArray();
        bindingWarning.Text = duplicates.Length == 0 ? "" : "重複按鍵，請確認  " + string.Join("、", duplicates);
    }

    private void BuildProfiles()
    {
        Caption(this, "角色", 554, 12, 54);
        Put(this, profiles, 610, 14, 176);
        ActionButton(this, "新增", 795, 10, 84, (_, _) => EditProfile(true));
        ActionButton(this, "重新命名", 888, 10, 96, (_, _) => EditProfile(false));
        RefreshProfiles();
        profiles.SelectionChangeCommitted += (_, _) =>
        {
            string target = (string)profiles.SelectedItem!;
            if (target == _profileName) return;
            profiles.SelectedItem = _profileName;
            if (CanChangeProfile() && SwitchProfile(target, _others[target])) SaveSettings();
        };
        Put(this, bindingWarning, 718, 581, 264, 38);
        bindingWarning.BringToFront();
        bindingWarning.TextChanged += (_, _) => bindingWarning.Visible = bindingWarning.Text.Length > 0;
        bindingWarning.Visible = false;
        hpKey.SelectedIndexChanged += (_, _) => CheckBindings();
        cmbMpPotionKey.SelectedIndexChanged += (_, _) => CheckBindings();
        grid.RowsRemoved += (_, _) => CheckBindings();
        grid.CellValueChanged += (_, e) => { if (e.ColumnIndex is 2 or 3 or 8) CheckBindings(); };
        KeyPreview = true;
        KeyDown += (_, e) =>
        {
            if (CaptureBinding(e.KeyData)) e.SuppressKeyPress = true;
        };
    }

    private void RefreshProfiles()
    {
        profiles.Items.Clear();
        profiles.Items.AddRange(_others.Keys.Append(_profileName).Order().Cast<object>().ToArray());
        profiles.SelectedItem = _profileName;
    }

    private bool CanChangeProfile()
    {
        if (_loadFailed) { MessageBox.Show(this, "請先匯入備份或立即儲存目前設定。"); return false; }
        if (!HasActiveWork && !_set3CountdownTimer.Enabled && !zakum.Checked && editTools.Enabled)
            return grid.EndEdit();
        MessageBox.Show(this, "請先停止模式、監控和倒數，再切換角色。");
        return false;
    }

    private void EditProfile(bool create)
    {
        if (!CanChangeProfile()) return;
        string name = Microsoft.VisualBasic.Interaction.InputBox(
            create ? "沿用目前參數與校準，清空新角色的技能清單並關閉啟動監控。請輸入角色名稱。" : "請輸入新的角色名稱。",
            create ? "新增角色" : "重新命名", create ? "" : _profileName).Trim();
        if (name.Length == 0 || !CanChangeProfile()) return;
        if (name.Length > 32 || _others.ContainsKey(name) || create && name.Equals(_profileName, StringComparison.OrdinalIgnoreCase))
        {
            MessageBox.Show(this, "請使用未重複的角色名稱，最多 32 個字。");
            return;
        }
        if (create)
        {
            var fresh = CaptureProfile() with { Icons = new(), Strip = Rectangle.Empty, Client = Size.Empty };
            fresh.Checks["startHp"] = fresh.Checks["startMp"] = fresh.Checks["startSkills"] = false;
            if (!SwitchProfile(name, fresh)) return;
        }
        else
        {
            _profileName = name;
            RefreshProfiles();
        }
        SaveSettings();
    }

    private bool SwitchProfile(string name, Preferences target)
    {
        var previous = CaptureProfile();
        if (!RestoreSettings(selected: target)) return false;
        _others.Remove(name);
        _others.Add(_profileName, previous);
        _profileName = name;
        RefreshProfiles();
        RefreshDashboard();
        return true;
    }

    private sealed class BindingCombo : ComboBox
    {
        protected override void WndProc(ref Message m)
        {
            // 點文字可直接按鍵，右側箭頭仍可展開清單。
            if (m.Msg == 0x201 && (m.LParam.ToInt64() & 65535) < ClientSize.Width - SystemInformation.VerticalScrollBarWidth)
            {
                Focus();
                return;
            }
            base.WndProc(ref m);
        }
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData) =>
        CaptureBinding(keyData) || base.ProcessCmdKey(ref msg, keyData);

    private bool CaptureBinding(Keys key)
    {
        if ((key & Keys.Modifiers) != 0 || key is Keys.Tab or Keys.Escape or Keys.Enter) return false;
        if (grid.ContainsFocus && !grid.ReadOnly && grid.CurrentCell is { ColumnIndex: 2 })
            return ApplyBinding(key, null);
        ComboBox? box = hpKey.ContainsFocus ? hpKey : cmbMpPotionKey.ContainsFocus ? cmbMpPotionKey :
            zakumKey.ContainsFocus ? zakumKey : null;
        return box != null && ApplyBinding(key, box);
    }

    private bool ApplyBinding(Keys key, ComboBox? box)
    {
        bool clear = key == Keys.Back;
        string? name = KeyMap.FirstOrDefault(p => p.Value == (ushort)key).Key;
        if (!clear && name == null) return false;
        if (box == null && grid.CurrentCell is { ColumnIndex: 2 } cell)
        {
            if (grid.EditingControl is ComboBox { DroppedDown: true } || !grid.EndEdit()) return false;
            cell.Value = clear ? NoKey : name;
            return true;
        }
        if (box == null || box.DroppedDown) return false;
        if (clear)
        {
            if (box == hpKey) hpEnabled.Checked = false;
            if (box == cmbMpPotionKey) chkMpMonitor.Checked = false;
            box.SelectedItem = box == zakumKey ? NoKey : null;
        }
        else if (box.Items.Contains(name!)) box.SelectedItem = name;
        else return false;
        return true;
    }
}
