using System.Text.Json;
using System.Drawing.Imaging;

namespace MapleStory;

public partial class Form1
{
    private long _alarmAt;

    private void ClearAlarm()
    {
        foreach (DataGridViewRow row in grid.Rows)
            if (row.Tag is Skill s && (s.Failed || s.Missing >= 2)) s.Acknowledged = true;
        _alertText = null;
        banner.Text = "";
        RefreshOverlay();
    }

    private void RefreshAlarm()
    {
        var alerts = new List<string>();
        if (_skillCts != null && !_test)
            foreach (DataGridViewRow row in grid.Rows)
                if (EnabledSkill(row) && row.Tag is Skill { Acknowledged: false } s)
                {
                    if (s.Failed) alerts.Add($"{row.Cells[1].Value} 補放失敗");
                    else if (s.Missing >= 2 && !Convert.ToBoolean(row.Cells[3].Value))
                        alerts.Add($"{row.Cells[1].Value} 未偵測到");
                }
        acknowledge.Visible = alerts.Count > 0;
        retry.Visible = _skillCts != null && !_test && grid.Rows.Cast<DataGridViewRow>().Any(r => EnabledSkill(r) && r.Tag is Skill { Failed: true });
        banner.Text = string.Join("、", alerts);
        // 警報不再另開視窗，改成合併狀態浮窗的一行（由 RefreshOverlay 依「浮動提醒」決定是否顯示）
        _alertText = alerts.Count == 0 ? null : alerts.Count == 1 ? alerts[0] : $"{alerts[0]}（另有 {alerts.Count - 1} 項）";
        if (alerts.Count == 0) { _alarmAt = 0; return; }
        if (sound.Checked && Now >= _alarmAt)
        {
            _alarmAt = Now + 10000;
            PlayWarning();
        }
    }

    // 使用一般音訊輸出播放三短音，不依賴主控台嗶聲或 Windows 提示音配置。
    private static readonly byte[] WarningWave = CreateWarningWave();
    private static byte[] CreateWarningWave()
    {
        const int rate = 24000, tone = 3840, interval = 6240, samples = interval * 2 + tone;
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write("RIFF"u8);
        writer.Write(36 + samples * 2);
        writer.Write("WAVEfmt "u8);
        writer.Write(16);
        writer.Write((short)1);
        writer.Write((short)1);
        writer.Write(rate);
        writer.Write(rate * 2);
        writer.Write((short)2);
        writer.Write((short)16);
        writer.Write("data"u8);
        writer.Write(samples * 2);
        for (int i = 0; i < samples; i++)
        {
            int t = i % interval;
            double envelope = Math.Clamp(Math.Min(t, tone - t) / 120.0, 0, 1);
            writer.Write((short)(11000 * envelope * Math.Sin(Math.Tau * 1050 * t / rate)));
        }
        return stream.ToArray();
    }

    private static void PlayWarning()
    {
        _ = Task.Run(() =>
        {
            try
            {
                using var stream = new MemoryStream(WarningWave);
                using var player = new System.Media.SoundPlayer(stream);
                player.PlaySync();
            }
            catch (Exception) { System.Media.SystemSounds.Exclamation.Play(); }
        });
    }

    private sealed record IconSetting(string Name, string Key, bool Auto, int Seconds, byte[] Image, bool Enabled = true);
    private sealed record Preferences(string Target, int Mode, int Order, string Potion,
        Dictionary<string, decimal> Numbers, Dictionary<string, bool> Checks,
        Rectangle Strip, Size Client, Rectangle MpRect, Size MpSize, float Hue, float Saturation, List<IconSetting> Icons,
        Bar? Hp = null, string? HpKey = null,
        // 舊版 HP / MP 各自一個浮窗的位置與鎖定，只用於讀取舊設定檔，新版改存 Overlay*
        Point? MpPosition = null, Point? HpPosition = null, bool LockMp = false, bool LockHp = false,
        Point? OverlayPosition = null, bool? LockOverlay = null, Point? ZakumPosition = null, string ZakumKey = "F8",
        string ProfileName = "預設", Dictionary<string, Preferences>? OtherProfiles = null,
        Rectangle ExpArea = default, Size ExpClient = default, Point? ExpPosition = null);
    private static readonly string SettingsPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MapleStoryHelper", "settings.json");

