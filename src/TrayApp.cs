using PhotoTransfer.Media;

namespace PhotoTransfer;

/// <summary>E1: 트레이에 상주하다가 폰이 꽂히면 창을 띄운다.</summary>
public sealed class TrayApp : ApplicationContext
{
    readonly MainForm form;
    readonly NotifyIcon tray;
    readonly DeviceWatcher watcher;
    readonly System.Windows.Forms.Timer updateTimer;

    public TrayApp(Options opt, EventWaitHandle? showEvent)
    {
        var store = SettingsStore.Load(opt.SettingsPath);
        var updater = new Updater(opt);
        form = new MainForm(opt, store, updater);
        updater.Swapping = on => tray!.Visible = !on;
        form.DeviceArrived += () =>
        {
            form.ShowApp();
            if (opt.ShotPath == null)
                tray!.ShowBalloonTip(3000, "사진 옮기기", "폰이 연결되었어요.", ToolTipIcon.Info);
        };
        form.FormClosed += (_, _) => ExitThread();
        _ = form.Handle;                                   // 숨긴 채로 창 핸들을 만들어 둔다

        var menu = new ContextMenuStrip { Font = new Font("Malgun Gothic", 11f) };
        menu.Items.Add("사진 옮기기 열기", null, (_, _) => form.ShowApp());
        var autoRun = new ToolStripMenuItem("Windows 시작할 때 자동 실행") { Checked = AutoRun.IsOn() };
        autoRun.Click += (_, _) => AutoRun.Set(!AutoRun.IsOn());
        menu.Opening += (_, _) => autoRun.Checked = AutoRun.IsOn();     // 설정 창(E16)에서 바꾼 것도 맞게 보이도록
        menu.Items.Add(autoRun);
        menu.Items.Add("기록 폴더 열기", null, (_, _) =>
            System.Diagnostics.Process.Start("explorer.exe", $"\"{Log.Dir}\""));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("끝내기", null, (_, _) => Quit());

        tray = new NotifyIcon
        {
            Icon = AppIcon.Create(), Text = "사진 옮기기", Visible = opt.ShotPath == null, ContextMenuStrip = menu,
        };
        tray.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) form.ShowApp(); };

        watcher = opt.Fake != null ? new FakeWatcher(opt.Fake, opt.FakeDelay) : new MtpWatcher();
        watcher.Changed += src => form.BeginInvoke(() => form.OnDevice(src));

        if (showEvent != null)
            new Thread(() => { while (showEvent.WaitOne()) form.BeginInvoke(form.ShowApp); }) { IsBackground = true }.Start();

        if (opt.Show || opt.ShotPath != null || opt.AfterUpdate != null) form.ShowApp();
        watcher.Start();

        // E17: 켠 뒤 잠시 있다가, 그다음은 하루에 한 번 새 버전을 확인한다
        updateTimer = new System.Windows.Forms.Timer { Interval = 5_000, Enabled = true };
        updateTimer.Tick += async (_, _) => { updateTimer.Interval = 3_600_000; await updater.CheckIfDue(); };
        if (opt.Fake == null && opt.ShotPath == null && opt.AfterUpdate == null) AskAutoRun(store);
    }

    void Quit()
    {
        tray.Visible = false;
        watcher.Dispose();
        form.ExitApp();
    }

    protected override void ExitThreadCore()
    {
        tray.Visible = false;
        tray.Dispose();
        watcher.Dispose();
        base.ExitThreadCore();
    }

    /// <summary>E15: 자동 실행이 꺼져 있으면 켤지 물어본다. 창이 떠 있어도 폰 연결은 그대로 된다.</summary>
    void AskAutoRun(SettingsStore store)
    {
        if (!AutoRun.ShouldAsk(store.AutoRunDontAsk, AutoRun.IsOn(), Environment.ProcessPath, Path.GetTempPath())) return;
        new AutoRunPrompt((yes, dontAsk) =>
        {
            if (yes == true) AutoRun.Set(true);
            if (dontAsk) { store.AutoRunDontAsk = true; store.Save(); }
            Log.Write($"자동 실행 물음: {(yes switch { true => "예", false => "아니요", _ => "닫음" })}{(dontAsk ? ", 다시 묻지 않음" : "")}");
        }).Show();
    }
}

/// <summary>트레이·창 아이콘: 파란 바탕에 흰 사진기.</summary>
static class AppIcon
{
    public static Icon Create()
    {
        using var bmp = new Bitmap(64, 64);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using var blue = new SolidBrush(Color.FromArgb(31, 111, 235));
            using var path = RoundRect(new Rectangle(2, 2, 60, 60), 14);
            g.FillPath(blue, path);
            using var white = new SolidBrush(Color.White);
            g.FillRectangle(white, 12, 22, 40, 28);
            g.FillRectangle(white, 24, 16, 16, 8);
            g.FillEllipse(blue, 22, 26, 20, 20);
            g.FillEllipse(white, 27, 31, 10, 10);
        }
        return Icon.FromHandle(bmp.GetHicon());
    }

    static System.Drawing.Drawing2D.GraphicsPath RoundRect(Rectangle r, int rad)
    {
        var p = new System.Drawing.Drawing2D.GraphicsPath();
        p.AddArc(r.X, r.Y, rad, rad, 180, 90);
        p.AddArc(r.Right - rad, r.Y, rad, rad, 270, 90);
        p.AddArc(r.Right - rad, r.Bottom - rad, rad, rad, 0, 90);
        p.AddArc(r.X, r.Bottom - rad, rad, rad, 90, 90);
        p.CloseFigure();
        return p;
    }
}
