using System.Text.Json;
using System.Drawing.Imaging;

namespace MapleStory;

public partial class Form1
{
    private CountdownOverlayForm? _warning;
    private long _alarmAt;
    private double _previousMp = -1;
    private int _stale;
    private bool _muted;
    private void ResetPotion() { _stale = 0; _previousMp = -1; _muted = false; }
    private void CheckPotion(double percent)
    {
        if (percent > _previousMp) ResetPotion();
        else _stale++;
        _previousMp = percent;
    }

    private void ClearAlarm()
    {
        _muted = true;
        _hpMuted = true;
        foreach (DataGridViewRow row in grid.Rows)
            if (row.Tag is Skill s && (s.Failed || s.Missing >= 2)) s.Acknowledged = true;
        _warning?.Hide();
        banner.Text = "";
    }

    private void RefreshAlarm()
    {
        var alerts = new List<string>();
        if (monitor.Checked && !_test)
            foreach (DataGridViewRow row in grid.Rows)
                if (row.Tag is Skill { Acknowledged: false } s)
                {
                    if (s.Failed) alerts.Add($"{row.Cells[1].Value} 補放失敗");
                    else if (s.Missing >= 2 && !Convert.ToBoolean(row.Cells[3].Value))
                        alerts.Add($"{row.Cells[1].Value} 未偵測到");
                }
        if (_stale >= 3 && !_muted && potionWarning.Checked) alerts.Add("MP 未回升");
        if (_hpStale && !_hpMuted && hpWarn.Checked) alerts.Add("HP 未回升");
        banner.Text = string.Join("、", alerts);
        if (alerts.Count == 0) { _warning?.Hide(); _alarmAt = 0; return; }
        if (sound.Checked && Now >= _alarmAt)
        {
            _alarmAt = Now + 10000;
            _ = Task.Run(() =>
            {
                try { for (int i = 0; i < 3; i++) { Console.Beep(1050, 160); Thread.Sleep(100); } }
                catch (Exception) { System.Media.SystemSounds.Exclamation.Play(); }
            });
        }
        if (!floating.Checked) { _warning?.Hide(); return; }
        if (_warning == null)
        {
            _warning = new CountdownOverlayForm { Size = new Size(360, 55), StartPosition = FormStartPosition.Manual };
            var desktop = Screen.FromControl(this).WorkingArea;
            _warning.Location = new Point(desktop.Left + 20, desktop.Bottom - 80);
            _warning.SetHighlighted(true);
        }
        _warning.SetText(alerts[0]);
        if (!_warning.Visible) _warning.Show();
    }

    private sealed record IconSetting(string Name, string Key, bool Auto, int Seconds, byte[] Image);
    private sealed record Preferences(string Target, int Mode, int Order, string Potion,
        Dictionary<string, decimal> Numbers, Dictionary<string, bool> Checks,
        Rectangle Strip, Size Client, Rectangle MpRect, Size MpSize, float Hue, float Saturation, List<IconSetting> Icons,
        Bar? Hp = null, string? HpKey = null, Point? MpPosition = null, Point? HpPosition = null,
        bool LockMp = false, bool LockHp = false);
    private static readonly string SettingsPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MapleStoryHelper", "settings.json");

    private Dictionary<string, NumericUpDown> Numbers => new()
    {
        ["attack"] = numSet1Interval, ["resume"] = resume, ["move"] = moveSeconds, ["stride"] = stride,
        ["mp"] = numMpThreshold, ["poll"] = mpPoll, ["cooldown"] = mpCooldown, ["scan"] = scan,
        ["verify"] = verify, ["limit"] = limit, ["hp"] = hpPercent, ["hpPoll"] = hpPoll, ["hpCooldown"] = hpCooldown
    };
    private Dictionary<string, CheckBox> Checks => new()
    {
        ["manual"] = manual, ["move"] = move, ["sound"] = sound, ["floating"] = floating, ["potionWarning"] = potionWarning,
        ["showMp"] = showMp, ["startMp"] = startMp, ["startSkills"] = startSkills,
        ["showHp"] = showHp, ["startHp"] = startHp, ["hpWarn"] = hpWarn
    };

