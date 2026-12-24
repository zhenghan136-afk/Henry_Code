namespace MapleStory;

public partial class Form1
{
    private readonly CheckBox useGameExp = Toggle("使用遊戲讀值", true);
    private readonly CheckBox attackOnly = Toggle("僅 Set 1 攻擊時", true);
    private readonly Label expHint = new();
    private Rectangle expArea;
    private Size expClient;
    private Point? expPosition;
    private int expZoom = 100;
    private ExpReading? previousExp;
    private long nextSample, lastSample, expTimeRemainder;
    private ExpReading? pendingBaseline;
    private IntPtr sampleWindow;
    private const int ExpGapLimitMs = 60000;
    // 低經驗提醒容許短暫讀不到 10 秒。有效讀值本來就相隔 1 秒，所以以 11 秒計。
    private const int ExpAlertGapMs = 11000;
    private long _attackBusyAt = -ExpAlertGapMs;
    private int sampleGeneration;
    private bool readingExp, retryExp;
    private string expReason = "";

    private string LiveStatus()
    {
        if (expReason.Length != 0) return expReason;
        if (previousExp is ExpReading value) return value.ToString();
        if (expClock.IsRunning) return "請切回遊戲視窗";
        if (!IsGameProcess(_targetHandle)) return "按開始自動尋找 Artale，多開時請按「選取視窗」";
        return $"已選取 PID {_targetPid} · " + (expArea.IsEmpty ? "自動定位 Artale" : "已儲存框選位置");
    }

    private void ResetExperience()
    {
        expClock.Reset();
        exp = new();
        InterruptExp("");
        RenderExperience();
    }

    private void InterruptExp(string reason, bool keepAlert = false)
    {
        sampleGeneration++;
        previousExp = null;
        pendingBaseline = null;
        expTimeRemainder = 0;
        retryExp = false;
        if (!keepAlert) exp.RestartAlert();
        nextSample = 0;
        expReason = reason;
    }

    private async Task SelectExp()
    {
        if (!TargetReady()) { expStatus.Text = "請還原遊戲或按「選取視窗」"; return; }
        PauseExperience();
        expWindow?.Hide();
        try
        {
            var result = await SelectSnapshot("框選經驗數字與百分比");
            if (result == null) return;
            var (image, area, client) = result.Value;
            using (image)
            {
                var sample = ExpReader.Read(image);
                if (sample == null)
                {
                    expReason = "無法辨識，請只框選例如 119765647[42.87%]，上下各留少許空白";
                    return;
                }
                expArea = area;
                expClient = client;
                ResetExperience();
                expReason = $"框選成功 · {sample}，請確認數字後按開始統計";
                ScheduleSave();
            }
        }
        catch (Exception ex) { expReason = ex.Message; }
        finally { if (!_closing) RenderExperience(); }
    }

    private void WaitForExp(string reason, bool temporary = true)
    {
        if (previousExp == null && expReason == reason) return;
        // Do not read pixels in the background. Keep the last verified number
        // separately so the floating window never shows a stale current value.
        var saved = temporary ? previousExp ?? pendingBaseline : null;
        long remainder = expTimeRemainder;
        InterruptExp(reason, keepAlert: saved != null);
        pendingBaseline = saved;
        if (saved != null) expTimeRemainder = remainder;
        nextSample = Now + 1000;
        RenderExperience();
    }

    // The displayed percentage is rounded or truncated to 0.01 percentage points.
    // Both samples must admit the same level total within one display unit.
    internal static bool ExpDelta(ExpReading old, ExpReading current, out int gain)
    {
        gain = 0;
        long delta = current.Value-old.Value;
        if (delta < 0 || delta > int.MaxValue || current.Hundredths < old.Hundredths) return false;
        if (delta == 0) return old.Hundredths == current.Hundredths;
        if (Math.Abs((decimal)current.Value*old.Hundredths - (decimal)old.Value*current.Hundredths)
            > current.Value + old.Value) return false;
        gain = (int)delta;
        return true;
    }

    // Set 1 仍在攻擊流程中：按著 A、剛放開，或正在自動補放技能、定時移動。
    private bool AttackFlow(long now, long gap)
    {
        if (currentTemplate != 1 || _cts == null || Manual || _paused) return false;
        if (_attackDown || YieldingAttack || _autoMove != null || now < _skillUntil) _attackBusyAt = now;
        long grace = Math.Max(1200, (int)numSet1Interval.Value + 300);
        // 讀值中斷期間（例如短暫失焦）A 也會放開，把這段間隔一併扣除。
        return now - Math.Max(_attackBusyAt, _attackReleasedAt) <= grace + gap;
    }