    private Dictionary<string, NumericUpDown> Numbers => new()
    {
        ["expPeriod"] = expPeriod, ["expMinimum"] = expMinimum, ["expRate"] = expRate,
        ["attack"] = numSet1Interval, ["resume"] = resume, ["move"] = moveSeconds, ["stride"] = stride,
        ["moveWait"] = moveWait,
        ["mp"] = numMpThreshold, ["poll"] = mpPoll, ["cooldown"] = mpCooldown, ["scan"] = scan,
        ["castGap"] = castGap, ["verify"] = verify, ["limit"] = limit, ["hp"] = hpPercent, ["hpPoll"] = hpPoll, ["hpCooldown"] = hpCooldown,
    };
    private Dictionary<string, CheckBox> Checks => new()
    {
        ["expNotify"] = expNotify, ["expFloat"] = expFloat, ["gameExp"] = useGameExp, ["expAttackOnly"] = attackOnly,
        ["holdAttack"] = holdAttack, ["manual"] = manual, ["move"] = move, ["sound"] = sound, ["floating"] = floating, ["potionWarning"] = potionWarning,
        ["showMp"] = showMp, ["startMp"] = startMp, ["startSkills"] = startSkills,
        ["showVitals"] = showVitals, ["showHp"] = showHp, ["startHp"] = startHp, ["hpWarn"] = hpWarn, ["showSet3"] = chkOverlay
    };

    private Preferences CaptureProfile()
    {
        var icons = new List<IconSetting>();
        foreach (DataGridViewRow r in grid.Rows)
        {
            using var buffer = new MemoryStream();
            ((Bitmap)r.Cells[0].Value).Save(buffer, ImageFormat.Png);
            icons.Add(new(r.Cells[1].Value?.ToString() ?? "技能", (string)r.Cells[2].Value,
                Convert.ToBoolean(r.Cells[3].Value), int.TryParse(r.Cells[4].Value?.ToString(), out int n) && n is >= 1 and <= 86400 ? n : 240, buffer.ToArray(), EnabledSkill(r)));
        }
        return new Preferences(txtWindowTitle.Text, cmbTemplate.SelectedIndex, direction.SelectedIndex, cmbMpPotionKey.Text,
            Numbers.ToDictionary(p => p.Key, p => p.Value.Value), Checks.ToDictionary(p => p.Key, p => p.Value.Checked),
            _strip, _client, _mpBarCalibrated ? _mpBarRelativeRect : Rectangle.Empty,
            _mpCalibratedClientSize, _mpRefHue, _mpRefSaturation, icons,
            _hp, hpKey.SelectedItem as string,
            OverlayPosition: _overlayPosition, LockOverlay: _overlayLocked, ZakumPosition: _zakumPosition,
            ZakumKey: zakumKey.Text, ProfileName: _profileName,
            ExpArea: expArea, ExpClient: expClient, ExpPosition: expPosition);
    }

