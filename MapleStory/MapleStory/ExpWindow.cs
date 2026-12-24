using System.Drawing.Drawing2D;

namespace MapleStory;

public partial class Form1
{
    // 經驗浮窗：按住按鈕以外的任何地方可拖曳，滑鼠移入時顯示大小滑桿。
    private sealed class ExpWindow : Form
    {
        public const int MinZoom = 60, MaxZoom = 200;
        private const float BaseFont = 10.5f;
        private readonly Label[] numbers = new Label[4];
        private readonly Label note = new(), fill = new(), reading = new();
        private readonly Panel track = new();
        private readonly Button restart;
        private readonly ZoomSlider slider = new();
        private readonly System.Windows.Forms.Timer hover = new() { Interval = 150 };
        // 100% 時的版面。每次都從這裡換算，反覆縮放才不會累積誤差。
        private readonly (Control Item, Rectangle Bounds)[] layout;
        private Point? dragFrom;
        private bool showReading;
        private int percent;
        protected override bool ShowWithoutActivation => true;
        protected override CreateParams CreateParams
        {
            get { var p = base.CreateParams; p.ExStyle |= 0x08000080; return p; }
        }
        public int Zoom { get; private set; } = 100;
        public event EventHandler? ZoomChanged;
        public void ShowTargetError() => reading.Text = "請先選取遊戲，已保留統計";

        public ExpWindow(EventHandler onRestart, int zoom)
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            BackColor = Color.FromArgb(30, 31, 44);
            ForeColor = Color.White;
            Font = new Font("Microsoft JhengHei UI", BaseFont);
            AutoScaleMode = AutoScaleMode.None;
            DoubleBuffered = true;
            string[] labels = ["統計時間", "EXP／分", "預估 10 分", "近 10 分累積"];
            for (int i = 0; i < 4; i++)
            {
                Caption(this, labels[i], 18, 7 + i * 31, 110);
                var n = numbers[i] = Put(this, new Label(), 130, 7 + i * 31, 182);
                n.TextAlign = ContentAlignment.MiddleRight;
                n.ForeColor = ExpBlue;
            }
            Put(this, track, 18, 139, 294, 8);
            track.BackColor = Color.FromArgb(59, 60, 77);
            track.Controls.Add(fill);
            fill.BackColor = Color.Turquoise;
            Put(this, note, 18, 153, 202);
            restart = ActionButton(this, "重新計算", 222, 155, 90, onRestart);
            restart.Height = 30;
            restart.TabStop = false;
            restart.BackColor = Color.FromArgb(25, 94, 156);
            restart.ForeColor = Color.White;
            Put(this, reading, 8, 187, 314, 32);
            reading.TextAlign = ContentAlignment.MiddleCenter;
            layout = Controls.Cast<Control>().Select(c => (c, c.Bounds)).ToArray();

            Cursor = Cursors.SizeAll;
            foreach (var surface in layout.Select(x => x.Item).Where(c => c != restart).Append(fill).Append(this))
            {
                surface.MouseDown += (_, e) => { if (e.Button == MouseButtons.Left) dragFrom = Relative(surface, e.Location); };
                surface.MouseMove += (_, e) =>
                {
                    if (dragFrom is not Point from) return;
                    var now = Relative(surface, e.Location);
                    Location = new Point(Left + now.X - from.X, Top + now.Y - from.Y);
                };
                surface.MouseUp += (_, _) => EndDrag();
                surface.MouseCaptureChanged += (_, _) => EndDrag();
            }

            // 滑桿的大小與位置不隨縮放改變，拖曳時才不會從滑鼠底下跑掉。
            float dpi = DeviceDpi / 96f;
            slider.SetBounds((int)(10 * dpi), (int)(4 * dpi), (int)(176 * dpi), (int)(30 * dpi));
            slider.Visible = false;
            slider.Changed += value => { ApplyZoom(value); ZoomChanged?.Invoke(this, EventArgs.Empty); };
            slider.Released += KeepOnScreen;
            Controls.Add(slider);
            slider.BringToFront();
            hover.Tick += (_, _) => { if (dragFrom == null) slider.Visible = slider.Capture || Bounds.Contains(MousePosition); };
            VisibleChanged += (_, _) => { hover.Enabled = Visible; if (!Visible) slider.Visible = false; };
            ApplyZoom(zoom);
        }

        private Point Relative(Control source, Point point) => PointToClient(source.PointToScreen(point));

        private void EndDrag()
        {
            if (dragFrom == null) return;
            dragFrom = null;
            KeepOnScreen();
        }

