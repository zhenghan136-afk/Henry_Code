namespace MapleStory;

internal enum MpAction { Normal, Pause, Refill, StopWithAlert, Stopped }

// 魔力條完全沒有顏色時，區分「真的見底」和「讀不到」。
// 見底時最多補 3 次，仍讀不到就暫停，直到重新讀到魔力才自動恢復。
internal sealed class MpEmptyGuard
{
    public const int MaxRefills = 3;
    private int _sent;
    private bool _alerted;
    public bool IsStopped => _alerted;

    // 失焦、遮蔽等中斷不清除次數，避免反覆中斷時無限補魔。
    public void Reset() { _sent = 0; _alerted = false; }
    public void Sent() => _sent++;
    public int Refills => _sent;

    // hpReadable：同一時間 HP 條讀得到，代表畫面正常且角色活著。
    // frameLost：先前看得到魔力條白框，現在不見了，代表被遊戲內的視窗擋住。
    public MpAction Decide(bool mpReadable, bool hpReadable, bool frameLost)
    {
        if (mpReadable) { Reset(); return MpAction.Normal; }
        if (!hpReadable || frameLost) return MpAction.Pause;
        if (_sent < MaxRefills) return MpAction.Refill;
        if (_alerted) return MpAction.Stopped;
        _alerted = true;
        return MpAction.StopWithAlert;
    }

    // 狀態條上、下方是否各有一條白框。image 是狀態條往上下各延伸 margin 的畫面。
    public static bool HasFrame(Bitmap image, int margin)
    {
        bool WhiteRow(int y)
        {
            int left = image.Width / 10, right = image.Width - left, white = 0, total = 0;
            for (int x = left; x < right; x += 2, total++)
            {
                var c = image.GetPixel(x, y);
                if (Math.Min(c.R, Math.Min(c.G, c.B)) > 200) white++;
            }
            return total > 0 && white * 10 >= total * 9;
        }
        bool above = false, below = false;
        for (int i = 0; i < margin; i++)
        {
            above |= WhiteRow(i);
            below |= WhiteRow(image.Height - 1 - i);
        }
        return above && below;
    }

    public static int FrameMargin(Rectangle bar) => Math.Max(4, bar.Height / 2);
}