    private bool SaveSettings(string? path = null, bool automatic = false)
    {
        string? temporary = null;
        try
        {
            path ??= SettingsPath;
            if (!automatic && !grid.EndEdit()) return false;
            var settings = CaptureProfile() with { OtherProfiles = new(_others) };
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

    private bool RestoreSettings(string? path = null, Preferences? selected = null)
    {
        path ??= SettingsPath;
        if (selected == null && !File.Exists(path)) return false;
        var images = new List<Bitmap>();
        _loading = true;
        try
        {
            var data = selected ?? JsonSerializer.Deserialize<Preferences>(File.ReadAllText(path));
            if (data == null || data.Numbers == null || data.Checks == null || data.Icons == null ||
                data.Target == null || data.Potion != "" && !PotionKeyMap.ContainsKey(data.Potion) ||
                !ValidArea(data.Strip, data.Client) || !ValidArea(data.MpRect, data.MpSize) ||
                (data.Hp != null && (data.Hp.Area.Width < 9 || !ValidArea(data.Hp.Area, data.Hp.Client))) ||
                (data.HpKey != null && !PotionKeyMap.ContainsKey(data.HpKey)))
                throw new InvalidDataException("設定格式或校準範圍不正確。");
            if (data.OtherProfiles != null)
            {
                var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                    { string.IsNullOrWhiteSpace(data.ProfileName) ? "預設" : data.ProfileName };
                foreach (var (name, profile) in data.OtherProfiles)
                    if (string.IsNullOrWhiteSpace(name) || !names.Add(name) || profile == null || profile.OtherProfiles != null)
                        throw new InvalidDataException("角色設定檔名稱重複或格式不正確。");
            }
            foreach (var icon in data.Icons)
            {
                if (icon.Key != NoKey && !KeyMap.ContainsKey(icon.Key) || icon.Seconds is < 1 or > 86400)
                    throw new InvalidDataException("技能按鍵或持續時間不正確。");
                using var stream = new MemoryStream(icon.Image);
                using var image = new Bitmap(stream);
                if (image.Width is < 16 or > 180 || image.Height is < 16 or > 180)
                    throw new InvalidDataException("技能圖示尺寸不正確。");
                images.Add(new Bitmap(image));
            }
            startHp.Checked = startMp.Checked = startSkills.Checked = false;
            holdAttack.Checked = false;
            _hp = data.Hp;
            hpKey.SelectedItem = data.HpKey;
            hpStatus.Text = _hp == null ? "HP 尚未校準" : "已載入 HP 校準";
            // 關掉現有浮窗，下次顯示時才會套用載入的位置
            _statusOverlay?.Close();
            _statusOverlay = null;
            zakum.Checked = false;
            _zakumForm?.Close();
            _zakumForm = null;
            _zakumPosition = data.ZakumPosition;
            zakumKey.SelectedItem = data.ZakumKey != null && zakumKey.Items.Contains(data.ZakumKey) ? data.ZakumKey : "F8";
            // 舊設定檔沒有 Overlay*，沿用原本 MP（其次 HP）浮窗的位置與鎖定狀態
            _overlayPosition = data.OverlayPosition ?? data.MpPosition ?? data.HpPosition;
            _overlayLocked = data.LockOverlay ?? (data.MpPosition != null ? data.LockMp : data.LockHp);
            _hpResult.Reset();
            _mpResult.Reset();
            txtWindowTitle.Text = data.Target;
            cmbTemplate.SelectedIndex = Math.Clamp(data.Mode, 0, 2);
            direction.SelectedIndex = Math.Clamp(data.Order, 0, 1);
            cmbMpPotionKey.SelectedItem = data.Potion == "" ? null : data.Potion;
            ResetExperience();
            expFloat.Checked = false;
            expWindow?.Dispose();
            expWindow = null;
            expPosition = data.ExpPosition;
            expArea = data.ExpArea;
            expClient = data.ExpClient;
            expPeriod.Value = 120;
            expMinimum.Value = 1;
            expRate.Value = 2500;
            expNotify.Checked = false;
            attackOnly.Checked = true;
            useGameExp.Checked = true;
            showVitals.Checked = true;
            castGap.Value = 500;
            foreach (var (name, c) in Numbers)
                if (data.Numbers.TryGetValue(name, out decimal value)) c.Value = Math.Clamp(value, c.Minimum, c.Maximum);
            foreach (var (name, c) in Checks)
                if (data.Checks.TryGetValue(name, out bool value)) c.Checked = value;
            RenderExperience();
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
                var row = grid.Rows[grid.Rows.Count - 1];
                row.Cells[8].Value = icon.Enabled;
                row.Cells[5].Value = icon.Enabled ? "已選取" : "未監控";
            }
            images.Clear();
            if (grid.Rows.Count > 0) SkillStatus($"已載入 {grid.Rows.Count} 個圖示，勾選後按「開始技能監控」。");
            else if (!_strip.IsEmpty) SkillStatus("已載入技能列。按「預覽新增」後，點選要監控的圖示中央。");
            else SkillStatus("先施放技能，再按「掃描遊戲視窗」。");
            if (selected == null)
            {
                _others.Clear();
                foreach (var p in data.OtherProfiles ?? new()) _others.Add(p.Key, p.Value);
                _profileName = string.IsNullOrWhiteSpace(data.ProfileName) ? "預設" : data.ProfileName;
                RefreshProfiles();
            }
            saveStatus.Text = "已載入設定";
            _loadFailed = false;
            return true;
        }
        catch (Exception ex)
        {
            if (selected == null && path == SettingsPath) _loadFailed = true;
            MessageBox.Show("無法載入設定：" + ex.Message);
            return false;
        }
        finally
        {
            foreach (var bitmap in images) bitmap.Dispose();
            _loading = false;
            CheckBindings();
        }
    }

    private static bool ValidArea(Rectangle r, Size size) => r.IsEmpty ||
        (r.X >= 0 && r.Y >= 0 && r.Width > 0 && r.Height > 0 &&
         (long)r.X + r.Width <= size.Width && (long)r.Y + r.Height <= size.Height);
}
