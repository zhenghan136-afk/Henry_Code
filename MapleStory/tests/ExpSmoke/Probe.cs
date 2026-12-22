namespace MapleStory;

public partial class Form1
{
    internal static void ReplayAudit(string path)
    {
        using var f=new Form1();
        long? first=null, last=null;
        int rows=0, valid=0, breaks=0;
        bool gap=false;
        long previous=0;
        foreach(var line in File.ReadLines(path).Skip(1))
        {
            var col=line.Split(',');
            rows++;
            if (col[2]=="")
            {
                if (!gap) breaks++;
                gap=true;
                f.WaitForExp("lost");
                continue;
            }
            long ms=long.Parse(col[0]);
            var r=new ExpReading(long.Parse(col[2]),int.Parse(col[3]));
            if (gap) Console.WriteLine($"resume {ms/1000}s gap={ms-previous}ms gain={r.Value-last}");
            previous=ms;
            gap=false;
            first??=r.Value;
            last=r.Value;
            valid++;
            f.AcceptExp(r,ms);
        }
        Console.WriteLine($"rows={rows} valid={valid} gaps={breaks} first={first} last={last} delta={last-first} counted={f.exp.Total} seconds={f.exp.Seconds} last600={f.exp.Gain(600)}");
        if (first==null || f.exp.Total!=last-first) throw new Exception("End-to-end delta mismatch");
    }

    internal static void InspectDigits()
    {
        using var f = new Form1();
        f.RefreshWindowKeyword();
        if (!f.TrySelectArtale()) return;
        var start = System.Diagnostics.Stopwatch.StartNew();
        int count = 0;
        long lastSaved = -10000;
        while (start.ElapsedMilliseconds < 300000 && count < 24)
        {
            Thread.Sleep(1000);
            if (!f.IsGameWindowActive(out var hwnd)) continue;
            var bounds=GetGameClientScreenRect(hwnd);
            var area=ExpReader.DefaultArea(bounds.Size);
            area.Offset(bounds.Location);
            if (!VisibleArea(hwnd,area)) continue;
            using var shot=CaptureStrip(area);
            if (ExpReader.Read(shot) == null && start.ElapsedMilliseconds-lastSaved>5000)
            {
                shot.Save(Path.Combine(AppContext.BaseDirectory,$"miss{count++}.png"));
                lastSaved=start.ElapsedMilliseconds;
            }
        }
    }

    internal static void VerifyActiveExp()
    {
        using var f = new Form1();
        f.RefreshWindowKeyword();
        if (!f.TrySelectArtale()) throw new Exception("No unique Artale window");
        f.expClock.Start();
        long? first=null;
        long? last=null;
        long next=0;
        using var log = new StreamWriter(Path.Combine(AppContext.BaseDirectory,"verification.csv")) { AutoFlush=true };
        log.WriteLine("ms,seconds,exp,total,reason");
        while (f.expClock.ElapsedMilliseconds<180000)
        {
            Application.DoEvents();
            var ms=f.expClock.ElapsedMilliseconds;
            if (ms>=next)
            {
                next=ms+200;
                f.TickExperience();
                if (f.previousExp is ExpReading r && !f.retryExp)
                {
                    first??=r.Value;
                    last=r.Value;
                }
                log.WriteLine($"{ms},{f.exp.Seconds},{f.previousExp?.Value},{f.exp.Total},{f.expReason}");
            }
            Thread.Sleep(10);
        }
        Console.WriteLine($"first={first} last={last} delta={last-first} counted={f.exp.Total} seconds={f.exp.Seconds}");
        if(first==null || last-first!=f.exp.Total) throw new Exception("Live verification mismatch");
    }

