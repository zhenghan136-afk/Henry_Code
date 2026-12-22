using System.Numerics;

namespace MapleStory;

internal readonly record struct ExpReading(long Value, int Hundredths)
{
    public override string ToString() => $"{Value:N0} EXP  ({Hundredths / 100.0:F2}%)";
}

internal static class ExpReader
{
    // Artale 的底部欄位依可用寬度縮放。16:10 比 16:9 多出的高度在 HUD 上方。
    internal static Rectangle DefaultArea(Size size)
    {
        double scale = Math.Min(size.Width / 2560d, size.Height / 1440d);
        int Px(int pixels) => (int)Math.Round(pixels * scale);
        return new Rectangle(size.Width / 2 + Px(166), size.Height - Px(94), Px(266), Px(36));
    }

    internal static Rectangle AreaFor(Size client, Rectangle saved, Size calibrated) =>
        !saved.IsEmpty && calibrated == client ? saved : DefaultArea(client);

    // Seven columns per row, least significant bit on the left.
    private static readonly int[][] Masks =
    [
        [62,99,99,99,99,99,99,99,99,62],
        [56,63,62,56,48,48,48,48,48,48],
        [31,62,96,96,48,24,6,3,3,127],
        [31,99,96,96,60,96,96,96,99,31],
        [48,56,56,60,52,50,51,127,48,48],
        [62,63,2,2,62,96,96,96,32,31],
        [28,31,3,1,63,99,97,97,99,62],
        [127,126,32,32,48,16,24,8,12,12],
        [62,99,99,99,50,126,97,97,99,62],
        [62,103,99,99,99,126,96,96,96,62]
    ];

    // Alternate rasterization at 2560 × 1600. Compare both samples per
    // digit before checking for ties between different digits.
    private static readonly int[][] FullMasks =
    [
        [28,102,99,99,99,99,99,99,35,30],
        [48,127,126,112,112,112,112,112,112,112],
        [30,62,32,32,48,28,6,3,3,127],
        [31,62,96,32,62,32,96,96,48,31],
        [16,48,56,56,52,54,50,127,48,48],
        [63,63,3,3,63,112,64,64,112,63],
        [28,30,3,3,63,99,97,97,99,62],
        [63,127,32,48,24,24,24,12,4,4],
        [62,98,67,67,102,126,67,67,99,62],
        [28,54,99,99,99,126,96,96,48,28]
    ];

    internal static ExpReading? Read(Bitmap image)
    {
        if (image.Width is < 32 or > 1200 || image.Height is < 9 or > 160) return null;
        var ink = new bool[image.Width,image.Height];
        var glyphs = new List<Rectangle>();
        int left = -1, top = image.Height, bottom = 0;
        for (int x=0;x<=image.Width;x++)
        {
            bool hasInk = false;
            if (x<image.Width)
            for (int y=0;y<image.Height;y++)
            {
                Color c=image.GetPixel(x,y);
                if (Math.Min(c.R,Math.Min(c.G,c.B)) <= 161) continue;
                ink[x,y] = hasInk = true;
                if (left<0) left=x;
                top=Math.Min(top,y);
                bottom=Math.Max(bottom,y);
            }
            if (hasInk || left<0) continue;
            if (bottom>top) glyphs.Add(Rectangle.FromLTRB(left,top,x,bottom+1));
            left=-1; top=image.Height; bottom=0;
        }
        if (glyphs.Count is < 5 or > 20) return null;
        int bracket = glyphs.FindIndex(g=>g.Height==glyphs.Max(a=>a.Height));
        if (bracket is < 1 or > 12 || glyphs.Count-bracket is < 4 or > 8) return null;
        var open=glyphs[bracket];
        var close=glyphs[^1];
        int h=glyphs[0].Height;
        if (h<8 || open.Height<h*1.1 || open.Width>h*.55 || close.Width>h*.55 ||
            Math.Abs(close.Height-open.Height)>2 ||
            glyphs[^2].Width<h*.8 || glyphs[^2].Height<h*.8) return null;
        // Artale omits trailing zeros: [43.4%] means 43.40%, not 4.34%.
        int percentSign = glyphs.Count-2;
        int dot = glyphs.FindIndex(bracket+1, percentSign-bracket-1, g=>g.Height<=h*.45);
        int wholeDigits = (dot<0 ? percentSign : dot)-bracket-1;
        int fractionDigits = dot<0 ? 0 : percentSign-dot-1;
        if (wholeDigits is < 1 or > 2 || (dot>=0 &&
            (fractionDigits is < 1 or > 2 || glyphs[dot].Top < glyphs[0].Top+h*.6))) return null;
        Span<int> rows = stackalloc int[10];
        long value=0;
        int pct=0;
        for (int i=0;i<glyphs.Count-2;i++)
        {
            if (i==bracket || i==dot) continue;
            var g=glyphs[i];
            if (Math.Abs(g.Height-h)>2 || g.Width>h*.92 || g.Width<h*.18) return null;
            for (int j=0;j<10;j++)
            {
                int y=g.Top+(int)Math.Round((g.Height-1)*j/9.0);
                rows[j]=0;
                for (int k=0;k<7;k++)
                    if (ink[g.Left+(int)Math.Round((g.Width-1)*k/6.0),y]) rows[j] |= 1<<k;
            }
            int best=71, second=71, digit=-1;
            for (int n=0;n<10;n++)
            {
                int normal=0, full=0;
                for (int j=0;j<10;j++)
                {
                    normal+=BitOperations.PopCount((uint)(rows[j]^Masks[n][j]));
                    full+=BitOperations.PopCount((uint)(rows[j]^FullMasks[n][j]));
                }
                int distance=Math.Min(normal,full);
                if (distance<best) { second=best; best=distance; digit=n; }
                else second=Math.Min(second,distance);
            }
            if (best>21 || second==best) return null;
            if (i<bracket) value=value*10+digit;
            else pct=pct*10+digit;
        }
        return new ExpReading(value,pct * (fractionDigits == 0 ? 100 : fractionDigits == 1 ? 10 : 1));
    }
}
