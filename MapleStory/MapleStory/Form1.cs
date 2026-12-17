using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace MapleStory
{
    public partial class Form1 : Form
    {
        // 匯入必要的 Windows API
        [DllImport("user32.dll")]
        private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

        [DllImport("user32.dll")]
        private static extern uint MapVirtualKey(uint uCode, uint uMapType);

        [DllImport("user32.dll")]
        private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);
        [DllImport("user32.dll")]
        private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern int GetWindowText(IntPtr hWnd, StringBuilder text, int count);

        private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);
        [DllImport("user32.dll")]
        private static extern bool EnumWindows(EnumWindowsProc enumProc, IntPtr lParam);
        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr hWnd);
        [DllImport("user32.dll")]
        private static extern bool IsIconic(IntPtr hWnd);
        [DllImport("user32.dll")]
        private static extern bool GetClientRect(IntPtr hWnd, out RECT lpRect);
        [DllImport("user32.dll")]
        private static extern bool ClientToScreen(IntPtr hWnd, ref POINT lpPoint);

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT { public int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential)]
        private struct POINT { public int X, Y; }

        // 強制指定結構大小為 40 位元組，符合 64 位元作業系統標準
        [StructLayout(LayoutKind.Explicit, Size = 40)]
        struct INPUT
        {
            [FieldOffset(0)] public uint type;
            [FieldOffset(8)] public KEYBDINPUT ki;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct KEYBDINPUT { public ushort wVk; public ushort wScan; public uint dwFlags; public uint time; public IntPtr dwExtraInfo; }

        const uint INPUT_KEYBOARD = 1;
        const uint KEYEVENTF_KEYDOWN = 0x0000;
        const uint KEYEVENTF_KEYUP = 0x0002;
        const uint KEYEVENTF_SCANCODE = 0x0008; // 啟用硬體掃描碼
        const uint KEYEVENTF_EXTENDEDKEY = 0x0001;

        // 熱鍵相關常數
        const int WM_HOTKEY = 0x0312;
        const int STOP_HOTKEY_ID = 7777;
        const uint VK_F11 = 0x7A;
        const int CAST_HOTKEY_ID = 7778;
        const uint VK_F5 = 0x74;

        private CancellationTokenSource? _cts;
        private bool _closing;
        // 確保一次完整的按鍵 down/up 不會被另一個背景工作插隊（詳見 SendKeyHardwareAsync）
        private readonly SemaphoreSlim _sendKeyLock = new SemaphoreSlim(1, 1);
        private int currentTemplate = 1;
        // Set 1 平砍 A 鍵的間隔基準值（ms），實際值會在此基礎上隨機 ±15ms。
        // 在按下 Start 的當下從介面取值，執行中改動不會影響已啟動的迴圈。
        private int _set1AttackIntervalMs = 50;
        private const int SET1_ATTACK_JITTER_MS = 15;
        private string _targetWindowKeyword = "MapleStory";
        private bool _lastFocusState = true;

        // MP 監控：不含 F5/F11，因為那兩個是本程式自己註冊的全域熱鍵，
        // 若補 MP 鍵也用同一個鍵，SendInput 送出的按鍵會被自己的 RegisterHotKey 攔截、到不了遊戲。
        private static readonly Dictionary<string, ushort> PotionKeyMap = new()
        {
            ["Page Down"] = 0x22,
            ["Insert"] = 0x2D,
            ["Home"] = 0x24,
            ["End"] = 0x23,
            ["0"] = 0x30, ["1"] = 0x31, ["2"] = 0x32, ["3"] = 0x33, ["4"] = 0x34,
            ["5"] = 0x35, ["6"] = 0x36, ["7"] = 0x37, ["8"] = 0x38, ["9"] = 0x39,
            ["F1"] = 0x70, ["F2"] = 0x71, ["F3"] = 0x72, ["F4"] = 0x73,
            ["F6"] = 0x75, ["F7"] = 0x76, ["F8"] = 0x77, ["F9"] = 0x78, ["F10"] = 0x79, ["F12"] = 0x7B,
        };

        private Rectangle _mpBarRelativeRect; // 相對於遊戲視窗「客戶區」左上角的座標
        private bool _mpBarCalibrated = false;
        // 校準當下的客戶區尺寸。血條位置存的是絕對像素偏移、沒有按比例縮放，
        // 所以遊戲視窗一改大小或換解析度，存下來的座標就失效了。
        // 記著尺寸是為了在量測前比對，不一致就停手，而不是照著錯誤的數值亂按藥水。
        private Size _mpCalibratedClientSize = Size.Empty;
        private CancellationTokenSource? _mpMonitorCts;


        // Set 3 的提醒倒數：按下 F5 起算 4 分鐘，時間到會發出提示音，
        // 提示音最多響 20 秒，期間沒有手動重新施放就自動補放一次。
        private const int SET3_COUNTDOWN_SECONDS = 4 * 60;
        private const int SET3_ALERT_SECONDS = 20;
        private readonly System.Windows.Forms.Timer _set3CountdownTimer = new System.Windows.Forms.Timer { Interval = 1000 };
        private int _set3RemainingSeconds;
        private int _set3AlertSecondsLeft;
        private bool _set3AutoMode; // 曾經自動補放過，倒數字維持紅色直到手動按 F5
        // Set 3 的施放有自己的取消來源：它不走 Start/Stop 的 _cts，
        // 少了這個就沒有任何辦法中止卡在「等待遊戲視窗回到前景」的施放。
        private CancellationTokenSource? _set3Cts;
        private CountdownOverlayForm? _overlay;

        // 校準時學到的血條填滿色（以色相 + 飽和度表示，對亮度漸層與分隔線免疫）
        private float _mpRefHue = 0f;
        private float _mpRefSaturation = 0f;


        public Form1()
        {
            InitializeComponent();
            BuildDashboard();
            _set3CountdownTimer.Tick += Set3CountdownTimer_Tick;
        }

        private void Form1_Load(object? sender, EventArgs e)
        {
            // 註冊 F11 為緊急停止鍵
            bool success = RegisterHotKey(this.Handle, STOP_HOTKEY_ID, 0, VK_F11);
            if (!success)
            {
                MessageBox.Show("F11 熱鍵註冊失敗，可能被其他程式佔用了");
            }

            // 註冊 F5 為 Set 3 的施放技能熱鍵，這樣選到 Set 3 時不用切回工具視窗按按鈕
            bool castHotkeySuccess = RegisterHotKey(this.Handle, CAST_HOTKEY_ID, 0, VK_F5);
            if (!castHotkeySuccess)
            {
                MessageBox.Show("F5 熱鍵註冊失敗，可能被其他程式佔用了");
            }

            cmbTemplate.Items.AddRange(new object[] { "Set 1", "Set 2", "Set 3" });
            cmbTemplate.SelectedIndex = 0;
            btnStop.Enabled = false;

            foreach (string key in PotionKeyMap.Keys)
            {
                cmbMpPotionKey.Items.Add(key);
            }
            cmbMpPotionKey.SelectedItem = "Page Down";
            RestoreSettings();
            WatchSettings();
            Listen();
            StartSelectedMonitors();
            RefreshDashboard();
            pulse.Start();

            SetStatus("待機中");
        }

        private void cmbTemplate_SelectedIndexChanged(object sender, EventArgs e)
        {
            currentTemplate = cmbTemplate.SelectedIndex + 1;

            // Set 3 是手動一次性施放技能組合，不走 Start/Stop 那種持續迴圈，
            // 選到 Set 3 時額外顯示「施放技能」鍵，Start/Stop 一律保留不隱藏。
            // 攻擊間隔只有 Set 1 的平砍迴圈會用到，其他模式顯示出來只會造成誤會
            bool isSet1 = currentTemplate == 1;
            lblSet1Interval.Visible = isSet1;
            numSet1Interval.Visible = isSet1;

            bool isSet3 = currentTemplate == 3;
            btnCastSet3.Visible = isSet3;
            lblSet3Countdown.Visible = isSet3;
            chkOverlay.Visible = isSet3;
            btnMoveOverlay.Visible = isSet3 && chkOverlay.Checked;
        }

        // 同步更新狀態列文字與標題列，這樣即使視窗被切到背景／縮到工作列，
        // 從工作列滑鼠停留或 Alt-Tab 預覽也看得到目前是待機、準備中還是執行中。
        private void SetStatus(string text)
        {
            lblStatus.Text = "狀態：" + text;
            this.Text = $"MapleStory 控制器 - {text}";
        }

        // 只有目前「前景視窗」的標題包含指定關鍵字時才視為遊戲畫面，
        // 避免使用者切到瀏覽器、聊天室等其他視窗時誤觸按鍵。
        private bool IsGameWindowActive(out IntPtr hWnd)
        {
            hWnd = GetForegroundWindow();
            if (hWnd == IntPtr.Zero) return false;

            // 本工具的標題「MapleStory 控制器」也含關鍵字，必須排除，
            // 否則工具視窗在前景時會被誤判成遊戲視窗而照樣送出按鍵。
            if (hWnd == this.Handle) return false;

            var sb = new StringBuilder(256);
            GetWindowText(hWnd, sb, sb.Capacity);
            return sb.ToString().IndexOf(_targetWindowKeyword, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private void UpdateFocusStatus(bool isActive)
        {
            if (isActive == _lastFocusState) return;
            _lastFocusState = isActive;
            SetStatus(isActive ? $"執行中 - Set {currentTemplate}" : "已暫停（遊戲視窗非使用中）");
        }

        private bool HasActiveWork => _cts != null || _set3Cts != null || _hpCts != null || _mpMonitorCts != null || _skillCts != null || _selecting;

        private void FinishCloseIfIdle()
        {
            if (_closing && !HasActiveWork) BeginInvoke(new Action(Close));
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            // 保留 UI 訊息迴圈，讓取消後的 finally 能完成放鍵及清理。
            _closing = true;
            Enabled = false;
            ExecuteEmergencyStop();
            if (HasActiveWork)
            {
                e.Cancel = true;
                return;
            }
            pulse.Stop();
            _mpPopup?.Close();
            _hpPopup?.Close();
            _saveTimer.Stop();
            if (!_loadFailed) SaveSettings();
            _overlay?.Close(); // 浮動視窗不屬於主視窗，不主動關閉的話程式不會真正結束
            UnregisterHotKey(this.Handle, STOP_HOTKEY_ID);
            UnregisterHotKey(this.Handle, CAST_HOTKEY_ID);
            base.OnFormClosing(e);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0xFF && !_closing) ReadDevice(m.LParam);
            if (m.Msg == WM_HOTKEY)
            {
                int hotkeyId = m.WParam.ToInt32();
                if (hotkeyId == STOP_HOTKEY_ID)
                {
                    ExecuteEmergencyStop();
                }
                else if (hotkeyId == CAST_HOTKEY_ID)
                {
                    ExecuteCastSet3Hotkey();
                }
            }
            base.WndProc(ref m);
        }

        // Left/Up/Right/Down、Insert/Delete/Home/End/PageUp/PageDown 等鍵是「延伸鍵」，
        // 用到的 scan code 和數字鍵盤共用，若不加上 EXTENDEDKEY flag，系統和遊戲有可能
        // 誤判成鍵盤右側 NumPad 的同組編碼，導致按鍵沒有正常觸發。
        private static bool IsExtendedKey(ushort vkCode) => vkCode switch
        {
            0x21 or 0x22 or 0x23 or 0x24 or 0x25 or 0x26 or 0x27 or 0x28 => true, // PgUp/PgDn/End/Home/Left/Up/Right/Down
            0x2D or 0x2E or 0x2C => true, // Insert/Delete/PrintScreen
            0x90 or 0xA3 or 0xA5 => true, // NumLock/RightCtrl/RightAlt
            _ => false
        };

        // --- 非同步硬體級模擬 ---
        private async Task SendKeyHardwareAsync(ushort vkCode, CancellationToken token, IntPtr mpWindow = default, int hold = 25, bool skill = false)
        {
            // 模式等待焦點恢復，MP 則丟棄失焦前的讀值，下一輪重新量測。

            ushort scanCode = (ushort)MapVirtualKey(vkCode, 0);
            uint extraFlag = IsExtendedKey(vkCode) ? KEYEVENTF_EXTENDEDKEY : 0;

            INPUT inputDown = new INPUT();
            inputDown.type = INPUT_KEYBOARD;
            inputDown.ki = new KEYBDINPUT { wVk = 0, wScan = scanCode, dwFlags = KEYEVENTF_SCANCODE | extraFlag, time = 0, dwExtraInfo = IntPtr.Zero };

            INPUT inputUp = new INPUT();
            inputUp.type = INPUT_KEYBOARD;
            inputUp.ki = new KEYBDINPUT { wVk = 0, wScan = scanCode, dwFlags = KEYEVENTF_SCANCODE | KEYEVENTF_KEYUP | extraFlag, time = 0, dwExtraInfo = IntPtr.Zero };
            int size = Marshal.SizeOf<INPUT>();
            while (true)
            {
                await _sendKeyLock.WaitAsync(token);
                try
                {
                    token.ThrowIfCancellationRequested();
                    bool active = IsGameWindowActive(out IntPtr foreground);
                    if (mpWindow == IntPtr.Zero) UpdateFocusStatus(active);
                    else if (!active || foreground != mpWindow) return;

                    if (skill && (Manual || _paused)) return;
                    if (!_selecting && active && (mpWindow != IntPtr.Zero || (!Blocked && (_set3Cts == null || token == _set3Cts.Token))))
                    {
                        if (mpWindow == IntPtr.Zero)
                            _lastAction = $"送出  {((Keys)vkCode)}   ·   {hold} ms";
                        if (SendInput(1, new[] { inputDown }, size) != 1)
                            throw new InvalidOperationException($"無法按下按鍵 0x{vkCode:X2}，請確認視窗權限。");
                        try
                        {
                            if (hold <= 25) await Task.Delay(hold, token);
                            else
                            {
                                long end = Now + hold;
                                while (Now < end && !Blocked && GetForegroundWindow() == foreground)
                                    await Task.Delay((int)Math.Clamp(end - Now, 1, 20), token);
                            }
                        }
                        finally
                        {
                            if (SendInput(1, new[] { inputUp }, size) != 1)
                                throw new InvalidOperationException($"無法放開按鍵 0x{vkCode:X2}，請手動放開並確認視窗權限。");
                        }
                        return;
                    }
                }
                finally
                {
                    _sendKeyLock.Release();
                }
                await Task.Delay(_lastFocusState ? 35 : 200, token);
            }
        }

        // --- 開始按鈕事件 ---
        private async void btnStart_Click(object sender, EventArgs e)
        {
            if (_closing || _cts != null || _set3Cts != null) return;

            if (currentTemplate == 3)
            {
                MessageBox.Show("Set 3 請改用「施放技能」按鈕。");
                return;
            }

            _started = Now;
            _cycles = 0;
            _lastAction = "準備中";
            _moveRemaining = (long)moveSeconds.Value * 1000;
            _nextF = Now + 273000;
            _paused = false;
            _cts = new CancellationTokenSource();
            btnStart.Enabled = false;
            btnStop.Enabled = true;
            cmbTemplate.Enabled = false;
            txtWindowTitle.Enabled = false;
            numSet1Interval.Enabled = false;
            RefreshWindowKeyword();
            _set1AttackIntervalMs = (int)numSet1Interval.Value;
            _lastFocusState = true;
            SetStatus($"準備中，3 秒後開始 Set {currentTemplate}，請切換到遊戲視窗");

            try
            {
                // 等待 3 秒讓玩家切換視窗
                await Task.Delay(3000, _cts.Token);
                SetStatus($"執行中 - Set {currentTemplate}");

                // 排程只做短暫操作與非同步等待，留在 UI 執行緒存取視窗。
                if (currentTemplate == 1)
                    await RunTemplate1Async(_cts.Token);
                else if (currentTemplate == 2)
                    await RunTemplate2Async(_cts.Token);
            }
            catch (OperationCanceledException) { } // 使用者按 Stop／F11，正常流程
            catch (Exception ex)
            {
                // btnStart_Click 是 async void，未攔截的例外會讓整個程式直接終止，
                // 這裡收斂成訊息框，至少不會把使用者的執行狀態一起帶走。
                MessageBox.Show($"執行 Set {currentTemplate} 時發生錯誤：\n{ex.Message}");
            }
            finally
            {
                _cts?.Dispose();
                _cts = null;
                btnStart.Enabled = true;
                btnStop.Enabled = false;
                cmbTemplate.Enabled = true;
                txtWindowTitle.Enabled = !HasActiveWork;
                numSet1Interval.Enabled = true;
                SetStatus("待機中");
                FinishCloseIfIdle();
            }
        }

        // ==========================================
        // Set 1 只在實際攻擊期間累計移動時間。
        private async Task RunTemplate1Async(CancellationToken token)
        {
            _nextF = Now + Random.Shared.Next(267000, 273001);
            long elapsed = 0;
            while (!token.IsCancellationRequested)
            {
                if (Now >= _nextF)
                {
                    await ModeDelay(Random.Shared.Next(150, 501), token);
                    await SendKeyHardwareAsync(0x46, token);
                    _nextF = Now + Random.Shared.Next(267000, 273001);
                }
                long interval = (long)moveSeconds.Value * 1000;
                if (!move.Checked) elapsed = 0;
                if (move.Checked && elapsed >= interval)
                {
                    await MovePair(token);
                    elapsed = 0;
                }
                _moveRemaining = interval - elapsed;
                await SendKeyHardwareAsync(0x41, token);
                _cycles++;
                int delay = Math.Max(1, _set1AttackIntervalMs + Random.Shared.Next(-SET1_ATTACK_JITTER_MS, SET1_ATTACK_JITTER_MS + 1));
                elapsed += 25 + await ModeDelay(delay, token);
            }
        }

        // ==========================================
        // 模板二：固定順序排程走位
        private async Task RunTemplate2Async(CancellationToken token)
        {
            Random rand = new Random();

            // 【必須宣告在迴圈外】原本放在迴圈內，每輪都被重設為 0，遞增後永遠是 1，
            // 導致下面 move_count >= 3 的左右走位區塊從來沒有執行過。
            int move_count = 0;

            while (!token.IsCancellationRequested)
            {
                _cycles++;
                // ===  按 F 鍵 (F = 0x46) ===
                await SendKeyHardwareAsync(0x46, token);
                await ModeDelay(rand.Next(3001, 4000), token);

                // === 按下空白鍵 (空白 = 0x20) ===
                await SendKeyHardwareAsync(0x20, token);
                // 原固定 5000ms 調整為：4.7秒 ~ 5.3秒 隨機冷卻發呆
                await ModeDelay(rand.Next(4700, 5301), token);

                // === 按下 D 鍵 (D = 0x44) ===
                await SendKeyHardwareAsync(0x44, token);
                // 原固定 1000ms 調整為：0.9秒 ~ 1.2秒 隨機硬直
                await ModeDelay(rand.Next(3500, 4500), token);

                // === 按 C 鍵 (C = 0x43) ===
                await SendKeyHardwareAsync(0x43, token);
                await ModeDelay(rand.Next(3500, 4500), token);

                // === 按 X 鍵 (X = 0x58) ===
                await SendKeyHardwareAsync(0x58, token);
                await ModeDelay(rand.Next(3500, 4500), token);


                move_count++;
                if (move_count >= 3)
                {
                    // 往右兩下 (左箭頭 = 0x25)
                    await SendKeyHardwareAsync(0x25, token);
                    await ModeDelay(Random.Shared.Next(100, 180), token);
                    await SendKeyHardwareAsync(0x25, token);
                    await ModeDelay(Random.Shared.Next(100, 180), token);

                    await ModeDelay(rand.Next(1500, 2101), token);

                    // 往右兩下 (右箭頭 = 0x27)
                    await SendKeyHardwareAsync(0x27, token);
                    await ModeDelay(Random.Shared.Next(100, 180), token);
                    await SendKeyHardwareAsync(0x27, token);
                    await ModeDelay(Random.Shared.Next(100, 180), token);

                    move_count = 0;
                }
                int randomLongDelay = 150000 + rand.Next(-4000, 1001);
                await ModeDelay(randomLongDelay, token);

                /*
                await SendKeyHardwareAsync(0x25, token);
                await ModeDelay(rand.Next(80, 151), token); // 隨機雙擊間隔 80ms ~ 150ms (更像人類手速)
                await SendKeyHardwareAsync(0x25, token);

                // 原固定 3000ms 調整為：2.7秒 ~ 3.3秒 隨機走位停頓
                await ModeDelay(rand.Next(2700, 3301), token);

                // === 按下空白鍵 (空白 = 0x20) ===
                await SendKeyHardwareAsync(0x20, token);
                // 原固定 5000ms 調整為：4.7秒 ~ 5.3秒 隨機冷卻發呆
                await ModeDelay(rand.Next(4700, 5301), token);

                // === 按下 D 鍵 (D = 0x44) ===
                await SendKeyHardwareAsync(0x44, token);
                // 原固定 1000ms 調整為：0.9秒 ~ 1.2秒 隨機硬直
                await ModeDelay(rand.Next(1500, 3001), token);

                // ===  按 F 鍵 (F = 0x46) ===
                await SendKeyHardwareAsync(0x46, token);
                await ModeDelay(rand.Next(1500, 3001), token);

                // === 按 C 鍵 (C = 0x43) ===
                await SendKeyHardwareAsync(0x43, token);
                await ModeDelay(rand.Next(2001, 3001), token);

                // === 按 X 鍵 (X = 0x58) ===
                await SendKeyHardwareAsync(0x58, token);
                await ModeDelay(rand.Next(2000, 3001), token);


                move_count++;
                if (move_count == 3)
                {
                    for (int i = 0; i <= 3; i++)
                    {
                        // 往右兩下 (右箭頭 = 0x27)
                        await SendKeyHardwareAsync(0x27, token);
                        await ModeDelay(rand.Next(80, 151), token); // 隨機雙擊間隔
                        await SendKeyHardwareAsync(0x27, token);

                        // 原固定 500ms 調整為：0.45秒 ~ 0.6秒 每步微調
                        await ModeDelay(rand.Next(450, 601), token);
                    }
                    await SendKeyHardwareAsync(0x39, token);
                    await ModeDelay(rand.Next(900, 1201), token);
                    move_count = 0;
                }
                int randomLongDelay = 250000 + rand.Next(-4000, 4001);
                await ModeDelay(randomLongDelay, token);
                */
            }
        }

        private void btnStop_Click(object sender, EventArgs e)
        {
            ExecuteStop();
        }

        private void ExecuteEmergencyStop()
        {
            ExecuteStop();
            monitor.Checked = false;
            chkMpMonitor.Checked = false;
            hpEnabled.Checked = false;
            ClearAlarm();
        }

        // Stop 停止模式及自動施放，保留獨立的 MP 監控。
        private void ExecuteStop()
        {
            _paused = false;
            if (_cts != null)
            {
                // 立刻鎖住 Stop 鍵並更新狀態，避免使用者在停止過程中重複按 F11／Stop
                btnStop.Enabled = false;
                SetStatus("停止中...");
                _cts.Cancel();
            }

            _set3Cts?.Cancel();

            if (_set3CountdownTimer.Enabled)
            {
                StopSet3Countdown();
            }
        }

        private void StopSet3Countdown()
        {
            _set3CountdownTimer.Stop();
            _set3AlertSecondsLeft = 0;
            _set3AutoMode = false;

            lblSet3Countdown.Text = "倒數：已停止";
            lblSet3Countdown.ForeColor = SystemColors.ControlText;
            _overlay?.SetText("倒數：已停止");
            _overlay?.SetHighlighted(false);
        }

        // ==========================================
        // Set 3：依序施放 A > F > X > C 一輪就結束（不會持續循環）
        private async void btnCastSet3_Click(object sender, EventArgs e)
        {
            await CastSet3Async(isAuto: false);
        }

        // F5 熱鍵版本：只有選到 Set 3 時才有作用，避免在 Set 1/2 執行中誤觸
        private async void ExecuteCastSet3Hotkey()
        {
            if (currentTemplate != 3) return;
            await CastSet3Async(isAuto: false);
        }

        private async Task CastSet3Async(bool isAuto)
        {
            if (_closing || _set3Cts?.IsCancellationRequested == true) return;
            if (_cts == null && _set3Cts == null) { _started = Now; _paused = false; _cycles = 0; _lastFocusState = true; }
            // 倒數從「按下 F5 的當下」起算，所以在技能序列開始前就先重新計時。
            // 手動施放會把自動模式解除（字轉回黑色），自動補放則維持紅字提醒。
            _set3AutoMode = isAuto;
            StartSet3Countdown();

            // 已經有一輪施放在進行中就不重疊觸發。
            // 注意這個 return 必須放在 StartSet3Countdown() 之後：自動補放是由計時器
            // 停掉自己之後才呼叫進來的，若在這裡直接返回而沒重啟倒數，計時器就再也不會
            // 被啟動，倒數與提醒會永久停擺。
            if (_set3Cts != null) return;

            RefreshWindowKeyword();
            _lastFocusState = true;
            _set3Cts = new CancellationTokenSource();
            CancellationToken token = _set3Cts.Token;

            btnCastSet3.Enabled = false;
            cmbTemplate.Enabled = false;
            txtWindowTitle.Enabled = false;
            SetStatus("施放中 - Set 3");

            try
            {
                // 傳入真正的 token（原本是 CancellationToken.None）：SendKeyHardwareAsync 在
                // 遊戲視窗不在前景時會原地等待，沒有 token 就無法中止，整個介面會一直鎖著。
                await SendKeyHardwareAsync(0x41, token); // A
                await ModeDelay(Random.Shared.Next(1000, 3001), token);
                await SendKeyHardwareAsync(0x46, token); // F
                await ModeDelay(Random.Shared.Next(1000, 3001), token);
                await SendKeyHardwareAsync(0x58, token); // X
                await ModeDelay(Random.Shared.Next(1000, 3001), token);
                await SendKeyHardwareAsync(0x43, token); // C
            }
            catch (OperationCanceledException)
            {
                // 使用者按了 F11／Stop 中止施放，屬正常流程
            }
            catch (Exception ex)
            {
                // 這個方法會被 async void（按鈕、F5 熱鍵）與計時器的 fire-and-forget 呼叫，
                // 例外逸出就是程式終止或被靜默吞掉，兩種都不好，統一在這裡收斂。
                StopSet3Countdown();
                MessageBox.Show($"Set 3 施放時發生錯誤：\n{ex.Message}");
            }
            finally
            {
                _set3Cts.Dispose();
                _set3Cts = null;
                btnCastSet3.Enabled = true;
                cmbTemplate.Enabled = _cts == null;
                txtWindowTitle.Enabled = !HasActiveWork;
                SetStatus(_cts == null ? "待機中" : $"執行中 - Set {currentTemplate}");
                FinishCloseIfIdle();
            }
        }

        private void StartSet3Countdown()
        {
            _set3CountdownTimer.Stop();
            _set3RemainingSeconds = SET3_COUNTDOWN_SECONDS;
            _set3AlertSecondsLeft = 0;
            UpdateSet3CountdownLabel();
            _set3CountdownTimer.Start();
        }

        private void Set3CountdownTimer_Tick(object? sender, EventArgs e)
        {
            // 警示階段：每秒響一次提示音，最多維持 SET3_ALERT_SECONDS 秒。
            // 期間手動按 F5 會重新計時並解除警示；撐完都沒人理就自動補放一次。
            if (_set3AlertSecondsLeft > 0)
            {
                _set3AlertSecondsLeft--;
                if (_set3AlertSecondsLeft > 0)
                {
                    UpdateSet3CountdownLabel();
                    PlayReminderBeep();
                    return;
                }

                // 不在這裡 Stop()：CastSet3Async 一進去就會 StartSet3Countdown() 重設計時器，
                // 由它統一負責，避免「停掉計時器後又被提早 return」而導致倒數永久停擺。
                _ = CastSet3Async(isAuto: true); // 內部會重新啟動倒數並維持紅字
                return;
            }

            _set3RemainingSeconds--;

            if (_set3RemainingSeconds > 0)
            {
                UpdateSet3CountdownLabel();
                return;
            }

            // 倒數歸零，進入警示階段
            _set3AlertSecondsLeft = SET3_ALERT_SECONDS;
            UpdateSet3CountdownLabel();
            PlayReminderBeep();
        }

        private void UpdateSet3CountdownLabel()
        {
            bool alerting = _set3AlertSecondsLeft > 0;
            string text = alerting
                ? $"時間到！{_set3AlertSecondsLeft} 秒後自動施放"
                : $"倒數：{_set3RemainingSeconds / 60}:{_set3RemainingSeconds % 60:00}";

            // 自動補放過之後字會一直維持紅色，直到自己再按一次 F5 才恢復
            bool highlight = alerting || _set3AutoMode;

            lblSet3Countdown.Text = text;
            lblSet3Countdown.ForeColor = highlight ? Color.Red : SystemColors.ControlText;
            _overlay?.SetText(text);
            _overlay?.SetHighlighted(highlight);
        }

        private void chkOverlay_CheckedChanged(object sender, EventArgs e)
        {
            btnMoveOverlay.Visible = chkOverlay.Checked;

            if (chkOverlay.Checked)
            {
                if (_overlay == null || _overlay.IsDisposed)
                {
                    _overlay = new CountdownOverlayForm();
                    _overlay.Location = GetDefaultOverlayLocation();
                }
                _overlay.Show();
                if (_set3CountdownTimer.Enabled)
                {
                    UpdateSet3CountdownLabel();
                }
                else
                {
                    _overlay.SetText("倒數：未開始");
                    _overlay.SetHighlighted(false);
                }
            }
            else
            {
                _overlay?.Hide();
            }
        }

        // 預設擺在遊戲視窗客戶區的右上角附近；找不到遊戲視窗就擺在主螢幕右上角
        private Point GetDefaultOverlayLocation()
        {
            IntPtr gameHwnd = FindGameWindow();
            if (gameHwnd != IntPtr.Zero)
            {
                Rectangle clientRect = GetGameClientScreenRect(gameHwnd);
                if (clientRect.Width > 0 && clientRect.Height > 0)
                {
                    return new Point(clientRect.Right - 220, clientRect.Y + 20);
                }
            }

            Rectangle screen = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1920, 1080);
            return new Point(screen.Right - 220, screen.Y + 20);
        }

        private void btnMoveOverlay_Click(object sender, EventArgs e)
        {
            if (_overlay == null || _overlay.IsDisposed) return;

            // 解鎖時關閉點擊穿透才拖得動，拖好後再鎖回去恢復不擋滑鼠
            _overlay.ClickThrough = !_overlay.ClickThrough;
            btnMoveOverlay.Text = _overlay.ClickThrough ? "解鎖位置（可拖曳）" : "鎖定位置（完成拖曳）";
        }

        // 每次呼叫響一短聲（由計時器每秒觸發一次）。
        // Console.Beep 是同步阻塞的，丟到背景執行緒才不會卡住整個介面。
        private static void PlayReminderBeep()
        {
            Task.Run(() =>
            {
                try
                {
                    Console.Beep(1000, 200);
                }
                catch
                {
                    // 某些環境（例如沒有喇叭裝置）呼叫 Beep 會失敗，忽略即可
                }
            });
        }

        // ==========================================
        // MP 監控：抓螢幕上 MP 條那塊區域的顏色，量測填滿比例，低於門檻就按補 MP 鍵

        // 用標題關鍵字找遊戲視窗，不管它目前是不是前景視窗
        // （校準當下使用者點的是本工具的按鈕，前景視窗會是本工具自己，不是遊戲）
        private void RefreshWindowKeyword()
        {
            _targetWindowKeyword = string.IsNullOrWhiteSpace(txtWindowTitle.Text)
                ? "MapleStory" : txtWindowTitle.Text.Trim();
        }

        private IntPtr FindGameWindow()
        {
            IntPtr found = IntPtr.Zero;
            EnumWindows((hWnd, lParam) =>
            {
                if (!IsWindowVisible(hWnd)) return true;

                // 【重要】排除本工具自己的視窗：標題「MapleStory 控制器」同樣包含關鍵字，
                // 若不排除，校準時會把縮到最小的自己當成遊戲視窗，取到 0x0 的客戶區而崩潰。
                if (hWnd == this.Handle) return true;
                if (_overlay != null && !_overlay.IsDisposed && hWnd == _overlay.Handle) return true;

                // 最小化的視窗客戶區是 0x0，一樣不能拿來當擷取目標
                if (IsIconic(hWnd)) return true;

                var sb = new StringBuilder(256);
                GetWindowText(hWnd, sb, sb.Capacity);
                if (sb.Length > 0 && sb.ToString().IndexOf(_targetWindowKeyword, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    GetClientRect(hWnd, out RECT rect);
                    if (rect.Right - rect.Left <= 0 || rect.Bottom - rect.Top <= 0) return true;

                    found = hWnd;
                    return false;
                }
                return true;
            }, IntPtr.Zero);
            return found;
        }

        private static Rectangle GetGameClientScreenRect(IntPtr hWnd)
        {
            GetClientRect(hWnd, out RECT rect);
            POINT topLeft = new POINT { X = 0, Y = 0 };
            ClientToScreen(hWnd, ref topLeft);
            return new Rectangle(topLeft.X, topLeft.Y, rect.Right - rect.Left, rect.Bottom - rect.Top);
        }

        private async void btnCalibrateMp_Click(object sender, EventArgs e) => await Calibrate(false);
        private async void chkMpMonitor_CheckedChanged(object sender, EventArgs e) => await ChangeMonitor(false);
    }
}
