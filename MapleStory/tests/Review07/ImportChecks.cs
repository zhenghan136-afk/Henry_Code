using System.Drawing.Imaging;

namespace MapleStory;

public partial class Form1
{
    private static byte[] TestIcon(int size = 32)
    {
        using var image = new Bitmap(size, size);
        using (var g = Graphics.FromImage(image)) g.Clear(Color.Orange);
        using var buffer = new MemoryStream();
        image.Save(buffer, ImageFormat.Png);
        return buffer.ToArray();
    }

    private static T Throws<T>(Action action, string name, params string[] parts) where T : Exception
    {
        try { action(); }
        catch (T ex)
        {
            Check(parts.All(ex.Message.Contains), $"{name} → {ex.Message.Split('\n')[0]}");
            return ex;
        }
        throw new Exception("FAILED " + name + "（沒有擋下）");
    }

    // 全程使用暫存資料夾，不讀寫個人設定。
    internal static void CheckImport()
    {
        string folder = Path.Combine(Path.GetTempPath(), "MapleStoryImport-" + Guid.NewGuid().ToString("N"));
        string settings = Path.Combine(folder, "settings.json"), source = Path.Combine(folder, "source.json");
        string backups = Path.Combine(folder, "backups");
        int BackupCount() => Directory.Exists(backups) ? Directory.GetFiles(backups, "*.json").Length : 0;
        try
        {
            using var form = new Form1();
            // 這兩個選單平常由 Form.Load 填入。
            object[] modes = { "Set 1", "Set 2", "Set 3" };
            form.cmbTemplate.Items.AddRange(modes);
            form.cmbMpPotionKey.Items.AddRange(PotionKeyMap.Keys.ToArray());
            foreach (var name in form.Numbers.Keys) Check2(NumberNames.ContainsKey(name));
            var icon = new IconSetting("祝福", "Insert", true, 240, TestIcon());
            Preferences Profile(string name, decimal attack) => form.CaptureProfile() with
            {
                ProfileName = name, HpKey = "Insert", Icons = new() { icon },
                Numbers = new(form.Numbers.ToDictionary(p => p.Key, p => p.Value.Value)) { ["attack"] = attack },
            };
            var original = Profile("主角", 111) with { OtherProfiles = new() { ["舊分身"] = Profile("舊分身", 222) } };
            var incoming = Profile("新角", 333) with { OtherProfiles = new() { ["主角"] = Profile("主角", 444) } };
            void Reset()
            {
                form.ApplySettings(original, whole: true);
                WriteSettings(settings, original);
            }
            string saved = "";
            string? Import(Preferences data, bool yes = true, Action<string>? seen = null)
            {
                WriteSettings(source, data);
                saved = File.ReadAllText(settings);
                return form.ImportFrom(source, text => { seen?.Invoke(text); return yes; }, settings);
            }
            void Unchanged(string name) => Check(form._profileName == "主角" && form._others.Keys.Single() == "舊分身" &&
                form.numSet1Interval.Value == 111 && form.grid.Rows.Count == 1 && File.ReadAllText(settings) == saved &&
                !form._loading && Directory.GetFiles(folder, "*.tmp").Length == 0, name + "，原設定完整保留");

            // 非目前角色的損壞資料，要指出角色和欄位，而且還沒問就擋下。
            Reset();
            var bad = Profile("主角", 444);
            foreach (var (label, broken, part) in new (string, Preferences, string)[]
            {
                ("技能按鍵", bad with { Icons = new() { icon with { Key = "不存在" } } }, "按鍵"),
                ("技能秒數", bad with { Icons = new() { icon with { Seconds = 0 } } }, "持續時間"),
                ("圖示損壞", bad with { Icons = new() { icon with { Image = new byte[] { 1, 2, 3 } } } }, "已損壞"),
                ("圖示尺寸", bad with { Icons = new() { icon with { Image = TestIcon(8) } } }, "尺寸"),
                ("HP 按鍵", bad with { HpKey = "不存在" }, "HP 補給按鍵"),
                ("MP 按鍵", bad with { Potion = "不存在" }, "MP 補給按鍵"),
                ("HP 校準", bad with { Hp = new Bar(new Rectangle(90, 0, 50, 5), new Size(100, 100), 0, 1) }, "HP 校準"),
                ("MP 校準", bad with { MpRect = new Rectangle(90, 0, 50, 5), MpSize = new Size(100, 100) }, "MP 校準"),
                ("技能列範圍", bad with { Strip = new Rectangle(-1, 0, 50, 5), Client = new Size(100, 100) }, "技能列"),
                ("EXP 範圍", bad with { ExpArea = new Rectangle(90, 0, 50, 5), ExpClient = new Size(100, 100) }, "EXP"),
                ("缺少欄位", bad with { Numbers = null! }, "缺少必要欄位"),
            })
            {
                bool asked = false;
                Throws<InvalidDataException>(() => Import(incoming with { OtherProfiles = new() { ["主角"] = broken } }, seen: _ => asked = true),
                    "其他角色" + label, "角色「主角」", part);
                Check2(!asked);
            }
            Unchanged("擋下損壞的檔案");
            Throws<InvalidDataException>(() => Import(incoming with { OtherProfiles = new() { ["新角"] = bad } }), "角色名稱重複", "新角");
            File.WriteAllText(source, "{ 壞掉");
            Throws<InvalidDataException>(() => form.ImportFrom(source, _ => true, settings), "不是 JSON", "JSON");
            File.WriteAllText(source, "{}");
            Throws<InvalidDataException>(() => form.ImportFrom(source, _ => true, settings), "其他用途的 JSON", "缺少必要欄位");
            Check(BackupCount() == 0, "檢查沒過時不產生備份");

            string shown = "";
            Check(Import(incoming, yes: false, seen: text => shown = text) == null && BackupCount() == 0, "取消時不備份、不匯入");
            Unchanged("取消匯入");
            Check(shown.Contains("主角、舊分身") && shown.Contains("主角、新角") && shown.Contains("會移除：舊分身"), "確認視窗列出角色和會移除的角色");
            var wide = Profile("主角", 444);
            wide.Numbers["hpPoll"] = 1;
            Import(incoming with { OtherProfiles = new() { ["主角"] = wide } }, yes: false, seen: text => shown = text);
            Check(shown.Contains("主角 的HP 偵測間隔：1 → 100"), "超出範圍的數值會列出調整結果");

            string? backup = Import(incoming);
            Check(form._profileName == "新角" && form._others.Keys.Single() == "主角" && form.numSet1Interval.Value == 333, "正常匯入所有角色");
            var written = ParseSettings(File.ReadAllText(settings));
            Check(written.ProfileName == "新角" && written.OtherProfiles!["主角"].Numbers["attack"] == 444, "匯入結果已寫入設定檔");
            Check(backup != null && form.ImportFrom(backup, _ => true, settings) != null && form._profileName == "主角" &&
                form.numSet1Interval.Value == 111 && form._others["舊分身"].Numbers["attack"] == 222, "匯入備份可完整還原");

            Reset();
            Directory.Delete(backups, true);
            File.WriteAllText(backups, "占用");
            Throws<IOException>(() => Import(incoming), "備份失敗", "已取消匯入");
            Unchanged("備份失敗");
            File.Delete(backups);

            // 鎖住設定檔，模擬套用後寫入失敗。
            WriteSettings(source, incoming);
            saved = File.ReadAllText(settings);
            using (new FileStream(settings, FileMode.Open, FileAccess.Read, FileShare.Read))
                Throws<InvalidOperationException>(() => form.ImportFrom(source, _ => true, settings), "寫入失敗", "已還原");
            Unchanged("寫入失敗");
            Check(BackupCount() == 1, "寫入失敗時仍留有備份");

            // 套用到一半出錯且畫面無法還原時，停用自動儲存，設定檔維持原樣。
            form.cmbTemplate.Items.Clear();
            Throws<InvalidOperationException>(() => Import(incoming), "套用中途失敗", "無法還原", "備份");
            Check(form._loadFailed && !form._saveTimer.Enabled && File.ReadAllText(settings) == saved, "套用中途失敗，停用自動儲存並保留設定檔");
            form.cmbTemplate.Items.AddRange(modes);

            // 原設定檔損壞時，原樣保留再匯入。
            File.WriteAllText(settings, "{ 壞掉");
            form._loadFailed = true;
            backup = Import(incoming);
            Check(File.ReadAllText(backup!) == "{ 壞掉" && !form._loadFailed && form._profileName == "新角", "原設定檔損壞時原樣備份，並可匯入修復");
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
    }
}
