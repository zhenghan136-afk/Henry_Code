namespace MapleStory;

public partial class Form1
{
    private readonly CheckBox startMp = Toggle("啟動助手時開啟 MP 監控");
    private readonly CheckBox startSkills = Toggle("啟動助手時開啟技能監控");
    private readonly Label saveStatus = new() { Text = "變更設定後自動儲存", ForeColor = Color.SeaGreen };
    private readonly System.Windows.Forms.Timer _saveTimer = new() { Interval = 350 };
    private bool _loading, _watching, _loadFailed;

    private void BuildSettingsPage(Control page)
    {
        Caption(page, "啟動選項", 24, 16, 400, true);
        Put(page, startMp, 24, 63, 295);
        Put(page, startSkills, 328, 63, 295);
        Put(page, startHp, 634, 63, 300);
        Caption(page, "下次啟動生效。技能補放、自動補血和補魔可能在切回遊戲時送鍵。F11 可停止全部。", 24, 109, 915);
        Caption(page, "備份與換電腦", 24, 181, 410, true);
        Caption(page, "匯出檔包含設定、HP 和 MP 校準及技能圖示。換電腦後請確認遊戲尺寸和介面縮放。", 24, 228, 915);
        ActionButton(page, "立即儲存", 24, 289, 192, (_, _) => SaveSettings());
        ActionButton(page, "匯出設定", 235, 289, 192, ExportSettings);
        ActionButton(page, "匯入設定", 446, 289, 192, ImportSettings);
        Put(page, saveStatus, 24, 348, 910, 60);
        Caption(page, "本機位置    %LOCALAPPDATA%\\MapleStoryHelper\\settings.json", 24, 416, 900);
        Disposed += (_, _) => _saveTimer.Dispose();
    }

    private void WatchSettings(string? autosavePath = null)
    {
        if (_watching) return;
        _watching = true;
        void Changed(object? sender, EventArgs e) => ScheduleSave();
        foreach (var c in Numbers.Values) c.ValueChanged += Changed;
        foreach (var c in Checks.Values) c.CheckedChanged += Changed;
        foreach (var c in new[] { cmbTemplate, cmbMpPotionKey, hpKey, direction }) c.SelectedIndexChanged += Changed;
        txtWindowTitle.TextChanged += Changed;
        grid.RowsRemoved += (_, _) => ScheduleSave();
        grid.CellValueChanged += (_, e) =>
        {
            // 狀態、相似度與失敗計數是即時資料，不寫入設定檔。
            if (e.RowIndex >= 0 && e.ColumnIndex is >= 0 and <= 4) ScheduleSave();
        };
        grid.CurrentCellDirtyStateChanged += (_, _) =>
        {
            if (grid.IsCurrentCellDirty && grid.CurrentCell is DataGridViewCheckBoxCell or DataGridViewComboBoxCell)
                grid.CommitEdit(DataGridViewDataErrorContexts.Commit);
        };
        _saveTimer.Tick += (_, _) =>
        {
            _saveTimer.Stop();
            if (!_closing && !_loading && !_loadFailed) SaveSettings(autosavePath, automatic: true);
        };
    }

    private void ScheduleSave()
    {
        if (!_watching || _loading || _closing || IsDisposed || Disposing) return;
        if (_loadFailed) { saveStatus.Text = "原設定載入失敗，請匯入備份或按立即儲存以覆蓋。"; return; }
        saveStatus.Text = "等待儲存…";
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    private void StartSelectedMonitors()
    {
        if (_loadFailed) return;
        if (startHp.Checked)
        {
            if (_hp != null && hpKey.SelectedIndex >= 0) hpEnabled.Checked = true;
            else hpStatus.Text = "請先校準 HP 並指定按鍵。";
        }
        if (startMp.Checked)
        {
            if (_mpBarCalibrated) chkMpMonitor.Checked = true;
            else lblMpStatus.Text = "尚未啟動 MP 監控，請先校準。";
        }
        if (startSkills.Checked)
        {
            if (!_strip.IsEmpty && grid.Rows.Count > 0) monitor.Checked = true;
            else SkillStatus("尚未啟動技能監控，請先校準並新增圖示。");
        }
    }

    private void ExportSettings(object? sender, EventArgs e)
    {
        using var dialog = new SaveFileDialog { Filter = "JSON 設定檔|*.json", FileName = "MapleStory-settings.json" };
        if (dialog.ShowDialog(this) == DialogResult.OK && SaveSettings(dialog.FileName))
            MessageBox.Show(this, "已匯出設定和技能圖示。");
    }

    private void ImportSettings(object? sender, EventArgs e)
    {
        if (HasActiveWork || _set3CountdownTimer.Enabled)
        {
            MessageBox.Show(this, "請先按 F11 停止模式與監控再匯入。");
            return;
        }
        using var dialog = new OpenFileDialog { Filter = "JSON 設定檔|*.json" };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        if (MessageBox.Show(this, "匯入將取代目前的設定、校準和技能清單。確定繼續？",
            "匯入設定", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
        if (!HasActiveWork && !_set3CountdownTimer.Enabled && RestoreSettings(dialog.FileName) && SaveSettings())
            MessageBox.Show(this, "匯入完成。監控仍為關閉，啟動選項將在下次開啟助手時生效。");
    }
}