    internal static void AuditExp()
    {
        using var process = System.Diagnostics.Process.GetProcessesByName("msw").Single(p=>p.MainWindowTitle.Contains("Artale"));
        using var f = new Form1();
        var hwnd = process.MainWindowHandle;
        f._targetHandle = hwnd;
        f._targetPid = (uint)process.Id;
        f._targetProcess = OpenProcess(0x100000,false,f._targetPid);
        var dir=Path.Combine(AppContext.BaseDirectory,DateTime.Now.ToString("yyyyMMdd-HHmmss"));
        Directory.CreateDirectory(dir);
        Console.WriteLine(dir);
        using var log = new StreamWriter(Path.Combine(dir,"samples.csv")) { AutoFlush=true };
        log.WriteLine("ms,seconds,exp,hundredths,total,rolling600,reason");
        f.expClock.Start();
        long due=0;
        long? start=null, last=null;
        int count=0, invalid=0;
        while (due<=1200000 && !process.HasExited)
        {
            Application.DoEvents();
            if (f.expClock.ElapsedMilliseconds < due) { Thread.Sleep(10); continue; }
            f.nextSample=0;
            f.TickExperience();
            while (f.readingExp) { Application.DoEvents(); Thread.Sleep(5); }
            var r=f.retryExp ? null : f.previousExp;
            if (r==null) invalid++;
            else
            {
                start??=r.Value.Value;
                last=r.Value.Value;
                if (count==0 || f.exp.Seconds>=600)
                {
                    var bounds=GetGameClientScreenRect(hwnd);
                    var area=ExpReader.DefaultArea(bounds.Size);
                    area.Offset(bounds.Location);
                    if (f.IsGameWindowActive(out _) && VisibleArea(hwnd,area))
                    {
                        using var shot=CaptureStrip(area);
                        shot.Save(Path.Combine(dir,count==0?"first.png":"last.png"));
                    }
                }
                count++;
            }
            log.WriteLine($"{f.expClock.ElapsedMilliseconds},{f.exp.Seconds},{r?.Value},{r?.Hundredths},{f.exp.Total},{f.exp.Gain(600)},{f.expReason}");
            if(due%60000==0) Console.WriteLine($"t={due/1000} valid={count} invalid={invalid} first={start} last={last} delta={last-start} counted={f.exp.Total} active={f.exp.Seconds}");
            if(f.exp.Seconds>=600 && r!=null) break;
            due+=1000;
        }
        Console.WriteLine($"FINAL wall={due} first={start} last={last} counted={f.exp.Total} seconds={f.exp.Seconds} valid={count} invalid={invalid}");
    }

    internal static void ProbeExp()
    {
        var process = System.Diagnostics.Process.GetProcessesByName("msw").Single(p=>p.MainWindowTitle.Contains("Artale"));
        var hwnd = process.MainWindowHandle;
        var bounds = GetGameClientScreenRect(hwnd);
        var area = ExpReader.DefaultArea(bounds.Size);
        area.Offset(bounds.Location);
        Console.WriteLine($"{bounds.Size} crop {area.Size}");
        if (!VisibleArea(hwnd,area)) throw new Exception("Game EXP is covered");
        using var bitmap = CaptureStrip(area);
        var actual=ExpReader.Read(bitmap) ?? throw new Exception("No digits");
        Console.WriteLine(actual);
        using var f = new Form1();
        f._targetHandle=hwnd;
        f._targetPid=(uint)process.Id;
        f._targetProcess=OpenProcess(0x100000,false,f._targetPid);
        f.expClock.Start();
        f.expFloat.Checked=true;
        while (f.expClock.ElapsedMilliseconds<15000 && f.exp.Seconds<5)
        {
            f.TickExperience();
            Application.DoEvents();
            Thread.Sleep(20);
        }
        Console.WriteLine($"live: {f.expStatus.Text}, seconds={f.exp.Seconds}, total={f.exp.Total}");
        if (f.exp.Seconds<3 || f.previousExp!=actual || f.exp.Total!=0) throw new Exception("Live sampling failed");
        var mini=f.expWindow!;
        using var frame = new Bitmap(mini.Width,mini.Height);
        mini.DrawToBitmap(frame,mini.ClientRectangle);
        frame.Save(Path.Combine(AppContext.BaseDirectory,"live.png"));
        var elapsed=f.exp.Seconds;
        f._targetHandle=IntPtr.Zero;
        f.TickExperience();
        if (f.previousExp!=null || f.exp.Seconds!=elapsed) throw new Exception("Interrupted sample");
        f._targetHandle=hwnd;
        f.nextSample=0;
        for (int i=0;i<200 && f.previousExp==null;i++) { f.TickExperience(); Application.DoEvents(); Thread.Sleep(10); }
        if (f.previousExp!=actual || f.exp.Seconds!=elapsed) throw new Exception("Rebaseline failed");
        f.PauseExperience();
        mini.Dispose();
        Console.WriteLine("PASS live, interruption, resume");
    }
}
