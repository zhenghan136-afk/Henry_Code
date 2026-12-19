namespace MapleStory;

public partial class Form1
{
    private const string NoKey = "未指定";
    private static bool EnabledSkill(DataGridViewRow row) => Convert.ToBoolean(row.Cells[8].Value);

    // Artale 的增益圖示由右往左排列。以外框、亮色內緣及圖案篩掉背景和按鈕。
    private static readonly int[] IconSides = { 80, 64, 48, 96, 40, 32 };

    // 舊版自動掃描的範圍由右側留白和圖示大小決定。手動校準仍使用原座標。
    private Rectangle SkillArea(Rectangle bounds)
    {
        foreach (int side in IconSides)
        {
            int margin = (int)Math.Round(side * 4.85);
            if (Math.Abs(_client.Width - _strip.Right - margin + 6) > 11 ||
                _strip.Top > side / 4 || _strip.Width < side * 2 ||
                _strip.Height < side || _strip.Height > side * 2 + 30) continue;
            int right = bounds.Right - margin + 16;
            // 排滿後會換列，避免舊版額外預留的八格與左側警報浮窗重疊。
            int left = Math.Max(bounds.Left, right - 10 * (int)Math.Round(side * 1.175) - 20);
            int bottom = bounds.Top + (int)Math.Ceiling(side * 2.22) + 7;
            if (left >= right || bottom > bounds.Bottom) return Rectangle.Empty;
            return Rectangle.FromLTRB(left, bounds.Top, right, bottom);
        }
        if (bounds.Size != _client) return Rectangle.Empty;
        var area = _strip;
        area.Offset(bounds.Location);
        return area;
    }

    private static List<Rectangle> LocateIcons(Bitmap image)
    {
        var found = new List<Rectangle>();
        int w = image.Width, h = image.Height;
        int Light(int x, int y)
        {
            Color c = image.GetPixel(x,y);
            return Math.Max(c.R, Math.Max(c.G,c.B));
        }
        foreach (int side in IconSides)
        {
            int pitch = (int)Math.Round(side * 1.175);
            int right = w - (int)Math.Round(side * 4.85);
            int firstTop = (int)Math.Round(side * .16);
            for (int row = 0; row < 2; row++)
            {
                int top = firstTop + row * (int)Math.Round(side * 1.05);
                if (right < side || top + side + 8 >= h) continue;
                for (int slot = 0; slot < 18; slot++)
                {
                    int left = right - side - slot * pitch;
                    if (left < 12) break;
                    int best = 0;
                    Rectangle box = default;
                    for (int y = Math.Max(0,top-7); y <= top+7; y++)
                    for (int x = left-10; x <= left+10; x++)
                    {
                        int score = 0;
                        int inset = Math.Max(2,side/13);
                        for (int k=2; k<=8; k++)
                        {
                            int d = side*k/10;
                            if (Light(x+d,y)<90 && Light(x+d,y+inset)>128) score++;
                            if (Light(x+d,y+side-1)<90 && Light(x+d,y+side-1-inset)>105) score++;
                            if (Light(x,y+d)<90 && Light(x+inset,y+d)>105) score++;
                            if (Light(x+side-1,y+d)<90 && Light(x+side-1-inset,y+d)>105) score++;
                        }
                        if (score <= best) continue;
                        best = score;
                        box = new Rectangle(x,y,side,side);
                    }
                    if (best < 15) break;
                    using var sample = image.Clone(IconCenter(box),image.PixelFormat);
                    if (!HasPattern(sample)) break;
                    found.Add(box);
                }
                if (found.Count == 0) break;
            }
            if (found.Count != 0) break;
        }
        found.Reverse();
        return found;
    }

    private static Rectangle IconCenter(Rectangle box) =>
        new(box.X+box.Width/6,box.Y+box.Height/10,box.Width*2/3,box.Height*2/3);

    private async Task ScanSkills()
    {
        if (_selecting || _closing || _skillCts != null) return;
        editTools.Enabled = testSkills.Enabled = false;
        try
        {
            grid.EndEdit();
            if (await SelectSnapshot("掃描技能", whole:true) is not { } shot) return;
            using var image = shot.Image;
            var boxes = LocateIcons(image);
            if (boxes.Count == 0)
            {
                SkillStatus("找不到增益圖示，請先施放技能再掃描。也可用進階 → 手動框選。原設定已保留。");
                return;
            }
            int added = 0;
            foreach (var box in boxes)
            {
                using var tile = image.Clone(box,image.PixelFormat);
                var frame = new IconMatcher(tile);
                if (grid.Rows.Cast<DataGridViewRow>().Any(r =>
                    frame.Score(((Skill)r.Tag!).Icon,CancellationToken.None)>=90)) continue;
                AddSkill(image.Clone(IconCenter(box),image.PixelFormat), $"技能 {grid.Rows.Count+1}", NoKey,false,240);
                added++;
            }
            int left = Math.Max(0, boxes.Min(b=>b.Left) - 8 * boxes[0].Width);
            _strip = Rectangle.FromLTRB(left, Math.Max(0,boxes.Min(b=>b.Top)-6),
                Math.Min(image.Width,boxes.Max(b=>b.Right)+6), Math.Min(image.Height,boxes.Max(b=>b.Bottom)+6));
            _client = shot.Client;
            ScheduleSave();
            SkillStatus($"找到 {boxes.Count} 個圖示，新增 {added} 個。勾選技能、設定執行方式，再按「開始技能監控」。");
        }
        catch (Exception ex) { SkillStatus(ex.Message); }
        finally { editTools.Enabled = testSkills.Enabled = true; }
    }
}
