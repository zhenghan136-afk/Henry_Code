using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace MapleStory;

internal sealed class IconMatcher
{
    private readonly int[] pixels;
    private readonly bool[] ink, darkInk;
    private readonly int width, height;
    public int Width => width;
    public int Height => height;
    private int[]? sums, darkSums;
    private int[] InkCounts(bool[] mask, ref int[]? cache)
    {
        if (cache != null) return cache;
        int stride = width + 1;
        var table = new int[stride * (height+1)];
        for (int y=0; y<height; y++)
        {
            int row = 0;
            for (int x=0; x<width; x++)
            {
                if (mask[y*width+x]) row++;
                int i = y*stride+x+1;
                table[i+stride] = table[i]+row;
            }
        }
        return cache = table;
    }
    public IconMatcher(Bitmap bmp)
    {
        width = bmp.Width;
        height = bmp.Height;
        pixels = new int[width * height];
        var data = bmp.LockBits(new Rectangle(Point.Empty, bmp.Size), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try { Marshal.Copy(data.Scan0, pixels, 0, pixels.Length); }
        finally { bmp.UnlockBits(data); }
        static int Brightness(int c) => Math.Max((c >> 16) & 255, Math.Max((c >> 8) & 255, c & 255));
        ink = pixels.Select(c => Brightness(c) < 83).ToArray();
        darkInk = pixels.Select(c => Brightness(c) < 18).ToArray();
    }

    // 公告橫幅下緣橫跨技能列，且帶有黃色文字。遮擋時保留上一幀的狀態。
    public bool HasAnnouncement(int firstRowHeight = int.MaxValue)
    {
        if (width < 240 || height < 32) return false;
        int band = Math.Min(height, firstRowHeight);
        int yellow = 0;
        for (int y = 0; y < band * 4 / 5; y += 2)
        for (int x = 0; x < width; x += 3)
        {
            int c = pixels[y * width + x];
            if (((c >> 16) & 255) > 205 && ((c >> 8) & 255) > 190 && (c & 255) < 85) yellow++;
        }
        if (yellow < width / 15) return false;
        for (int y = band / 2; y < band * 4 / 5; y++)
        {
            int edge = 0;
            for (int x = 0; x < width; x += 4)
            {
                int k = y * width + x;
                if (Error(pixels[k], pixels[k + 3 * width]) > 110) edge++;
            }
            if (edge * 8 > width) return true;
        }
        return false;
    }

    private static int Error(int a, int b) => Math.Abs((a & 255) - (b & 255)) +
        Math.Abs(((a >> 8) & 255) - ((b >> 8) & 255)) + Math.Abs(((a >> 16) & 255) - ((b >> 16) & 255));

    // 固定解析度搜尋。排除底部數字，先以稀疏格點淘汰，再驗證候選區域。
    public int Score(IconMatcher icon, CancellationToken token)
    {
        int best = 0;
        int h = icon.height * 3 / 4;
        for (int y = 0; y <= height - icon.height; y++)
        {
            token.ThrowIfCancellationRequested();
            for (int x = 0; x <= width - icon.width; x++)
            {
                int origin = y * width + x;
                int bad = 0;
                for (int j = 0; j < 5 && bad <= 4; j++)
                for (int i = 0; i < 5 && bad <= 4; i++)
                {
                    int u = (2*i+1)*icon.width/10, v = (2*j+1)*h/10;
                    if (Error(pixels[origin + v*width + u], icon.pixels[v*icon.width + u]) > 100) bad++;
                }
                if (bad > 4) continue;
                int error = 0, count = 0;
                for (int j = 1; j < h; j += 2)
                for (int i = 1; i < icon.width; i += 2)
                {
                    error += Error(pixels[origin+j*width+i], icon.pixels[j*icon.width+i]);
                    count++;
                }
                best = Math.Max(best, 100 - error / (count * 3));
                if (best == 100) return best;
            }
        }
        if (best < 90) best = Math.Max(best, OutlineScore(icon, token, ink, icon.ink, ref sums));
        // 綠色技能在倒數時填色也會變暗，改用接近黑色的筆畫再核對一次。
        if (best < 90) best = Math.Max(best, OutlineScore(icon, token, darkInk, icon.darkInk, ref darkSums));
        return best;
    }

    // 倒數遮罩會改變填色。用深色線條交集比對，空白底圖不得當作吻合。
    private int OutlineScore(IconMatcher icon, CancellationToken token, bool[] ink, bool[] template, ref int[]? cache)
    {
        int w = icon.width, h = icon.height * 3 / 4;
        var offsets = new List<int>();
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
            if (template[y*w+x]) offsets.Add(y*width+x);
        if (offsets.Count < Math.Max(24, w*h/25) || offsets.Count > w*h*0.8) return 0;
        var table = InkCounts(ink, ref cache);
        int stride = width+1;
        var anchors = Enumerable.Range(0, 24).Select(i => offsets[i*offsets.Count/24]).ToArray();
        int best = 0;
        for (int y = 0; y <= height - icon.height; y++)
        {
            token.ThrowIfCancellationRequested();
            for (int x = 0; x <= width - w; x++)
            {
                int p = y*stride+x, q = p+h*stride;
                int count = table[q+w]-table[q]-table[p+w]+table[p];
                if (count*5 < offsets.Count*4 || count*4 > offsets.Count*5) continue;
                int start = y*width+x, misses = 0;
                foreach (int a in anchors)
                    if (!ink[start+a] && ++misses > 6) break;
                if (misses > 6) continue;
                int common = 0;
                foreach (int offset in offsets)
                    if (ink[start+offset]) common++;
                int score = 200*common/(count+offsets.Count);
                // 圖示換格時像素取整會令部分線條偏移一格，只對已有高度重合的候選放寬。
                if (score is >= 78 and < 90 && x>0 && y>0 && x+w<width && y+h<height)
                {
                    int near = 0;
                    foreach (int offset in offsets)
                    {
                        int k = start+offset;
                        if (ink[k] || ink[k-1] || ink[k+1] || ink[k-width] || ink[k+width]) near++;
                    }
                    if (near*100 >= offsets.Count*96) score = 90;
                }
                best = Math.Max(best,score);
                if (best == 100) return best;
            }
        }
        return best;
    }
}
