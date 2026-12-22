using System.Reflection;
using System.Text.Json;
namespace MapleStory;

public partial class Form1
{
    internal void WatchRealBars()
    {
        var data=JsonSerializer.Deserialize<Preferences>(File.ReadAllText(SettingsPath))!;
        SavePair((data.Hp!,new Bar(data.MpRect,data.MpSize,data.Hue,data.Saturation)));
        RefreshWindowKeyword();
        if (!TrySelectArtale()) return;
        long start=Now;
        string dir=Path.Combine(AppContext.BaseDirectory,"readings");
        Directory.CreateDirectory(dir);
        using var log=new StreamWriter(Path.Combine(dir,"bars.csv")){AutoFlush=true};
        string last="";
        while(Now-start<120000)
        {
            Thread.Sleep(110);
            if(!IsGameWindowActive(out var hwnd)) continue;
            var bounds=GetGameClientScreenRect(hwnd);
            if(bounds.Size!=data.Hp!.Client || bounds.Size!=data.MpSize) continue;
            double? Measure(bool hp)
            {
                var b=SavedBar(hp)!;
                var area=b.Area;
                area.Offset(bounds.Location);
                if(!VisibleArea(hwnd,area)) return null;
                using var shot=CaptureStrip(area);
                return MeasureBar(shot,b);
            }
            var hp=Measure(true);
            var mp=Measure(false);
            string line=$"{hp:F1},{mp:F1}";
            if(last==line)continue;
            last=line;
            var t=Now-start;
            log.WriteLine($"{t},{line}");
            var rect=Rectangle.Union(data.Hp.Area,data.MpRect);
            rect.Offset(bounds.Location);
            rect.Y-=40;rect.Height+=40;
            if (VisibleArea(hwnd,rect) && IsGameWindowActive(out _))
            {
                using var frame=CaptureStrip(rect);
                frame.Save(Path.Combine(dir,t+".png"));
            }
        }
    }

    // Explicit live test. No Form.Load, auto-save, mode loop or global shortcuts.
    internal void TestSupply(bool hp)
    {
        var data=JsonSerializer.Deserialize<Preferences>(File.ReadAllText(SettingsPath))!;
        if(data.HpKey!="1" || data.Potion!="2" || data.Hp==null) throw new Exception("Check bindings");
        SavePair((data.Hp,new Bar(data.MpRect,data.MpSize,data.Hue,data.Saturation)));
        hpKey.SelectedItem=data.HpKey;
        cmbMpPotionKey.Items.AddRange(PotionKeyMap.Keys.ToArray());
        cmbMpPotionKey.SelectedItem=data.Potion;
        hpPercent.Value=data.Numbers["hp"];
        numMpThreshold.Value=data.Numbers["mp"];
        hpCooldown.Value=mpCooldown.Value=10000;
        RefreshWindowKeyword();
        if(!TrySelectArtale()) throw new Exception("No unique Artale");
        var bar=SavedBar(hp)!;
        var limit=hp?hpPercent:numMpThreshold;
        var control=hp?hpEnabled:chkMpMonitor;
        var status=hp?hpStatus:lblMpStatus;
        var name=hp?"HP":"MP";
        var bounds=GetGameClientScreenRect(_targetHandle);
        if(bar.Client!=bounds.Size) throw new Exception("Calibration size mismatch");
        var area=bar.Area;
        area.Offset(bounds.Location);
        var strip=new Rectangle(area.Left-5,area.Top-39,area.Width+10,area.Height+42);
        bool Ready()=>IsGameWindowActive(out var w) && GetGameClientScreenRect(w)==bounds && VisibleArea(w,strip);
        double Read(string phase)
        {
            if(!Ready()) throw new Exception("Not foreground or covered");
            using var image=CaptureStrip(area);
            using var snap=CaptureStrip(strip);
            snap.Save(Path.Combine(AppContext.BaseDirectory,name+phase+".png"));
            var reading=MeasureBar(image,bar)??throw new Exception("Invalid bar");
            Console.WriteLine($"{name} {phase}: {reading:F1}% limit={limit.Value} {status.Text}");
            return reading;
        }
        void Pump(int ms)
        {
            long end=Now+ms;
            while(Now<end) { Application.DoEvents(); Thread.Sleep(10); }
        }
        long deadline=Now+18000;
        while(!Ready() && Now<deadline) Pump(100);
        if(!Ready()) throw new Exception("No foreground");
        RefreshOverlay();
        var overlay=_statusOverlay!;
        var box=overlay.Controls.OfType<CheckBox>().Single(c=>c.Text==(hp?"自動補血":"自動補魔"));
        void Click()
        {
            if(!box.Visible || !box.Enabled) throw new Exception("Unavailable");
            typeof(CheckBox).GetMethod("OnClick",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(box,new object[]{EventArgs.Empty});
            RefreshOverlay();
        }
        try
        {
            double before=Read("Before");
            if(before<(double)limit.Value+5) throw new Exception("Existing monitor already near threshold");
            bool low=before<=(double)limit.Value+2;
            Click();
            if(!control.Checked) throw new Exception("Not enabled");
            Pump(850);
            double measured=Read("Enabled");
            if (hp && measured<99 && measured>(double)limit.Value+2)
            {
                Click();
                Pump(350);
                if(control.Checked || box.Checked || _hpCts!=null) throw new Exception("HP not stopped");
                limit.Value=100;
                Pump(11200);
                measured=Read("DisabledLow");
                if(measured<73 || measured>=99) throw new Exception("HP outside test range");
                limit.Value=Math.Min(100,(int)Math.Ceiling(measured)+5);
                Click();
                Pump(1200);
            }
            else if(!low && measured<97 && measured>0)
            {
                limit.Value=Math.Min(100,(int)Math.Ceiling(measured)+5);
                Pump(1200);
            }
            Read("After");
            Click();
            Pump(350);
            if(control.Checked || box.Checked || _hpCts!=null || _mpMonitorCts!=null)
                throw new Exception("Monitor not stopped");
            limit.Value=100;
            Pump(11200);
            Read("Off");
            Console.WriteLine("Stopped: checkbox off, monitor disposed");
        }
        finally
        {
            control.Checked=false;
            Pump(100);
            overlay.Dispose();
        }
    }
}
