using System;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace MapleStory
{
    // 最後 5 秒每秒響一聲，歸零短暫亮起，停在 0 秒直到重設。
    // 直接點一下浮窗即可重新計時；按住拖曳超過一小段距離則改為移動位置。
    // 與合併狀態浮窗不同，它必須能接收點擊，所以不做點擊穿透；
    // 但仍是 WS_EX_NOACTIVATE，點擊時不會搶走遊戲的焦點，送鍵判斷不受影響。
    public sealed class ZakumTimerForm : Form
    {
        private const int WS_EX_NOACTIVATE = 0x08000000;
        private const int WS_EX_TOOLWINDOW = 0x00000080;
        private const int WM_MOUSEACTIVATE = 0x0021, MA_NOACTIVATE = 3;

        public const int CycleSeconds = 40;
        public const int WarnSeconds = 5;

        private readonly System.Windows.Forms.Timer _timer = new() { Interval = 100 };
        private readonly Font _titleFont = new("Microsoft JhengHei UI", 11f, FontStyle.Bold);
        private readonly Font _bigFont = new("Microsoft JhengHei UI", 30f, FontStyle.Bold);
        private readonly Font _hintFont = new("Microsoft JhengHei UI", 9f);
        private long _deadline;
        private long _pausedMs, _flashUntil;
        private string? _shortcut;
        private int _shownSeconds = -1;

        private bool _pressed, _dragging;
        private Point _pressScreen, _pressLocation;

        private static long Now => Environment.TickCount64;

        public ZakumTimerForm()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            BackColor = Color.FromArgb(16, 22, 36);
            Opacity = 0.88;
            DoubleBuffered = true;
            Cursor = Cursors.Hand;
            Text = string.Empty; // 標題留空，避免被主程式的視窗關鍵字搜尋誤判成遊戲視窗
            float s = DeviceDpi / 96f;
            ClientSize = new Size((int)(210 * s), (int)(138 * s));
            _timer.Tick += (_, _) => Tick();
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW;
                return cp;
            }
        }

        protected override bool ShowWithoutActivation => true;

        public bool Running => _timer.Enabled;

        public void SetShortcut(string? shortcut)
        {
            _shortcut = shortcut;
            Invalidate();
        }

        public void Restart()
        {
            _pausedMs = _flashUntil = 0;
            _deadline = Now + CycleSeconds * 1000L;
            _shownSeconds = -1;
            _timer.Start();
            Tick();
        }

        public void Stop() => _timer.Stop();

        private void TogglePause()
        {
            if (_pausedMs > 0)
            {
                _deadline = Now + _pausedMs;
                _pausedMs = 0;
                _timer.Start();
            }
            else
            {
                long left = _deadline - Now;
                if (left <= 0) return;
                _pausedMs = left;
                _timer.Stop();
            }
            Invalidate();
        }

        private void Tick()
        {
            long now = Now;
            if (now >= _deadline)
            {
                if (_shownSeconds != 0)
                {
                    _shownSeconds = 0;
                    _flashUntil = now + 300;
                }
                else if (now < _flashUntil) return;
                else
                {
                    _timer.Stop();
                    _flashUntil = 0;
                }
                Invalidate();
                return;
            }

            int seconds = (int)((_deadline - now + 999) / 1000);
            if (seconds == _shownSeconds) return;
            // 只有「倒數途中跨進最後 5 秒」才響，剛重新計時那一下不響
            if (_shownSeconds != -1 && seconds <= WarnSeconds && seconds > 0) Beep(1000, 160);
            _shownSeconds = seconds;
            Invalidate();
        }

        private static void Beep(int frequency, int duration)
        {
            // Console.Beep 是同步阻塞的，丟到背景執行緒才不會卡住介面
            Task.Run(() =>
            {
                try { Console.Beep(frequency, duration); }
                catch { System.Media.SystemSounds.Exclamation.Play(); }
            });
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            float s = DeviceDpi / 96f;
            int seconds = _shownSeconds;
            bool flash = _flashUntil > Now;
            bool paused = _pausedMs > 0;
            var g = e.Graphics;

            if (flash)
                using (var warn = new SolidBrush(Color.FromArgb(184, 28, 42)))
                    g.FillRectangle(warn, ClientRectangle);

            var flags = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding;
            int w = ClientSize.Width;
            TextRenderer.DrawText(g, paused ? "炎魔 黑水 · 已暫停" : "炎魔 黑水", _titleFont, new Rectangle(0, (int)(6 * s), w, (int)(24 * s)),
                Color.FromArgb(255, 196, 64), flags);
            Color tone = seconds <= WarnSeconds ? Color.FromArgb(255, 97, 106) :
                seconds <= 10 ? Color.Orange : Color.SpringGreen;
            TextRenderer.DrawText(g, $"{seconds} 秒", _bigFont, new Rectangle(0, (int)(28 * s), w, (int)(60 * s)),
                flash || paused ? Color.White : tone, flags);
            TextRenderer.DrawText(g, _shortcut == null ? "快捷鍵衝突 · 點擊重設" : _shortcut == "" ? "點擊重設" : $"點擊或按 {_shortcut} 重設",
                _hintFont, new Rectangle(0, (int)(88 * s), w, (int)(21 * s)), _shortcut == null ? Color.Orange : Color.White, flags);
            TextRenderer.DrawText(g, paused ? "右鍵繼續 · 拖曳移動" : "右鍵暫停 · 拖曳移動", _hintFont,
                new Rectangle(0, (int)(109 * s), w, (int)(21 * s)), Color.LightSteelBlue, flags);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            _pressed = true;
            _dragging = false;
            _pressScreen = Cursor.Position;
            _pressLocation = Location;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (!_pressed) return;
            var now = Cursor.Position;
            int dx = now.X - _pressScreen.X, dy = now.Y - _pressScreen.Y;
            // 移動超過系統拖曳門檻才算拖曳，手抖一下仍算點擊
            if (!_dragging && (Math.Abs(dx) > SystemInformation.DragSize.Width || Math.Abs(dy) > SystemInformation.DragSize.Height))
                _dragging = true;
            if (_dragging) Location = new Point(_pressLocation.X + dx, _pressLocation.Y + dy);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button == MouseButtons.Right && !_pressed) { TogglePause(); return; }
            if (e.Button != MouseButtons.Left || !_pressed) return;
            bool click = !_dragging;
            _pressed = _dragging = false;
            if (click) Restart();
        }

        protected override void WndProc(ref Message m)
        {
            // 被點到時不要變成前景視窗，遊戲保持使用中
            if (m.Msg == WM_MOUSEACTIVATE)
            {
                m.Result = (IntPtr)MA_NOACTIVATE;
                return;
            }
            base.WndProc(ref m);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _timer.Dispose();
                _titleFont.Dispose();
                _bigFont.Dispose();
                _hintFont.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