        // 放大後或拖到邊緣時拉回畫面內，下次啟動才能還原到同一個位置。
        private void KeepOnScreen()
        {
            var area = Screen.FromControl(this).WorkingArea;
            Location = new Point(Math.Max(area.Left, Math.Min(Left, area.Right - Width)),
                Math.Max(area.Top, Math.Min(Top, area.Bottom - Height)));
        }

        private void ApplyZoom(int zoom)
        {
            Zoom = slider.Value = Math.Clamp(zoom, MinZoom, MaxZoom);
            float scale = Factor;
            SuspendLayout();
            var old = Font;
            Font = new Font(old.FontFamily, BaseFont * Zoom / 100f);
            old.Dispose();
            foreach (var (item, r) in layout)
                item.Bounds = Rectangle.FromLTRB((int)(r.Left * scale), (int)(r.Top * scale), (int)(r.Right * scale), (int)(r.Bottom * scale));
            ResizeContent();
            ResumeLayout();
        }

        internal void PauseHover() => hover.Stop(); // 測試用，避免結果受實際游標位置影響
        private float Factor => DeviceDpi / 96f * Zoom / 100f;
        private void ResizeContent()
        {
            ClientSize = new Size((int)(330 * Factor), (int)((showReading ? 225 : 192) * Factor));
            fill.SetBounds(0, 0, track.Width * percent / 100, track.Height);
        }

        public void SetReading(bool live, ExpReading? sample, bool retry)
        {
            reading.Text = retry ? "讀值待確認" : sample?.ToString() ?? "等待有效讀值";
            reading.Visible = showReading = live;
            ResizeContent();
        }
        public void Place(Rectangle area) => Location = new Point(area.Right - Width - 24, area.Top + 60);
        public void UpdateData(string[] values, int percent, string state, bool low, bool live)
        {
            int[] order = [1, 0, 4, 3];
            for (int i = 0; i < 4; i++) numbers[i].Text = values[order[i]];
            this.percent = percent;
            fill.Width = track.Width * percent / 100;
            note.Text = $"{(live ? "遊戲" : "模擬")} · {state}　取樣 {percent}%";
            note.ForeColor = low ? Color.OrangeRed : Color.LightSteelBlue;
        }
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x21) { m.Result = (IntPtr)3; return; } // MA_NOACTIVATE
            base.WndProc(ref m);
        }
        protected override void Dispose(bool disposing)
        {
            if (disposing) hover.Dispose();
            base.Dispose(disposing);
        }
    }

    // TrackBar 會搶焦點且無法縮小，改用自繪滑桿，每 5% 一格。
    private sealed class ZoomSlider : Control
    {
        private int value = 100;
        public int Value { get => value; set { this.value = value; Invalidate(); } }
        public event Action<int>? Changed;
        public event Action? Released;

        public ZoomSlider()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            SetStyle(ControlStyles.Selectable, false);
            BackColor = Color.FromArgb(52, 54, 72);
            ForeColor = Color.White;
            Cursor = Cursors.Hand;
            Font = new Font("Microsoft JhengHei UI", 9f);
        }

        private float Unit => Height / 30f;
        private float TrackLeft => 14 * Unit;
        private float TrackWidth => Width - 66 * Unit;

        private void Pick(int x)
        {
            float ratio = Math.Clamp((x - TrackLeft) / TrackWidth, 0, 1);
            int next = (int)Math.Round((ExpWindow.MinZoom + ratio * (ExpWindow.MaxZoom - ExpWindow.MinZoom)) / 5) * 5;
            if (next == value) return;
            Value = next;
            Changed?.Invoke(next);
        }
        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); if (e.Button == MouseButtons.Left) Pick(e.X); }
        protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); if (e.Button == MouseButtons.Left && Capture) Pick(e.X); }
        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); if (e.Button == MouseButtons.Left) Released?.Invoke(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float y = Height / 2f, radius = 7 * Unit;
            float x = TrackLeft + TrackWidth * (value - ExpWindow.MinZoom) / (ExpWindow.MaxZoom - ExpWindow.MinZoom);
            using var rest = new Pen(Color.Gainsboro, 5 * Unit) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            using var done = new Pen(Color.DodgerBlue, 5 * Unit) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            using var thumb = new SolidBrush(Color.DodgerBlue);
            g.DrawLine(rest, TrackLeft, y, TrackLeft + TrackWidth, y);
            if (x > TrackLeft) g.DrawLine(done, TrackLeft, y, x, y);
            g.FillEllipse(thumb, x - radius, y - radius, radius * 2, radius * 2);
            TextRenderer.DrawText(g, value + "%", Font, new Rectangle((int)(Width - 46 * Unit), 0, (int)(44 * Unit), Height), ForeColor,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }
    }
}
