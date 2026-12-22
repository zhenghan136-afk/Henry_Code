using System.Text.Json;

namespace MapleStory;

public partial class Form1
{
    private static Preferences ParseSettings(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<Preferences>(json) ?? throw new InvalidDataException("檔案沒有設定內容。");
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"不是有效的 JSON 設定檔（第 {ex.LineNumber + 1} 行附近）。", ex);
        }
    }

    // 只檢查、不改動畫面。錯誤訊息指出欄位，角色名稱由呼叫端補上。
    private static void ValidateProfile(Preferences data)
    {
        static void Require(bool ok, string message) { if (!ok) throw new InvalidDataException(message); }
        static bool Key(string? key) => key != null && PotionKeyMap.ContainsKey(key);

        Require(data.Numbers != null && data.Checks != null && data.Icons != null && data.Target != null && data.Potion != null,
            "缺少必要欄位，可能不是本助手匯出的設定檔。");
        Require(data.HpKey == null || Key(data.HpKey), $"HP 補給按鍵「{data.HpKey}」不支援。");
        Require(data.Potion == "" || Key(data.Potion), $"MP 補給按鍵「{data.Potion}」不支援。");
        Require(data.Hp == null || data.Hp.Area.Width >= 9 && ValidArea(data.Hp.Area, data.Hp.Client), "HP 校準範圍不正確。");
        Require(ValidArea(data.MpRect, data.MpSize), "MP 校準範圍不正確。");
        Require(ValidArea(data.Strip, data.Client), "技能列範圍不正確。");
        for (int i = 0; i < data.Icons!.Count; i++)
        {
            var icon = data.Icons[i];
            string label = $"第 {i + 1} 個技能「{icon?.Name}」";
            Require(icon != null && icon.Key != null && (icon.Key == NoKey || KeyMap.ContainsKey(icon.Key)), $"{label}的按鍵「{icon?.Key}」不支援。");
            Require(icon!.Seconds is >= 1 and <= 86400, $"{label}的持續時間 {icon.Seconds} 秒不正確。");
            Require(icon.Image != null, $"{label}沒有圖示。");
            Size size;
            try
            {
                using var stream = new MemoryStream(icon.Image!);
                using var image = new Bitmap(stream);
                size = image.Size;
            }
            catch (ArgumentException ex) { throw new InvalidDataException($"{label}的圖示已損壞。", ex); }
            Require(size.Width is >= 16 and <= 180 && size.Height is >= 16 and <= 180, $"{label}的圖示尺寸 {size.Width} × {size.Height} 不正確。");
        }
    }

    private static readonly Dictionary<string, string> NumberNames = new()
    {
        ["expPeriod"] = "經驗觀察秒數", ["expMinimum"] = "最低累積 EXP", ["expRate"] = "每秒模擬 EXP",
        ["attack"] = "攻擊間隔", ["resume"] = "恢復延遲", ["move"] = "移動間隔", ["stride"] = "每次按住", ["moveWait"] = "放開 A 後等待",
        ["hp"] = "HP 補給比例", ["hpPoll"] = "HP 偵測間隔", ["hpCooldown"] = "HP 補給冷卻",
        ["mp"] = "MP 補給比例", ["poll"] = "MP 偵測間隔", ["cooldown"] = "MP 補給冷卻",
        ["scan"] = "技能掃描間隔", ["castGap"] = "技能施放間隔", ["verify"] = "技能生效確認", ["limit"] = "技能失敗上限",
    };

    private static string ProfileNameOf(Preferences data) => string.IsNullOrWhiteSpace(data.ProfileName) ? "預設" : data.ProfileName;

    private static void ValidateProfileNames(Preferences data)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ProfileNameOf(data) };
        foreach (var (name, profile) in data.OtherProfiles ?? new())
            if (string.IsNullOrWhiteSpace(name) || !names.Add(name) || profile == null || profile.OtherProfiles != null)
                throw new InvalidDataException($"角色「{name}」的名稱重複或格式不正確。");
    }

    // 匯入前逐一檢查所有角色，不只目前使用的角色。回傳超出範圍、載入時會自動調整的數值。
    private List<string> ValidateImport(Preferences data)
    {
        ValidateProfileNames(data);
        var adjusted = new List<string>();
        foreach (var (name, profile) in (data.OtherProfiles ?? new()).Prepend(new(ProfileNameOf(data), data)))
        {
            try
            {
                ValidateProfile(profile);
                if (!ValidArea(profile.ExpArea, profile.ExpClient)) throw new InvalidDataException("EXP 框選範圍不正確。");
            }
            catch (InvalidDataException ex) { throw new InvalidDataException($"角色「{name}」：{ex.Message}", ex); }
            foreach (var (field, box) in Numbers)
                if (profile.Numbers.TryGetValue(field, out decimal value) && (value < box.Minimum || value > box.Maximum))
                    adjusted.Add($"{name} 的{NumberNames.GetValueOrDefault(field, field)}：{value} → {Math.Clamp(value, box.Minimum, box.Maximum)}");
        }
        return adjusted;
    }

    private string DescribeImport(Preferences data, List<string> adjusted)
    {
        static string List(IEnumerable<string> names)
        {
            var all = names.ToArray();
            return string.Join("、", all.Take(12)) + (all.Length > 12 ? $" 等 {all.Length} 個" : "");
        }
        var current = _others.Keys.Append(_profileName).Order().ToArray();
        var incoming = (data.OtherProfiles ?? new()).Keys.Append(ProfileNameOf(data)).Order().ToArray();
        var removed = current.Except(incoming, StringComparer.OrdinalIgnoreCase).ToArray();
        string text = $"目前的 {current.Length} 個角色：{List(current)}\n檔案內的 {incoming.Length} 個角色：{List(incoming)}";
        if (removed.Length > 0) text += $"\n\n匯入後會移除：{List(removed)}";
        if (adjusted.Count > 0) text += $"\n\n超出範圍、會自動調整：\n{string.Join("\n", adjusted.Take(5))}" +
            (adjusted.Count > 5 ? $"\n等 {adjusted.Count} 項" : "");
        return text + "\n\n匯入會取代所有角色的設定、校準和技能清單。會先自動備份目前設定，確定繼續？";
    }

    // 先寫到暫存檔再取代，寫入失敗時保留原檔。
    private static void WriteSettings(string path, Preferences settings)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(settings));
            File.Move(temporary, path, true);
        }
        finally
        {
            if (File.Exists(temporary))
                try { File.Delete(temporary); } catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }
        }
    }

    // 備份目前設定並讀回確認。原設定檔已損壞時，畫面上只有預設值，改為原樣保留該檔案。
    private string BackupSettings(string settingsPath)
    {
        string folder = Path.Combine(Path.GetDirectoryName(settingsPath)!, "backups");
        string backup = Path.Combine(folder, $"before-import-{DateTime.Now:yyyyMMdd-HHmmss-fff}.json");
        Directory.CreateDirectory(folder);
        if (_loadFailed && File.Exists(settingsPath)) File.Copy(settingsPath, backup);
        else
        {
            WriteSettings(backup, CaptureProfile() with { OtherProfiles = new(_others) });
            ParseSettings(File.ReadAllText(backup));
        }
        return backup;
    }

    // 檢查 → 確認 → 備份 → 套用 → 存檔。任何一步失敗都保留原本的設定。取消時回傳 null。
    private string? ImportFrom(string source, Func<string, bool> confirm, string settingsPath)
    {
        var data = ParseSettings(File.ReadAllText(source));
        var adjusted = ValidateImport(data);
        if (!confirm(DescribeImport(data, adjusted))) return null;
        if (HasActiveWork || _set3CountdownTimer.Enabled) throw new InvalidOperationException("請先按 F11 停止模式與監控再匯入。");
        if (!grid.EndEdit()) throw new InvalidOperationException("請先完成技能清單的編輯。");
        string backup;
        try { backup = BackupSettings(settingsPath); }
        catch (Exception ex) { throw new IOException("無法備份目前設定，已取消匯入。" + ex.Message, ex); }

        var before = CaptureProfile() with { OtherProfiles = new(_others) };
        bool wasFailed = _loadFailed, pending = _saveTimer.Enabled;
        _saveTimer.Stop();
        try
        {
            ApplySettings(data, whole: true);
            WriteSettings(settingsPath, CaptureProfile() with { OtherProfiles = new(_others) });
        }
        catch (Exception ex)
        {
            try { ApplySettings(before, whole: true); }
            catch (Exception undo)
            {
                // 無法還原畫面時停用自動儲存，避免半套設定蓋掉仍完整的設定檔。
                _loadFailed = true;
                throw new InvalidOperationException($"匯入失敗，畫面也無法還原：{undo.Message}\n設定檔未變更，請重新開啟助手。備份：{backup}", ex);
            }
            _loadFailed = wasFailed;
            if (pending) ScheduleSave();
            throw new InvalidOperationException("匯入失敗，已還原原本的設定。" + ex.Message, ex);
        }
        _loadFailed = false;
        saveStatus.Text = $"已匯入  {DateTime.Now:HH:mm:ss}";
        RefreshDashboard();
        return backup;
    }
}
