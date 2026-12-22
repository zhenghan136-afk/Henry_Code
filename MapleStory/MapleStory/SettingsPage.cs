namespace MapleStory;

public partial class Form1
{
    private readonly CheckBox startMp = Toggle("按「開始」時開啟 MP 監控");
    private readonly CheckBox startSkills = Toggle("按「開始」時開啟技能監控");
    private readonly Label saveStatus = new() { Text = "變更設定後自動儲存", ForeColor = Color.SeaGreen };
    private readonly System.Windows.Forms.Timer _saveTimer = new() { Interval = 350 };
    private bool _loading, _watching, _loadFailed;

    private void BuildSettingsPage(Control page)
    {
        Caption(page, "啟動選項", 18, 10, 300, true);
        Put(page, startHp, 18, 50, 310);
        Put(page, startMp, 18, 86, 310);
        Put(page, startSkills, 18, 122, 310);
        lblWindowTitle.Text = "視窗關鍵字";
        Put(page, lblWindowTitle, 18, 164, 105);
        Put(page, txtWindowTitle, 126, 166, 190);
        Caption(page, "所有角色設定與備份", 18, 220, 300, true);
        ActionButton(page, "立即儲存", 18, 264, 298, (_, _) => SaveSettings());
        ActionButton(page, "匯出設定", 18, 307, 145, ExportSettings);
        ActionButton(page, "匯入設定", 171, 307, 145, ImportSettings);
        Put(page, saveStatus, 18, 345, 300, 65);
        targetButton = ActionButton(page, "選取遊戲視窗", 18, 416, 298, (sender, _) => ChooseTarget((Button)sender!));
        Caption(page, "啟動時自動選取唯一的 Artale 視窗。多開時請手動選取。", 350, 418, 595);
        Disposed += (_, _) => _targetProcess?.Dispose();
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
            if (e.RowIndex >= 0 && e.ColumnIndex is >= 0 and <= 4 or 8) ScheduleSave();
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

    // 開啟已勾選的監控，回傳實際結果供狀態列顯示。已在執行的監控不受影響。
    private string StartSelectedMonitors()
    {
        if (_loadFailed) return "";
        var on = new List<string>();
        var off = new List<string>();
        void Note(string name, bool running, string reason) => (running ? on : off).Add(running ? name : $"{name}（{reason}）");
        if (startHp.Checked)
        {
            bool key = hpKey.SelectedIndex >= 0;
            if (key) hpEnabled.Checked = true;
            else hpStatus.Text = "請指定 HP 按鍵。";
            Note("HP", _hpCts != null, key ? "無法啟動" : "未指定按鍵");
        }
        if (startMp.Checked)
        {
            bool key = cmbMpPotionKey.SelectedIndex >= 0;
            if (key) chkMpMonitor.Checked = true;
            else lblMpStatus.Text = "請指定 MP 按鍵。";
            Note("MP", _mpMonitorCts != null, key ? "無法啟動" : "未指定按鍵");
        }
        if (startSkills.Checked)
        {
            if (_skillCts == null) StartSkills(false);
            Note("技能", _skillCts != null, "請先掃描並勾選技能");
        }
        return (on.Count > 0 ? "　已開啟 " + string.Join("、", on) : "") +
            (off.Count > 0 ? "　未開啟 " + string.Join("、", off) : "");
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
        try
        {
            string? backup = ImportFrom(dialog.FileName, text => MessageBox.Show(this, text, "匯入設定",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes, SettingsPath);
            if (backup != null) MessageBox.Show(this,
                "匯入完成。監控仍為關閉，勾選的啟動選項會在按 Set 1／Set 2 的「開始」時生效。\n\n" +
                $"原本的設定已備份，需要還原時請匯入這個檔案：\n{backup}");
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "未匯入，原本的設定檔沒有變更。\n\n" + ex.Message, "匯入設定", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }
}
