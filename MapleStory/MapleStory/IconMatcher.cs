using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace MapleStory;

internal sealed class IconMatcher
{
    private readonly int[] pixels;
    private readonly bool[] ink;
    private readonly int width, height;
    public IconMatcher(Bitmap bmp)
    {
        width = bmp.Width;
        height = bmp.Height;
        pixels = new int[width * height];
        var data = bmp.LockBits(new Rectangle(Point.Empty, bmp.Size), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try { Marshal.Copy(data.Scan0, pixels, 0, pixels.Length); }
        finally { bmp.UnlockBits(data); }
        ink = pixels.Select(c => Math.Max((c >> 16) & 255, Math.Max((c >> 8) & 255, c & 255)) < 83).ToArray();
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
        return best >= 90 ? best : Math.Max(best, OutlineScore(icon, token));
    }

    // 倒數遮罩會改變填色。用深色線條交集比對，空白底圖不得當作吻合。
    private int OutlineScore(IconMatcher icon, CancellationToken token)
    {
        int w = icon.width, h = icon.height * 3 / 4;
        var offsets = new List<int>();
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
            if (icon.ink[y*w+x]) offsets.Add(y*width+x);
        if (offsets.Count < Math.Max(24, w*h/25) || offsets.Count > w*h*0.8) return 0;
        var anchors = Enumerable.Range(0, 24).Select(i => offsets[i*offsets.Count/24]).ToArray();
        int best = 0;
        for (int y = 0; y <= height - icon.height; y++)
        {
            token.ThrowIfCancellationRequested();
            for (int x = 0; x <= width - w; x++)
            {
                int start = y*width+x, misses = 0;
                foreach (int a in anchors)
                    if (!ink[start+a] && ++misses > 6) break;
                if (misses > 6) continue;
                int common = 0, count = 0;
                for (int j = 0; j < h; j++)
                for (int i = 0; i < w; i++)
                {
                    if (!ink[start+j*width+i]) continue;
                    count++;
                    if (icon.ink[j*w+i]) common++;
                }
                best = Math.Max(best, 200*common/(count+offsets.Count));
                if (best == 100) return best;
            }
        }
        return best;
    }
}
