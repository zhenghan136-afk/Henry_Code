namespace MapleStory;

public partial class Form1
{
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool PrintWindow(IntPtr window, IntPtr dc, uint flags);

    // 直接呼叫滑鼠事件，不移動實際游標，也不送出輸入。
    private static void Mouse(Control target, string handler, Point at) =>
        typeof(Control).GetMethod(handler, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .Invoke(target, new object[] { new MouseEventArgs(MouseButtons.Left, 1, at.X, at.Y, 0) });

    internal static void CheckExpWindow()
    {
        using var form = new Form1();
        form._loading = true;
        form._saveTimer.Stop();
        form.expFloat.Checked = true;
        var view = form.expWindow!;
        var area = Screen.FromControl(view).WorkingArea;
        var normal = view.Size;
        Check(view.Zoom == 100 && area.Contains(view.Bounds), "經驗浮窗預設 100% 且在畫面內");

        var title = view.Controls.OfType<Label>().First(l => l.Text == "統計時間");
        var before = view.Location;
        void Drag(Control from, int dx, int dy)
        {
            Mouse(from, "OnMouseDown", new Point(5, 5));
            Mouse(from, "OnMouseMove", new Point(5 + dx, 5 + dy));
            Mouse(from, "OnMouseUp", new Point(5, 5));
        }
        Drag(title, -120, 80);
        Check(view.Location == new Point(before.X - 120, before.Y + 80), "按住文字可拖曳");
        Check(form.expPosition == view.Location, "拖曳後記住位置");
        Drag(view, 9000, 9000);
        Check(area.Contains(view.Bounds) && view.Right == area.Right && view.Bottom == area.Bottom, "拖出畫面會拉回");
        var parked = view.Location;
        var button = view.Controls.OfType<Button>().Single();
        Drag(button, -50, -50);
        Check(view.Location == parked, "按鈕不會觸發拖曳");

        view.PauseHover();
        var slider = view.Controls.OfType<ZoomSlider>().Single();
        slider.Visible = true;
        var fixedBounds = slider.Bounds;
        Check(view.Controls.GetChildIndex(slider) == 0, "滑桿顯示在最上層");
        void Shot(string name)
        {
            view.UpdateData(["47,793", "00:05:17", "253,000", "608,955", "1,152,596", "6,915,576"], 52, "進行中", false, true);
            view.SetReading(true, new ExpReading(119765647, 4287), false);
            // DrawToBitmap 會把下層控制項畫在上面，改取系統合成後的視窗畫面。
            Application.DoEvents();
            view.Refresh();
            Thread.Sleep(60);
            using var image = new Bitmap(view.Width, view.Height);
            using (var g = Graphics.FromImage(image))
            {
                IntPtr dc = g.GetHdc();
                PrintWindow(view.Handle, dc, 2);
                g.ReleaseHdc(dc);
            }
            image.Save(Path.Combine(AppContext.BaseDirectory, name + ".png"));
        }
        foreach (bool shown in new[] { true, false }) { slider.Visible = shown; Shot($"exp-100-{(shown ? "hover" : "normal")}"); }
        slider.Visible = true;
        slider.Capture = true;
        Mouse(slider, "OnMouseDown", new Point(slider.Width, 10));
        Check(view.Zoom == 200 && Math.Abs(view.Width - normal.Width * 2) <= 2, "滑桿拉到底為 200%");
        Check(slider.Bounds == fixedBounds, "縮放時滑桿不移動");
        Mouse(slider, "OnMouseUp", new Point(slider.Width, 10));
        Check(area.Contains(view.Bounds), "放大後仍在畫面內");
        Shot("exp-200");
        slider.Capture = true;
        Mouse(slider, "OnMouseDown", new Point(0, 10));
        Mouse(slider, "OnMouseUp", new Point(0, 10));
        Check(view.Zoom == 60 && slider.Right <= view.ClientSize.Width, "滑桿拉到最左為 60%");
        Shot("exp-60");
        for (int i = 0; i < 20; i++) Mouse(slider, "OnMouseDown", new Point(i % 2 == 0 ? slider.Width : 0, 10));
        Mouse(slider, "OnMouseDown", new Point(0, 10));
        var bounds = view.Controls.Cast<Control>().Select(c => c.Bounds).ToArray();
        using (var fresh = new ExpWindow((_, _) => { }, 60))
            Check(bounds.SequenceEqual(fresh.Controls.Cast<Control>().Select(c => c.Bounds)), "反覆縮放不累積誤差");

        var saved = form.CaptureProfile();
        Check(saved.ExpZoom == 60 && saved.ExpPosition == view.Location, "大小與位置會存入角色設定");
        string json = System.Text.Json.JsonSerializer.Serialize(saved);
        Check(ParseSettings(json).ExpZoom == 60, "存檔後可讀回大小");
        Check(ParseSettings(json.Replace("\"ExpZoom\":60", "\"Unused\":0")).ExpZoom == 100, "舊設定檔沒有大小時為 100%");
        view.Dispose();
    }
}
