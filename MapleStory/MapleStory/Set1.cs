using System.Runtime.InteropServices;

namespace MapleStory;

public partial class Form1
{
    private readonly CheckBox holdAttack = Toggle("持續按住 A（取消則連按）");
    private const int AttackPressMs = 25;
    private bool _attackDown, _arrowInterrupted;
    // 最後一次放開 A 的時間。連按模式下 A 大多處於放開狀態，技能補放要用它判斷攻擊動作是否結束。
    private long _attackReleasedAt = -1800;
    private static long AttackReadyAt(long releasedAt) => releasedAt + 1800;

    private void UpdateAttackControls()
    {
        holdAttack.Enabled = _cts == null;
        holdAttack.Visible = currentTemplate == 1;
        bool repeat = currentTemplate == 1 && !holdAttack.Checked;
        lblSet1Interval.Visible = numSet1Interval.Visible = repeat;
        lblSet1Interval.Enabled = numSet1Interval.Enabled = repeat && _cts == null;
    }

    private static void SendAttackEdge(bool down)
    {
        var input = new INPUT
        {
            type = INPUT_KEYBOARD,
            ki = new KEYBDINPUT
            {
                wScan = (ushort)MapVirtualKey(0x41, 0),
                dwFlags = KEYEVENTF_SCANCODE | (down ? KEYEVENTF_KEYDOWN : KEYEVENTF_KEYUP)
            }
        };
        if (SendInput(1, new[] { input }, Marshal.SizeOf<INPUT>()) != 1)
            throw new InvalidOperationException(down ? "無法按下 A，請確認遊戲權限。" : "無法放開 A，請手動放開。");
    }

    private void ReleaseAttack()
    {
        if (!_attackDown) return;
        SendAttackEdge(false);
        _attackDown = false;
        _attackReleasedAt = Now;
    }

    // A 只在按下時取得送鍵鎖，持續按住期間仍可獨立補給。
    private async Task RunTemplate1Async(CancellationToken token)
    {
        resumeAttackAfterSkills = false;
        bool continuous = holdAttack.Checked;
        _arrowReleasedAt = 0;
        _lastArrowTiming = "";
        _lastMove = "";
        int gap = (int)numSet1Interval.Value;
        long elapsed = 0, nextPress = 0, releaseAt = 0, last = Now;
        IntPtr target = IntPtr.Zero;
        IntPtr focusedWindow = IntPtr.Zero;
        long focusReadyAt = 0;
        try
        {
            while (!token.IsCancellationRequested)
            {
                bool active = IsGameWindowActive(out var hwnd);
                UpdateFocusStatus(active);
                long now = Now;
                // 遊戲剛切回前景時可能尚未接收鍵盤事件。只在取得焦點後等待一次。
                if (!active) focusedWindow = IntPtr.Zero;
                else if (continuous && focusedWindow != hwnd)
                {
                    focusedWindow = hwnd;
                    focusReadyAt = now + 150;
                }
                if (move.Checked && (_attackDown || nextPress != 0)) elapsed += now - last;
                if (!move.Checked) elapsed = 0;
                last = now;
                _moveRemaining = Math.Max(0, (long)moveSeconds.Value * 1000 - elapsed);
                if (_arrowInterrupted)
                {
                    _arrowInterrupted = false;
                    ReleaseAttack();
                    nextPress = 0;
                    elapsed = 0;
                    _moveRemaining = (long)moveSeconds.Value * 1000;
                }
                if (!active || now < focusReadyAt || YieldingAttack || Blocked || _selecting || _set3Cts != null || (_attackDown && hwnd != target))
                {
                    if (!active || _paused || _selecting) _arrowReleasedAt = 0;
                    ReleaseAttack();
                    nextPress = 0;
                    await Task.Delay(15, token);
                    last = Now;
                    continue;
                }
                if (move.Checked && _moveRemaining == 0)
                {
                    ReleaseAttack();
                    using var movement = CancellationTokenSource.CreateLinkedTokenSource(token);
                    _autoMove = movement;
                    try { await MovePair(hwnd, movement.Token); }
                    catch (OperationCanceledException) when (movement.IsCancellationRequested && !token.IsCancellationRequested) { }
                    finally { _autoMove = null; }
                    elapsed = nextPress = 0;
                    _moveRemaining = (long)moveSeconds.Value * 1000;
                    last = Now;
                    continue;
                }
                if (_attackDown && !continuous && now >= releaseAt)
                {
                    ReleaseAttack();
                    nextPress = now + gap;
                }
                if (!_attackDown && now >= nextPress && _sendKeyLock.Wait(0))
                {
                    try
                    {
                        token.ThrowIfCancellationRequested();
                        if (GetForegroundWindow() == hwnd)
                        {
                            SendAttackEdge(true);
                            _attackDown = true;
                            if (resumeAttackAfterSkills)
                            {
                                RecordSkill("Set 1 已重新按下 A");
                                resumeAttackAfterSkills = false;
                            }
                            if (_arrowReleasedAt != 0)
                            {
                                _lastArrowTiming = $"   /   上次鬆開至按 A  {Now - _arrowReleasedAt} ms";
                                _arrowReleasedAt = 0;
                            }
                            target = hwnd;
                            releaseAt = Now + AttackPressMs;
                            _cycles++;
                            _lastAction = continuous ? "持續按住 A" : "連按 A";
                        }
                    }
                    finally { _sendKeyLock.Release(); }
                }
                long delay = _attackDown ? (continuous ? 15 : releaseAt - Now) : nextPress - Now;
                await Task.Delay((int)Math.Clamp(delay <= 0 ? 5 : delay, 1, 15), token);
            }
        }
        finally { yieldAttackUntil = 0; ReleaseAttack(); }
    }
}
