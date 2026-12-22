using System.Runtime.InteropServices;

namespace MapleStory;

public partial class Form1
{
    // RAWINPUT 的鍵盤裝置事件與 SendInput 分開。只保存目前按下的鍵，不記錄輸入內容。
    [StructLayout(LayoutKind.Sequential)]
    private struct Device { public ushort Page, Usage; public uint Flags; public IntPtr Target; }
    [StructLayout(LayoutKind.Sequential)]
    private struct Packet
    {
        public uint Type, Size;
        public IntPtr Device, Param;
        public ushort Scan, Flags, Reserved, Key;
        public uint Message, Info;
    }
    [DllImport("user32.dll")]
    private static extern bool RegisterRawInputDevices(Device[] devices, uint count, uint size);
    [DllImport("user32.dll")]
    private static extern uint GetRawInputData(IntPtr input, uint command, out Packet packet, ref uint size, uint header);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    private readonly HashSet<(IntPtr, ushort, int)> _held = new();
    // 每個按下中實體鍵的虛擬鍵碼，用來核對放鍵訊號是否遺失。
    private readonly Dictionary<(IntPtr, ushort, int), ushort> _heldKeys = new();
    private long _resumeAt, _moveRemaining, _skillUntil, _started, _arrowResumeAt;
    private long _arrowReleasedAt;
    private string _lastArrowTiming = "";
    private readonly HashSet<(IntPtr, ushort, int)> _arrows = new();
    private CancellationTokenSource? _autoMove;
    private bool _paused;
    private int _cycles;
    private string _lastAction = "等待啟動";
    private static long Now => Environment.TickCount64;
    private bool Manual => (manual.Checked && (_held.Count > 0 || Now < _resumeAt)) ||
        (currentTemplate == 1 && _cts != null && (_arrows.Count > 0 || Now < _arrowResumeAt));
    private bool Blocked => Manual || _paused || Now < _skillUntil;

    private void Listen()
    {
        var device = new Device { Page = 1, Usage = 6, Flags = 0x100, Target = Handle };
        if (!RegisterRawInputDevices(new[] { device }, 1, (uint)Marshal.SizeOf<Device>()))
        {
            manual.Checked = manual.Enabled = false;
            MessageBox.Show("無法接收實體鍵盤事件，手動優先已停用。");
        }
    }

    private void ReadDevice(IntPtr input)
    {
        uint size = (uint)Marshal.SizeOf<Packet>();
        if (GetRawInputData(input, 0x10000003, out var p, ref size, (uint)(8 + IntPtr.Size * 2)) != size ||
            p.Type != 1 || p.Device == IntPtr.Zero || p.Key is 0x7A or 255 || (p.Key == 0x74 && _castRegistered && (p.Flags & 1) == 0)) return;
        TrackPhysicalKey(p);
    }

    private void TrackPhysicalKey(Packet p)
    {
        var key = (p.Device, p.Scan, p.Flags & 6);
        if ((p.Flags & 1) == 0 && p.Key is 0x25 or 0x27)
        {
            _arrows.Add(key);
            _arrowReleasedAt = 0;
            _arrowInterrupted = true;
            _autoMove?.Cancel();
        }
        else if ((p.Flags & 1) != 0 && _arrows.Remove(key) && _arrows.Count == 0)
        {
            long released = Now;
            _arrowResumeAt = released + (int)resume.Value;
            if (currentTemplate == 1 && _cts != null && !_paused && IsGameWindowActive(out _))
                _arrowReleasedAt = released;
        }
        if ((p.Flags & 1) == 0) { _held.Add(key); _heldKeys[key] = p.Key; }
        else
        {
            _heldKeys.Remove(key);
            if (_held.Remove(key) && _held.Count == 0) _resumeAt = Now + (int)resume.Value;
        }
    }

    // 鎖定畫面（Win+L）或 UAC 期間收不到放鍵訊號，手動接管會一直不解除。
    // 由儀表板定時核對實際按鍵狀態，清掉已經放開的鍵。真的按住的鍵會由重複按下訊號重新加入。
    private void PruneReleasedKeys()
    {
        if (_heldKeys.Count == 0) return;
        long resumeAt = Now + (int)resume.Value;
        foreach (var (key, vk) in _heldKeys.ToArray())
        {
            if ((GetAsyncKeyState(vk) & 0x8000) != 0) continue;
            _heldKeys.Remove(key);
            if (_arrows.Remove(key) && _arrows.Count == 0) _arrowResumeAt = resumeAt;
            if (_held.Remove(key) && _held.Count == 0) _resumeAt = resumeAt;
        }
    }

    private async Task<int> ModeDelay(int ms, CancellationToken token)
    {
        int elapsed = 0;
        while (ms > 0)
        {
            token.ThrowIfCancellationRequested();
            bool active = IsGameWindowActive(out _);
            UpdateFocusStatus(active);
            if (!active || Blocked) { await Task.Delay(50, token); continue; }
            int slice = Math.Min(80, ms);
            long start = Now;
            await Task.Delay(slice, token);
            elapsed += (int)(Now - start);
            ms -= slice;
        }
        return elapsed;
    }

    private readonly NumericUpDown moveWait = Number(800, 0, 5000);
    private readonly Label moveStatus = new() { ForeColor = Color.SeaGreen };
    private string _lastMove = "";

    private async Task MovePair(IntPtr target, CancellationToken token)
    {
        ushort first = direction.SelectedIndex == 0 ? (ushort)0x25 : (ushort)0x27;
        int length = (int)stride.Value;
        string order = direction.Text;
        bool Ready() => move.Checked && !Blocked && !_selecting && GetForegroundWindow() == target;
        async Task<bool> WaitReady(int ms)
        {
            long end = Now + ms;
            while (Ready())
            {
                long remaining = end - Now;
                if (remaining <= 0) return true;
                await Task.Delay((int)Math.Min(remaining, 20), token);
            }
            return false;
        }
        async Task<bool> Arrow(ushort key)
        {
            _lastAction = $"定時移動 · {(key == 0x25 ? "左" : "右")} {length} ms";
            return await SendKeyHardwareAsync(key, token, hold: length, movementTarget: target);
        }

        // 等待攻擊動畫結束，不佔用補給的送鍵鎖。切換視窗時不延後送出半組方向鍵。
        _lastAction = "已放開 A，等待移動";
        _lastMove = "上次移動中斷";
        // 讓角色減速停穩，避免反向移動或恢復攻擊時截短回程。
        const int settleMs = 250;
        if (!await WaitReady((int)moveWait.Value) || !await Arrow(first) || !await WaitReady(settleMs) ||
            !await Arrow((ushort)(first == 0x25 ? 0x27 : 0x25))) return;
        _lastMove = $"{DateTime.Now:HH:mm:ss} 已送出 {order}";
        await WaitReady(settleMs);
    }
}
