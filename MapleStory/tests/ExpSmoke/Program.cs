using MapleStory;
using System.Reflection;

internal static class ExpSmoke
{
    [STAThread]
    static void Main(string[] args)
    {
        if (args.Contains("--watch-bars"))
        {
            ApplicationConfiguration.Initialize();
            using var reader=new Form1();
            reader.WatchRealBars();
            return;
        }
        if (args.Length==2 && args[0]=="--supply-live" && args[1] is "HP" or "MP")
        {
            ApplicationConfiguration.Initialize();
            using var supply=new Form1();
            supply.TestSupply(args[1]=="HP");
            return;
        }
        if (args.Length==2 && args[0]=="--replay")
        {
            ApplicationConfiguration.Initialize();
            Form1.ReplayAudit(args[1]);
            return;
        }
        if (args.Contains("--inspect"))
        {
            ApplicationConfiguration.Initialize();
            Form1.InspectDigits();
            return;
        }
        if (args.Contains("--verify"))
        {
            ApplicationConfiguration.Initialize();
            Form1.VerifyActiveExp();
            return;
        }
        if (args.Contains("--auto"))
        {
            ApplicationConfiguration.Initialize();
            using var formAuto=new Form1();
            if (!(bool)typeof(Form1).GetMethod("TrySelectArtale",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(formAuto,null)!)
                throw new Exception("No unique target");
            Console.WriteLine("PASS unique Artale detected without sending input");
            return;
        }
        if (args.Contains("--ten"))
        {
            ApplicationConfiguration.Initialize();
            Form1.AuditExp();
            return;
        }
        if (args.Contains("--read"))
        {
            ApplicationConfiguration.Initialize();
            Form1.ProbeExp();
            return;
        }
        if (args.Length==4 && args[0]=="--fullscreen")
        {
            using var sample = new Bitmap(args[1]);
            var previous = new Size(2561,1441);
            foreach (var size in new[] {sample.Size, new Size(2560,1600), previous})
            {
                var area = ExpReader.AreaFor(size, Rectangle.Empty, default);
                // Preserve the original RGB values, including clipboard PNGs with zero alpha.
                var source = area;
                source.Offset(0, sample.Height-size.Height);
                using var crop = sample.Clone(source, sample.PixelFormat);
                var reading = ExpReader.Read(crop);
                Console.WriteLine($"{size} {area} {reading}");
                if (reading!=new ExpReading(long.Parse(args[2]),int.Parse(args[3]))) throw new Exception("EXP mismatch");
                var manual = new Rectangle(1445,1348,260,34);
                if (ExpReader.AreaFor(size,manual,previous)!=(size==previous ? manual : area))
                    throw new Exception("Calibration fallback failed");
            }
            return;
        }
        if (args.Length==1 && !args.Contains("--with-game"))
        {
            using var sample = new Bitmap(args[0]);
            Console.WriteLine(ExpReader.Read(sample)?.ToString() ?? "no read");
            return;
        }
        var minute = new ExpSession();
        for (int i=0; i<59; i++) minute.Add(i==58 ? 120710 : 0,120,1,false);
        if (minute.Estimate(60,60)!=122756 || minute.Estimate(600,600)!=1227559)
            throw new Exception("59 s estimate");
        var sampleOld = new ExpReading(119765647,4287);
        if (!Form1.ExpDelta(sampleOld,new(119766647,4287),out int increase) || increase!=1000 ||
            Form1.ExpDelta(sampleOld,new(500,1),out _) || Form1.ExpDelta(sampleOld,new(919765647,4287),out _))
            throw new Exception("delta sanity");
        var session = new ExpSession();
        for (int i=1; i<=180; i++)
        {
            bool warned = session.Add(i<=120 ? 100 : 0,60,1,true);
            if (warned != (i==180)) throw new Exception("alarm");
        }
        if (session.Estimate(60,60)!=0 || session.Gain(600)!=12000 ||
            session.Estimate(600,600)!=40000 || session.Estimate(600,3600)!=240000) throw new Exception("rates");
        if (session.Add(0,60,1,true) || session.Add(1,60,1,true) || session.Low) throw new Exception("threshold");
        for (int i=0; i<90000; i++) session.Add(100,60,1,true);
        if (session.Gain(600)!=60000 || session.Gain(86400)!=8640000) throw new Exception("window");
        ApplicationConfiguration.Initialize();
        using var form = new Form1();
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        T Get<T>(string name) => (T)typeof(Form1).GetField(name,flags)!.GetValue(form)!;
        void Invoke(string name) => typeof(Form1).GetMethod(name,flags)!.Invoke(form,null);
        void Sample(long value, int pct, long time) =>
            typeof(Form1).GetMethod("AcceptExp",flags)!.Invoke(form,new object[]{new ExpReading(value,pct),time});
        Sample(120156157,4301,1000);
        Sample(120169617,4501,2000);
        Sample(120169617,4301,3000);
        if (Get<ExpSession>("exp").Total!=13460 || Get<ExpSession>("exp").Seconds!=2)
            throw new Exception("single bad percentage");
        Invoke("ResetExperience");
        Sample(120169617,4301,1000);
        void Lost() => typeof(Form1).GetMethod("WaitForExp",flags)!.Invoke(form,new object[]{"lost",true});
        Lost();
        Sample(120176347,4302,6000);
        if (Get<ExpSession>("exp").Total!=6730 || Get<ExpSession>("exp").Seconds!=5)
            throw new Exception("short gap");
        Lost();
        Sample(120183077,4302,67000);
        Invoke("PauseExperience");
        Sample(120189807,4302,68000);
        if (Get<ExpSession>("exp").Total!=6730) throw new Exception("long gap or pause");
        Invoke("ResetExperience");
        var tabs = form.Controls.OfType<TabControl>().Single();
        var page = tabs.TabPages.Cast<TabPage>().Single(p => p.Text=="經驗統計");
        tabs.SelectedIndex = 0;
        using var host = new Form { AutoScaleMode=AutoScaleMode.None, ClientSize=tabs.Size, Font=form.Font };
        host.Controls.Add(tabs);
        tabs.Location = Point.Empty;
        host.Show();
        Application.DoEvents();
        using (var shot=new Bitmap(tabs.Width,tabs.Height))
        {
            tabs.DrawToBitmap(shot,tabs.ClientRectangle);
            shot.Save(Path.Combine(AppContext.BaseDirectory,"home.png"));
        }
        var home = tabs.TabPages[0];
        var hp = home.Controls.OfType<CheckBox>().Single(c=>c.Text=="顯示 HP 浮窗");
        var mp = home.Controls.OfType<CheckBox>().Single(c=>c.Text=="顯示 MP 浮窗");
        var click = typeof(CheckBox).GetMethod("OnClick",BindingFlags.Instance|BindingFlags.NonPublic)!;
        Get<CheckBox>("showVitals").Checked=false;
        click.Invoke(hp,new object[]{EventArgs.Empty});
        if (!Get<CheckBox>("showHp").Checked || Get<CheckBox>("showMp").Checked || mp.Checked ||
            !Get<CheckBox>("showVitals").Checked || Get<CheckBox>("hpEnabled").Checked) throw new Exception("HP shortcut");
        click.Invoke(mp,new object[]{EventArgs.Empty});
        if (!Get<CheckBox>("showMp").Checked || !hp.Checked || Get<CheckBox>("chkMpMonitor").Checked) throw new Exception("MP shortcut");
        Get<CheckBox>("showVitals").Checked=false;
        tabs.SelectedTab = page;
        Application.DoEvents();
        using (var shot=new Bitmap(tabs.Width,tabs.Height))
        {
            tabs.DrawToBitmap(shot,tabs.ClientRectangle);
            shot.Save(Path.Combine(AppContext.BaseDirectory,"gamePage.png"));
        }
        if (args.Contains("--with-game"))
        {
            Invoke("RefreshWindowKeyword");
            if (!(bool)typeof(Form1).GetMethod("TrySelectArtale",flags)!.Invoke(form,null)!)
                throw new Exception("Game not available");
            Sample(120468137,4312,1000);
            Sample(120481597,4313,2000);
            if (Get<ExpSession>("exp").Total != 13460) throw new Exception("setup delta");
            Get<CheckBox>("expFloat").Checked=true;
            var gameMini=Get<Form>("expWindow");
            gameMini.Controls.OfType<Button>().Single(b=>b.Text=="重新計算").PerformClick();
            if (Get<ExpSession>("exp").Total!=0 || !Get<System.Diagnostics.Stopwatch>("expClock").IsRunning)
                throw new Exception("game restart");
            Sample(121240438,4340,3000);
            if (Get<ExpSession>("exp").Total!=0) throw new Exception("stale game baseline");
            Sample(121247500,4340,4000);
            if (Get<ExpSession>("exp").Total!=7062) throw new Exception("game restart delta");
            using (var shot = new Bitmap(gameMini.Width,gameMini.Height))
            {
                gameMini.DrawToBitmap(shot,gameMini.ClientRectangle);
                shot.Save(Path.Combine(AppContext.BaseDirectory,"gameMini.png"));
            }
            Console.WriteLine("PASS game-mode restart 13460 -> 0 -> 7062 using recorded samples");
        }
        Get<CheckBox>("useGameExp").Checked=false;
        Get<CheckBox>("expFloat").Checked=true;
        var mini=Get<Form>("expWindow");
        var start=Get<Button>("expStart");
        start.PerformClick();
        Thread.Sleep(1100);
        Invoke("TickExperience");
        if(Get<ExpSession>("exp").Total!=2500) throw new Exception("timer");
        start.PerformClick();
        for (int i=1;i<192;i++) Get<ExpSession>("exp").Add(2500,120,1,false);
        start.PerformClick();
        Application.DoEvents();
        foreach(var (control,name) in new (Control,string)[]{(tabs,"exp"),(mini,"mini")})
        {
            if (!control.Visible) throw new Exception(name);
            using var bmp=new Bitmap(control.Width,control.Height);
            control.DrawToBitmap(bmp,control.ClientRectangle);
            bmp.Save(Path.Combine(AppContext.BaseDirectory,name+".png"));
        }
        var restart=mini.Controls.OfType<Button>().Single(b=>b.Text=="重新計算");
        int Hit(Point point)
        {
            var screen=mini.PointToScreen(point);
            var message=Message.Create(mini.Handle,0x84,IntPtr.Zero,(IntPtr)((screen.Y<<16)|(screen.X&65535)));
            object[] argsHit={message};
            mini.GetType().GetMethod("WndProc",flags)!.Invoke(mini,argsHit);
            return (int)((Message)argsHit[0]).Result;
        }
        // 整個浮窗都由程式接收滑鼠（1 = HTCLIENT），拖曳行為由 Review07 的 CheckExpWindow 驗證。
        if (Hit(new Point(restart.Left+5,restart.Top+5))!=1 || Hit(new Point(30,30))!=1)
            throw new Exception("floating button or drag area");
        restart.PerformClick();
        if (Get<ExpSession>("exp").Total!=0 || !Get<System.Diagnostics.Stopwatch>("expClock").IsRunning) throw new Exception("restart");
        Thread.Sleep(1100);
        Invoke("TickExperience");
        if(Get<ExpSession>("exp").Total != 2500 || Get<ExpSession>("exp").Seconds != 1)
            throw new Exception("restart inherited previous samples");
        page.Controls.OfType<Button>().Single(b=>b.Text=="重置").PerformClick();
        if (Get<System.Diagnostics.Stopwatch>("expClock").IsRunning) throw new Exception("reset still running");
        if(Get<ExpSession>("exp").Total!=0) throw new Exception("reset");
        Get<CheckBox>("expFloat").Checked=false;
        if(mini.Visible) throw new Exception("hide");
        mini.Dispose();
        Console.WriteLine("PASS: statistics, alarm, rolling windows, timer, pause, restart with fresh sample, reset/stopped, HP and MP shortcuts, main tab and mini window");
    }
}
