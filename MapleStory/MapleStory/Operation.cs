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

    private readonly HashSet<(IntPtr, ushort, int)> _held = new();
    private long _resumeAt, _moveRemaining, _skillUntil, _started, _nextF;
    private bool _paused;
    private int _cycles;
    private string _lastAction = "等待啟動";
    private static long Now => Environment.TickCount64;
    private bool Manual => manual.Checked && (_held.Count > 0 || Now < _resumeAt);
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
            p.Type != 1 || p.Device == IntPtr.Zero || p.Key is 0x74 or 0x7A or 255) return;
        var key = (p.Device, p.Scan, p.Flags & 6);
        if ((p.Flags & 1) == 0) _held.Add(key);
        else if (_held.Remove(key) && _held.Count == 0) _resumeAt = Now + (int)resume.Value;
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

    private async Task MovePair(CancellationToken token)
    {
        ushort first = direction.SelectedIndex == 0 ? (ushort)0x25 : (ushort)0x27;
        int length = (int)stride.Value;
        await SendKeyHardwareAsync(first, token, hold: length);
        await ModeDelay(80, token);
        await SendKeyHardwareAsync((ushort)(first == 0x25 ? 0x27 : 0x25), token, hold: length);
        await ModeDelay(80, token);
    }
}