    // 每 200 ms 檢查一次，避免一秒一次的取樣漏掉短暫的手動接管或停止。
    private void WatchExpAlert()
    {
        bool wasLow = exp.Low;
        bool stopped = attackOnly.Checked && (currentTemplate != 1 || _cts == null || Manual || _paused);
        bool lost = (previousExp ?? pendingBaseline) != null && Now - lastSample > ExpAlertGapMs;
        if (!stopped && !lost) return;
        exp.RestartAlert();
        if (wasLow) RenderExperience();
    }

    private void AcceptExp(ExpReading? reading, long now)
    {
        int gain = 0;
        var baseline = previousExp ?? pendingBaseline;
        long elapsed = now - lastSample;
        bool continuous = baseline.HasValue && sampleWindow == _targetHandle &&
            elapsed >= 0 && elapsed <= ExpGapLimitMs;
        if (reading is not ExpReading current ||
            (continuous && !ExpDelta(baseline!.Value,current,out gain)))
        {
            if (continuous && !retryExp)
            {
                // Do not replace a good baseline with one inconsistent frame.
                retryExp = true;
                expReason = "讀值待確認，保留上一筆 EXP";
                RenderExperience();
                return;
            }
            WaitForExp(reading == null ? "讀不到 EXP，請確認介面可見或按「框選 EXP」" :
                "經驗回落或比例異常，重新取樣，不計此次變化", temporary: reading == null);
            return;
        }
        if (continuous)
        {
            bool watching = !attackOnly.Checked ||
                AttackFlow(now, elapsed <= ExpAlertGapMs ? Math.Max(0, elapsed - 1000) : 0);
            // Keep the rolling windows on elapsed time, including short gaps.
            // A gain is credited once, at its first verified observation.
            long duration = elapsed + expTimeRemainder;
            int seconds = Math.Max(1, (int)((duration+500)/1000));
            expTimeRemainder = Math.Clamp(duration-seconds*1000L, -500, 499);
            // 放在最後一筆之前補足時間。低於門檻的狀態不變，避免每次漏讀後重複響鈴。
            exp.Skip(seconds-1);
            if (elapsed > ExpAlertGapMs) exp.RestartAlert();
            if (exp.Add(gain,(int)expPeriod.Value,(int)expMinimum.Value,expNotify.Checked && watching) && sound.Checked)
                PlayWarning();
            if (!watching) exp.RestartAlert();
        }
        else { exp.RestartAlert(); expTimeRemainder=0; }
        sampleWindow = _targetHandle;
        pendingBaseline=null;
        retryExp=false;
        lastSample=now;
        previousExp=current;
        expReason="";
        RenderExperience();
    }

    private async void SampleGameExp()
    {
        if (_closing) return;
        if (_selecting || !IsGameWindowActive(out var hwnd))
        { WaitForExp("等待遊戲回到前景，已暫停取樣"); return; }
        if (readingExp) return;
        long now = Now;
        if (now<nextSample) return;
        nextSample = nextSample > 0 && now-nextSample < 300 ? nextSample+1000 : now+1000;
        int generation=sampleGeneration;
        readingExp=true;
        try
        {
            var bounds = GetGameClientScreenRect(hwnd);
            var area = ExpReader.AreaFor(bounds.Size, expArea, expClient);
            if (area.Width is < 32 or > 1200 ||
                area.Height is < 9 or > 160 || !new Rectangle(Point.Empty,bounds.Size).Contains(area))
            { WaitForExp("視窗大小已變更，請重新框選 EXP 或使用自動定位"); return; }
            area.Offset(bounds.Location);
            if (!VisibleArea(hwnd,area)) { WaitForExp("EXP 被遮蔽，請移開遮擋視窗"); return; }
            using var image = CaptureStrip(area);
            var reading = await Task.Run(()=>ExpReader.Read(image));
            if (_closing || generation!=sampleGeneration) return;
            if (_selecting || !IsGameWindowActive(out var active) || active!=hwnd ||
                bounds!=GetGameClientScreenRect(hwnd) || !VisibleArea(hwnd,area))
            { WaitForExp("等待遊戲畫面穩定"); return; }
            AcceptExp(reading,now);
        }
        catch (Exception ex)
        {
            if (!_closing && generation==sampleGeneration) WaitForExp("取樣中斷：" + ex.Message);
        }
        finally { readingExp=false; }
    }
}
