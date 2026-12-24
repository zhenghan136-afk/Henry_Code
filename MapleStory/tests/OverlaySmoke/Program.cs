using System.Reflection;
using MapleStory;

internal static class Program
{
    [STAThread]
    static void Main()
    {
        ApplicationConfiguration.Initialize();
        // Keep the controller unloaded so no hotkeys, input loops or user settings are used.
        using var form = new Form1();
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        object Get(string name) => typeof(Form1).GetField(name, flags)!.GetValue(form);
        void Invoke(string name) => typeof(Form1).GetMethod(name, flags)!.Invoke(form, null);
        void Verify(string name, bool expected, string tags = "")
        {
            Invoke("RefreshOverlay");
            Application.DoEvents();
            var view = (StatusOverlayForm)Get("_statusOverlay");
            bool shown = view?.Visible == true;
            Console.WriteLine($"{name} visible={shown} bounds={view?.Bounds}");
            if (shown != expected) throw new Exception(name);
            if (!shown) return;
            var rows = (OverlayRow[])typeof(StatusOverlayForm).GetField("_rows", flags)!.GetValue(view);
            if (string.Join(",", rows.Select(row => row.Tag)) != tags) throw new Exception("Wrong rows: " + name);
            if (!view.TopMost || !Screen.AllScreens.Any(s => s.WorkingArea.Contains(view.Bounds)))
                throw new Exception("Overlay is off screen or not topmost");
            using var frame = new Bitmap(view.Width, view.Height);
            view.DrawToBitmap(frame, view.ClientRectangle);
            frame.Save(Path.Combine(AppContext.BaseDirectory, name + ".png"));
        }
        foreach (string field in new[] {"showHp", "showMp"}) ((CheckBox)Get(field)).Checked = true;
        ((CheckBox)Get("chkOverlay")).Checked = false;
        var showHp = (CheckBox)Get("showHp");
        var showMp = (CheckBox)Get("showMp");
        Verify("both", true, "HP,MP");
        var overlay = (StatusOverlayForm)Get("_statusOverlay");
        var boxes = overlay.Controls.OfType<CheckBox>().ToArray();
        var hpBox = boxes.Single(c=>c.Text=="自動補血");
        var mpBox = boxes.Single(c=>c.Text=="自動補魔");
        void Toggle(CheckBox box)
        {
            if (!box.Visible || !box.Enabled) throw new Exception("Missing checkbox");
            typeof(CheckBox).GetMethod("OnClick",flags)!.Invoke(box,new object[]{EventArgs.Empty});
            Application.DoEvents();
        }
        using var dummy = new Form { Text="MapleStory test", Size=new Size(220,100) };
        dummy.Show();
        using var self = System.Diagnostics.Process.GetCurrentProcess();
        if (!(bool)typeof(Form1).GetMethod("BindTarget",flags)!.Invoke(form,
            new object[]{dummy.Handle,(uint)self.Id,self.StartTime,false})!) throw new Exception("dummy target");
        ((ComboBox)Get("hpKey")).SelectedItem="Insert";
        var mpKey=(ComboBox)Get("cmbMpPotionKey");
        mpKey.Items.Add("Page Down");
        mpKey.SelectedItem="Page Down";
        foreach(var field in new[]{"hpPoll","mpPoll"}) ((NumericUpDown)Get(field)).Value=5000;
        void CheckSupply(string name,bool blood,bool mana)
        {
            for(int i=0;i<40;i++) { Application.DoEvents(); Thread.Sleep(2); }
            Verify(name,true,"HP,MP");
            if (hpBox.Checked!=blood || mpBox.Checked!=mana ||
                ((CheckBox)Get("hpEnabled")).Checked!=blood || ((CheckBox)Get("chkMpMonitor")).Checked!=mana ||
                (Get("_hpCts")!=null)!=blood || (Get("_mpMonitorCts")!=null)!=mana)
                throw new Exception("Supply state mismatch: "+name);
        }
        CheckSupply("initial",false,false);
        Toggle(hpBox);
        CheckSupply("hpRunning",true,false);
        Toggle(mpBox);
        CheckSupply("bothRunning",true,true);
        Toggle(hpBox);
        CheckSupply("mpRunning",false,true);
        ((CheckBox)Get("hpEnabled")).Checked=true;
        CheckSupply("mainToOverlay",true,true);
        Invoke("ExecuteEmergencyStop");
        CheckSupply("stopAll",false,false);
        Invoke("ToggleOverlayLock");
        if (hpBox.Enabled || mpBox.Enabled || !overlay.ClickThrough) throw new Exception("lock");
        Invoke("ToggleOverlayLock");
        dummy.Close();
        showMp.Checked = false;
        Verify("hpOnly", true, "HP");
        var master = (CheckBox)Get("showVitals");
        master.Checked = false;
        Verify("masterOff", false);
        if (!showHp.Checked || showMp.Checked || showHp.Enabled || showMp.Enabled) throw new Exception("Row selection lost");
        master.Checked = true;
        Verify("masterOn", true, "HP");
        showHp.Checked = false;
        showMp.Checked = true;
        Verify("mpOnly", true, "MP");
        showMp.Checked = false;
        Verify("idle", false);
        if (Get("_hpCts") != null || Get("_mpMonitorCts") != null) throw new Exception("Unexpected monitor");
        showHp.Checked = true;
        Invoke("ToggleOverlayPreview");
        Verify("preview", true, "預覽,HP,MP");
        if (hpBox.Enabled || mpBox.Enabled) throw new Exception("preview");
        Invoke("ToggleOverlayPreview");
        Verify("expired", true, "HP");
        using var hp = new CancellationTokenSource();
        typeof(Form1).GetField("_hpCts", flags)!.SetValue(form, hp);
        Verify("monitor", true, "HP");
        master.Checked = false;
        Verify("hiddenMonitor", false);
        if (hp.IsCancellationRequested || Get("_hpCts")!=hp) throw new Exception("Monitor changed");
        master.Checked = true;
        ((CheckBox)Get("showHp")).Checked = false;
        Verify("disabled", false);
        ((StatusOverlayForm)Get("_statusOverlay")).Dispose();
    }
}