    private bool SaveSettings(string? path = null, bool automatic = false)
    {
        string? temporary = null;
        try
        {
            path ??= SettingsPath;
            if (!automatic && !grid.EndEdit()) return false;
            var icons = new List<IconSetting>();
            foreach (DataGridViewRow r in grid.Rows)
            {
                using var buffer = new MemoryStream();
                ((Bitmap)r.Cells[0].Value).Save(buffer, ImageFormat.Png);
                icons.Add(new(r.Cells[1].Value?.ToString() ?? "技能", (string)r.Cells[2].Value,
                    Convert.ToBoolean(r.Cells[3].Value), int.TryParse(r.Cells[4].Value?.ToString(), out int n) && n is >= 1 and <= 86400 ? n : 240, buffer.ToArray()));
            }
            var settings = new Preferences(txtWindowTitle.Text, cmbTemplate.SelectedIndex, direction.SelectedIndex, cmbMpPotionKey.Text,
                Numbers.ToDictionary(p => p.Key, p => p.Value.Value), Checks.ToDictionary(p => p.Key, p => p.Value.Checked),
                _strip, _client, _mpBarCalibrated ? _mpBarRelativeRect : Rectangle.Empty,
                _mpCalibratedClientSize, _mpRefHue, _mpRefSaturation, icons,
                _hp, hpKey.SelectedItem as string, _mpPosition, _hpPosition, _lockMp, _lockHp);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(settings));
            File.Move(temporary, path, true);
            if (path == SettingsPath)
            {
                _loadFailed = false;
                _saveTimer.Stop();
                saveStatus.Text = $"已儲存  {DateTime.Now:HH:mm:ss}";
            }
            return true;
        }
        catch (Exception ex)
        {
            saveStatus.Text = "設定未儲存：" + ex.Message;
            if (!automatic) MessageBox.Show(saveStatus.Text);
            return false;
        }
        finally
        {
            if (temporary != null && File.Exists(temporary))
                try { File.Delete(temporary); } catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }
        }
    }

    private bool RestoreSettings(string? path = null)
    {
        path ??= SettingsPath;
        if (!File.Exists(path)) return false;
        var images = new List<Bitmap>();
        _loading = true;
        try
        {
            var data = JsonSerializer.Deserialize<Preferences>(File.ReadAllText(path));
            if (data == null || data.Numbers == null || data.Checks == null || data.Icons == null ||
                data.Target == null || !PotionKeyMap.ContainsKey(data.Potion) ||
                !ValidArea(data.Strip, data.Client) || !ValidArea(data.MpRect, data.MpSize) ||
                (data.Hp != null && (data.Hp.Area.Width < 9 || !ValidArea(data.Hp.Area, data.Hp.Client))) ||
                (data.HpKey != null && !PotionKeyMap.ContainsKey(data.HpKey)))
                throw new InvalidDataException("設定格式或校準範圍不正確。");
            foreach (var icon in data.Icons)
            {
                if (!KeyMap.ContainsKey(icon.Key) || icon.Seconds is < 1 or > 86400)
                    throw new InvalidDataException("技能按鍵或持續時間不正確。");
                using var stream = new MemoryStream(icon.Image);
                using var image = new Bitmap(stream);
                if (image.Width is < 16 or > 180 || image.Height is < 16 or > 180)
                    throw new InvalidDataException("技能圖示尺寸不正確。");
                images.Add(new Bitmap(image));
            }
            startHp.Checked = startMp.Checked = startSkills.Checked = false;
            _hp = data.Hp;
            hpKey.SelectedItem = data.HpKey;
            hpStatus.Text = _hp == null ? "HP 尚未校準" : "已載入 HP 校準";
            _hpPopup?.Close();
            _mpPopup?.Close();
            _hpPopup = _mpPopup = null;
            _mpPosition = data.MpPosition;
            _hpPosition = data.HpPosition;
            _lockMp = data.LockMp;
            _lockHp = data.LockHp;
            txtWindowTitle.Text = data.Target;
            cmbTemplate.SelectedIndex = Math.Clamp(data.Mode, 0, 2);
            direction.SelectedIndex = Math.Clamp(data.Order, 0, 1);
            if (PotionKeyMap.ContainsKey(data.Potion)) cmbMpPotionKey.SelectedItem = data.Potion;
            foreach (var (name, c) in Numbers)
                if (data.Numbers.TryGetValue(name, out decimal value)) c.Value = Math.Clamp(value, c.Minimum, c.Maximum);
            foreach (var (name, c) in Checks)
                if (data.Checks.TryGetValue(name, out bool value)) c.Checked = value;
            _strip = data.Strip;
            _client = data.Client;
            _mpBarRelativeRect = data.MpRect;
            _mpCalibratedClientSize = data.MpSize;
            _mpRefHue = data.Hue;
            _mpRefSaturation = data.Saturation;
            _mpBarCalibrated = data.MpRect.Width > 8 && data.MpRect.Height > 0;
            lblMpStatus.Text = _mpBarCalibrated ? "已載入 MP 校準，請確認視窗與介面尺寸。" : "MP 範圍尚未校準";
            var previous = grid.Rows.Cast<DataGridViewRow>().Select(r => (Bitmap)r.Cells[0].Value).ToArray();
            grid.Rows.Clear();
            foreach (var bitmap in previous) bitmap.Dispose();
            for (int i = 0; i < data.Icons.Count; i++)
            {
                var icon = data.Icons[i];
                AddSkill(images[i], icon.Name, icon.Key, icon.Auto, icon.Seconds);
            }
            images.Clear();
            if (grid.Rows.Count > 0) SkillStatus($"已載入 {grid.Rows.Count} 個圖示，請先測試辨識。");
            else if (!_strip.IsEmpty) SkillStatus("已載入技能列。按「預覽新增」後，點選要監控的圖示中央。");
            else SkillStatus("請先校準技能列。");
            saveStatus.Text = "已載入設定";
            _loadFailed = false;
            return true;
        }
        catch (Exception ex)
        {
            if (path == SettingsPath) _loadFailed = true;
            MessageBox.Show("無法載入設定：" + ex.Message);
            return false;
        }
        finally
        {
            foreach (var bitmap in images) bitmap.Dispose();
            _loading = false;
        }
    }

    private static bool ValidArea(Rectangle r, Size size) => r.IsEmpty ||
        (r.X >= 0 && r.Y >= 0 && r.Width > 0 && r.Height > 0 &&
         (long)r.X + r.Width <= size.Width && (long)r.Y + r.Height <= size.Height);
}
