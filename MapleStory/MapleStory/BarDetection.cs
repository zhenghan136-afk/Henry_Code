using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace MapleStory;

public partial class Form1
{
    private bool _scanningBars;
    private long _nextScan;

    private Bar? SavedBar(bool hp) => hp ? _hp : _mpBarCalibrated
        ? new Bar(_mpBarRelativeRect, _mpCalibratedClientSize, _mpRefHue, _mpRefSaturation) : null;

    private void SavePair((Bar Hp, Bar Mp) pair)
    {
        _hp = pair.Hp;
        _mpBarRelativeRect = pair.Mp.Area;
        _mpCalibratedClientSize = pair.Mp.Client;
        _mpRefHue = pair.Mp.Hue;
        _mpRefSaturation = pair.Mp.Saturation;
        _mpBarCalibrated = true;
        hpStatus.Text = $"HP 已辨識 {pair.Hp.Area.Width} px";
        lblMpStatus.Text = $"MP 已辨識 {pair.Mp.Area.Width} px";
        ScheduleSave();
    }

    private async Task CalibratePair(bool whole)
    {
        if (_scanningBars || _selecting || _hpCts != null || _mpMonitorCts != null) return;
        _scanningBars = true;
        try
        {
            if (await SelectSnapshot("框選 HP 和 MP，包含完整白框", whole, true) is not { } shot) return;
            using var image = shot.Image;
            var pair = FindPair(image, shot.Area.Location, shot.Client);
            if (pair == null)
                throw new InvalidOperationException("未找到完整的紅、藍條，原設定已保留。請一起框選兩條及白框，或分別校準。");
            SavePair(pair.Value);
        }
        catch (Exception ex) { if (!_closing) MessageBox.Show(this, ex.Message); }
        finally { _scanningBars = false; }
    }

    private async Task AutoScan(IntPtr hwnd, Rectangle bounds, CancellationToken token)
    {
        if (_scanningBars || Now < _nextScan || bounds.Width < 100 || bounds.Height < 12) return;
        _scanningBars = true;
        try
        {
            var pair = await Task.Run(() =>
            {
                using var image = CaptureStrip(bounds);
                return FindPair(image, Point.Empty, bounds.Size);
            }, token);
            if (pair == null || token.IsCancellationRequested || _selecting || _closing ||
                hwnd != GetForegroundWindow() || bounds != GetGameClientScreenRect(hwnd)) return;
            // 另一條若已手動校準且尺寸相符，保留使用者的範圍。
            var hp = SavedBar(true);
            var mp = SavedBar(false);
            SavePair((hp?.Client == bounds.Size ? hp : pair.Value.Hp,
                      mp?.Client == bounds.Size ? mp : pair.Value.Mp));
        }
        catch (System.ComponentModel.Win32Exception) { /* 下一輪重新擷取 */ }
        finally { _scanningBars = false; _nextScan = Now + 3000; }
    }

    // 從兩組相鄰、等寬的白色上下框推算滿格寬度，避免把剩餘量當成滿格。
    private static (Bar Hp, Bar Mp)? FindPair(Bitmap image, Point origin, Size client)
    {
        int w = image.Width, h = image.Height;
        var pixels = new int[checked(w * h)];
        var data = image.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            for (int y = 0; y < h; y++)
                Marshal.Copy(data.Scan0 + y * data.Stride, pixels, y * w, w);
        }
        finally { image.UnlockBits(data); }

        bool White(int index) => (pixels[index] & 255) > 200 &&
            ((pixels[index] >> 8) & 255) > 200 && ((pixels[index] >> 16) & 255) > 200;
        bool Border(int x, int y, int length)
        {
            for (int i = 1; i < length - 1; i += Math.Max(1, length / 48))
                if (!White(y * w + x + i)) return false;
            return true;
        }
        Bar? Sample(int x, int y, int width, int height, bool hp)
        {
            float hue = hp ? 0 : 205;
            int filled = 0;
            for (int col = 0; col < Math.Max(6, width / 10); col++)
            {
                int n = 0;
                for (int row = y; row < y + height; row++)
                    if (Matches(Color.FromArgb(pixels[row * w + x + col]), hue, 1)) n++;
                if (n * 2 >= height) filled++;
            }
            if (filled < Math.Max(3, width / 64)) return null;
            return new Bar(new Rectangle(origin.X + x, origin.Y + y, width - 1, height), client, hue, 1);
        }

        for (int y = h - 1; y >= 0; y--)
        {
            int left = 0, length = 0;
            for (int x = 0; x < w;)
            {
                if (!White(y * w + x)) { x++; continue; }
                int start = x++;
                while (x < w && White(y * w + x)) x++;
                int width = x - start;
                if (width < 45) continue;
                int gap = start - left - length;
                if (Math.Abs(length - width) <= width / 20 && gap >= 1 && gap <= width / 8)
                {
                    for (int top = y - Math.Max(6, width / 10); top >= Math.Max(0, y - width / 6); top--)
                    {
                        if (!Border(left, top, length) || !Border(start, top, width)) continue;
                        int inset = Math.Max(1, width / 90);
                        int height = y - top - 2 * inset + 1;
                        var hp = Sample(left, top + inset, length, height, true);
                        if (hp != null && Sample(start, top + inset, width, height, false) is Bar mp)
                            return (hp, mp);
                    }
                }
                left = start;
                length = width;
            }
        }
        return null;
    }
}
