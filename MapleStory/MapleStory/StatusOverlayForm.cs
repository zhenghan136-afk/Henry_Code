using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace MapleStory
{
    // 浮窗中的一行：左側色條與標籤（HP / MP / Set 3 / 警報），右側為內容。
    public readonly record struct OverlayRow(string Tag, string Text, Color Accent, bool Alert);

    // 合併後唯一的置頂浮窗：HP、MP、Set 3 倒數與警報各佔一行，依啟用項目自動增減行數。
    // 刻意設定為 WS_EX_NOACTIVATE，確保它永遠不會搶走焦點——
    // 否則一旦它變成前景視窗，主程式的「遊戲視窗使用中」判斷就會失效而停止送鍵。
    // 鎖定時加上 WS_EX_TRANSPARENT，滑鼠點擊會直接穿過去給下面的遊戲。
    public sealed class StatusOverlayForm : Form
    {
        [DllImport("user32.dll", SetLastError = true)]
        private static extern int GetWindowLong(IntPtr hWnd, int nIndex);
        [DllImport("user32.dll")]
        private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

        private const int GWL_EXSTYLE = -20;
        private const int WS_EX_TRANSPARENT = 0x00000020;
        private const int WS_EX_LAYERED = 0x00080000;
        private const int WS_EX_NOACTIVATE = 0x08000000;
        private const int WS_EX_TOOLWINDOW = 0x00000080;

        // 以最長的常見內容當最小寬度，避免數字跳動時浮窗寬度跟著抖動
        private const string WidestText = "時間到！20 秒後自動施放";
        private const string WidestTag = "Set 3";

        private readonly Font _textFont = new Font("Microsoft JhengHei UI", 13f, FontStyle.Bold);
        private readonly Font _tagFont = new Font("Microsoft JhengHei UI", 10f, FontStyle.Bold);
        private OverlayRow[] _rows = Array.Empty<OverlayRow>();
        private bool _clickThrough;

        public StatusOverlayForm()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            BackColor = Color.FromArgb(16, 22, 36);
            Opacity = 0.82;
            DoubleBuffered = true;
            Text = string.Empty; // 標題留空，避免被主程式的視窗關鍵字搜尋誤判成遊戲視窗
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= WS_EX_LAYERED | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW;
                return cp;
            }
        }

        // 讓視窗不會因為被點到而變成前景視窗
        protected override bool ShowWithoutActivation => true;

        private float Scale1 => DeviceDpi / 96f;

        public void SetRows(IReadOnlyList<OverlayRow> rows)
        {
            if (rows.SequenceEqual(_rows)) return;
            _rows = rows.ToArray();

            float s = Scale1;
            int pad = (int)(10 * s), gap = (int)(10 * s), accent = (int)(5 * s);
            int tagWidth = TextRenderer.MeasureText(WidestTag, _tagFont).Width;
            int textWidth = TextRenderer.MeasureText(WidestText, _textFont).Width;
            foreach (var row in _rows)
            {
                tagWidth = Math.Max(tagWidth, TextRenderer.MeasureText(row.Tag, _tagFont).Width);
                textWidth = Math.Max(textWidth, TextRenderer.MeasureText(row.Text, _textFont).Width);
            }
            int lineHeight = TextRenderer.MeasureText("HP", _textFont).Height + (int)(8 * s);
            // 只改大小不改左上角，拖好的位置不會因為行數增減而跑掉
            ClientSize = new Size(pad * 2 + accent + gap + tagWidth + gap + textWidth,
                                  pad * 2 + lineHeight * Math.Max(1, _rows.Length));
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            float s = Scale1;
            int pad = (int)(10 * s), gap = (int)(10 * s), accent = (int)(5 * s);
            int tagWidth = TextRenderer.MeasureText(WidestTag, _tagFont).Width;
            foreach (var row in _rows)
                tagWidth = Math.Max(tagWidth, TextRenderer.MeasureText(row.Tag, _tagFont).Width);
            int lineHeight = TextRenderer.MeasureText("HP", _textFont).Height + (int)(8 * s);

            for (int i = 0; i < _rows.Length; i++)
            {
                var row = _rows[i];
                int y = pad + i * lineHeight;
                using (var brush = new SolidBrush(row.Accent))
                    e.Graphics.FillRectangle(brush, pad, y + (int)(4 * s), accent, lineHeight - (int)(8 * s));

                var tagRect = new Rectangle(pad + accent + gap, y, tagWidth, lineHeight);
                TextRenderer.DrawText(e.Graphics, row.Tag, _tagFont, tagRect, row.Accent,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);

                var textRect = new Rectangle(tagRect.Right + gap, y, ClientSize.Width - tagRect.Right - gap - pad, lineHeight);
                TextRenderer.DrawText(e.Graphics, row.Text, _textFont, textRect, row.Alert ? Color.OrangeRed : Color.White,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
            }
        }

        public bool ClickThrough
        {
            get => _clickThrough;
            set
            {
                _clickThrough = value;
                Cursor = value ? Cursors.Default : Cursors.SizeAll;
                if (!IsHandleCreated) return;

                int exStyle = GetWindowLong(Handle, GWL_EXSTYLE);
                exStyle = value ? exStyle | WS_EX_TRANSPARENT : exStyle & ~WS_EX_TRANSPARENT;
                SetWindowLong(Handle, GWL_EXSTYLE, exStyle);
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            ClickThrough = _clickThrough; // handle 建立後才能真正套用樣式
        }

        protected override void WndProc(ref Message m)
        {
            // 解鎖時整個浮窗都當作標題列，直接拖曳即可移動；鎖定時穿透給下層視窗。
            const int WM_NCHITTEST = 0x84, HTCAPTION = 2, HTTRANSPARENT = -1;
            if (m.Msg == WM_NCHITTEST)
            {
                m.Result = (IntPtr)(_clickThrough ? HTTRANSPARENT : HTCAPTION);
                return;
            }
            base.WndProc(ref m);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _textFont.Dispose();
                _tagFont.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
