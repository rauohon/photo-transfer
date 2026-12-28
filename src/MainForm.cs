using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using PhotoTransfer.Media;
using PhotoTransfer.Pc;

namespace PhotoTransfer;

/// <summary>
/// 프로그램 창. 화면은 web/ 의 HTML(목업을 다듬은 것)이고, 실제 일(폰·폴더·복사)은 여기서 한다.
/// 화면 ↔ C# 은 JSON 메시지: 화면이 {id, t, ...} 로 부르면 {re: id, data | error} 로 답하고,
/// 폰 상태 변화 같은 소식은 {ev: ...} 로 먼저 보낸다.
/// </summary>
public sealed class MainForm : Form
{
    const string Host = "app.local";
    readonly WebView2 web = new() { Dock = DockStyle.Fill, DefaultBackgroundColor = Color.White };
    readonly Options opt;
    readonly SettingsStore store;
    readonly Updater updater;
    bool copying;
    CoreWebView2Environment? env;
    bool uiReady;
    bool exiting;

    PhoneSession? session;
    DeviceSettings? dev;
    string state = "none";               // none | locked | reading | ready
    const int RetryMs = 2000;                                // 잠긴 폰을 다시 확인하는 간격 (E7)

    public event Action? DeviceArrived;
    public event Action? UiReady;

    public MainForm(Options opt, SettingsStore store, Updater updater)
    {
        this.updater = updater;
        updater.Busy = () => copying;
        updater.Changed += () => Push(updater.State());
        this.opt = opt;
        this.store = store;
        Text = "사진 옮기기";
        FormBorderStyle = FormBorderStyle.None;          // E8: 항상 전체 화면, 제목 줄은 화면(HTML)이 그린다
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = true;
        Icon = AppIcon.Create();
        BackColor = Color.White;
        Controls.Add(web);
        FitScreen();
        _ = InitAsync();
    }

    // ------------------------------------------------------------ 창

    const int Grip = 6;                                  // 창 가장자리에서 크기 조절을 잡는 폭(픽셀)

    /// <summary>E8·E13: 폰을 꽂아 열 때는 항상 최대화. 창 크기는 1080p 화면(1920×1032)보다 작게 못 줄인다.
    /// 그래서 1080p 화면에서는 늘 꽉 차 있고, 더 큰 화면에서만 크기를 바꿀 수 있다.</summary>
    void FitScreen()
    {
        if (opt.ShotPath != null)
        {
            // 화면 확인용: CSS 기준 1920×1032 (1080p에서 작업 표시줄을 뺀 크기, E10)
            var scale = DeviceDpi / 96.0;
            Bounds = new Rectangle(0, 0, (int)(opt.ShotWidth * scale), (int)(opt.ShotHeight * scale));
            return;
        }
        var scr = Screen.FromPoint(Cursor.Position);
        if (WindowState == FormWindowState.Maximized) WindowState = FormWindowState.Normal;
        FitLimits(scr);
        // 이전 크기로 돌아갈 때의 크기: 화면의 3/4 (최소 크기 이상), 가운데
        var wa = scr.WorkingArea;
        var w = Math.Max(MinimumSize.Width, wa.Width * 3 / 4);
        var h = Math.Max(MinimumSize.Height, wa.Height * 3 / 4);
        Bounds = new Rectangle(wa.X + (wa.Width - w) / 2, wa.Y + (wa.Height - h) / 2, w, h);
        WindowState = FormWindowState.Maximized;
        UpdateFrame();
    }

    /// <summary>지금 있는 화면에 맞춰 최대화 범위(작업 표시줄 제외)와 최소 크기를 정한다.</summary>
    void FitLimits(Screen? scr = null)
    {
        if (opt.ShotPath != null) return;
        scr ??= Screen.FromHandle(Handle);
        var wa = scr.WorkingArea;
        MaximizedBounds = new Rectangle(wa.X - scr.Bounds.X, wa.Y - scr.Bounds.Y, wa.Width, wa.Height);
        var dpi = DeviceDpi / 96.0;
        MinimumSize = new Size(Math.Min(wa.Width, (int)(1920 * dpi)), Math.Min(wa.Height, (int)(1032 * dpi)));
    }

    bool CanResize
    {
        get
        {
            if (opt.ShotPath != null || !IsHandleCreated) return false;
            var wa = Screen.FromHandle(Handle).WorkingArea;
            return MinimumSize.Width < wa.Width || MinimumSize.Height < wa.Height;
        }
    }

    /// <summary>E12: 1080p(작업 영역 1920×1032)가 기준. 화면(모니터)이 그보다 작으면 그 비율만큼 통째로 줄이고,
    /// 크면 그대로 둔다(키우는 건 글자 크기 슬라이더로). 창 크기와는 상관없다.</summary>
    void FitZoom()
    {
        var dpi = DeviceDpi / 96.0;
        var wa = opt.ShotPath != null ? ClientRectangle : Screen.FromHandle(Handle).WorkingArea;
        var z = Math.Min(1.0, Math.Min(wa.Width / dpi / 1920.0, wa.Height / dpi / 1032.0));
        if (z > 0.1 && Math.Abs(web.ZoomFactor - z) > 0.001) web.ZoomFactor = z;
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        UpdateFrame();
    }

    /// <summary>최대화/이전 크기가 바뀔 때마다: 가장자리 잡는 폭, 화면 배율, [□] 아이콘.</summary>
    void UpdateFrame()
    {
        if (WindowState == FormWindowState.Minimized) return;
        var g = WindowState == FormWindowState.Normal && CanResize ? Grip : 0;
        if (Padding.All != g) Padding = new Padding(g);
        FitZoom();
        Push(new { ev = "win", max = WindowState == FormWindowState.Maximized, resizable = CanResize });
        Invalidate();
    }

    protected override void OnMove(EventArgs e)
    {
        base.OnMove(e);
        if (IsHandleCreated && WindowState == FormWindowState.Normal) { FitLimits(); FitZoom(); }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (Padding.All > 0)
            using (var pen = new Pen(Color.FromArgb(0xB0, 0xB6, 0xBE)))
                e.Graphics.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
    }

    /// <summary>E14: Windows 스냅(화면 가장자리로 끌기, Win+방향키)은 크기 조절 테두리가 있는 창에만 된다.
    /// 그래서 그런 창이라고 알리고(WS_THICKFRAME 등), 실제 테두리는 WM_NCCALCSIZE에서 없앤다.</summary>
    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            if (opt?.ShotPath == null) cp.Style |= 0x00040000 | 0x00020000 | 0x00010000;   // THICKFRAME | MINIMIZEBOX | MAXIMIZEBOX
            return cp;
        }
    }

    /// <summary>테두리 없는 창이라 가장자리 크기 조절은 직접 알려 준다 (WebView 바깥 Grip 폭만큼).</summary>
    protected override void WndProc(ref Message m)
    {
        const int WM_NCHITTEST = 0x84, WM_NCCALCSIZE = 0x83;
        if (m.Msg == WM_NCCALCSIZE && m.WParam != IntPtr.Zero && opt?.ShotPath == null)
        {
            m.Result = IntPtr.Zero;                       // 창 전체를 화면(클라이언트)으로: 테두리·제목 줄을 그리지 않음
            return;
        }
        if (m.Msg == WM_NCHITTEST && Padding.All > 0)
        {
            var lp = m.LParam.ToInt64();
            var p = PointToClient(new Point((short)(lp & 0xFFFF), (short)((lp >> 16) & 0xFFFF)));
            int w = ClientSize.Width, h = ClientSize.Height, k = Grip * 2;
            bool l = p.X < Grip, r = p.X >= w - Grip, t = p.Y < Grip, b = p.Y >= h - Grip;
            bool lc = p.X < k, rc = p.X >= w - k, tc = p.Y < k, bc = p.Y >= h - k;
            int hit = (t && lc) || (l && tc) ? 13 : (t && rc) || (r && tc) ? 14
                    : (b && lc) || (l && bc) ? 16 : (b && rc) || (r && bc) ? 17
                    : l ? 10 : r ? 11 : t ? 12 : b ? 15 : 0;
            if (hit != 0) { m.Result = hit; return; }
        }
        base.WndProc(ref m);
        if (m.Msg == 0x0005 && IsHandleCreated) UpdateFrame();   // WM_SIZE: 크기가 같아도 최대화↔이전 크기는 여기로 온다
    }

    public void ShowApp()
    {
        if (!Visible) Show();
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        FitScreen();
        TopMost = true; TopMost = false;                 // 앞으로 가져오기
        Activate();
    }

    public void ExitApp() { exiting = true; Close(); }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        // ✕·Alt+F4·작업 표시줄 "창 닫기" → 끝내지 않고 트레이로. Windows 종료·작업 관리자일 때만 진짜로 닫는다
        if (!exiting && e.CloseReason is not (CloseReason.WindowsShutDown or CloseReason.TaskManagerClosing))
        { e.Cancel = true; Hide(); return; }
        base.OnFormClosing(e);
    }

    // ------------------------------------------------------------ WebView2

    async Task InitAsync()
    {
        try
        {
            env = await CoreWebView2Environment.CreateAsync(null, Path.Combine(opt.SelfTestPath != null ? Updater.WorkDir : Log.Dir, "WebView2"));
            await web.EnsureCoreWebView2Async(env);
            var cw = web.CoreWebView2;
            cw.Settings.IsZoomControlEnabled = false;                    // Ctrl+휠 확대 막기 (글자 크기는 슬라이더로)
            cw.Settings.AreDefaultContextMenusEnabled = opt.Dev;
            cw.Settings.AreDevToolsEnabled = opt.Dev;
            cw.Settings.AreBrowserAcceleratorKeysEnabled = opt.Dev;      // F5·Ctrl+P 등 막기
            cw.Settings.IsStatusBarEnabled = false;
            cw.Settings.IsNonClientRegionSupportEnabled = true;          // 제목 줄(app-region: drag)로 창 옮기기·더블클릭 최대화
            FitZoom();
            cw.AddWebResourceRequestedFilter($"https://{Host}/*", CoreWebView2WebResourceContext.All);
            cw.WebResourceRequested += OnResource;
            cw.WebMessageReceived += OnMessage;
            var q = opt.Scene != null ? "?scene=" + Uri.EscapeDataString(opt.Scene) : "";
            cw.Navigate($"https://{Host}/index.html{q}");
        }
        catch (Exception ex)
        {
            Log.Write("WebView2 시작 실패: " + ex);
            if (opt.SelfTestPath != null) { Application.ExitThread(); return; }
            MessageBox.Show("화면을 띄울 수 없어요. Microsoft Edge WebView2 런타임이 필요합니다.\n\n" + ex.Message, "사진 옮기기");
        }
    }

    async void OnResource(object? sender, CoreWebView2WebResourceRequestedEventArgs e)
    {
        var deferral = e.GetDeferral();
        try
        {
            var uri = new Uri(e.Request.Uri);
            var (body, type) = await Task.Run(() => Serve(uri));
            e.Response = body == null
                ? env!.CreateWebResourceResponse(null, 404, "Not Found", "")
                : env!.CreateWebResourceResponse(new MemoryStream(body), 200, "OK",
                    $"Content-Type: {type}\r\nCache-Control: {(uri.AbsolutePath.StartsWith("/data/") ? "max-age=600" : "no-store")}");
        }
        catch (Exception ex)
        {
            Log.Write($"리소스 실패 {e.Request.Uri}: {ex.Message}");
            e.Response = env!.CreateWebResourceResponse(null, 500, "Error", "");
        }
        finally { deferral.Complete(); }
    }

    (byte[]? Body, string Type) Serve(Uri uri)
    {
        var path = Uri.UnescapeDataString(uri.AbsolutePath);
        var query = System.Web.HttpUtility.ParseQueryString(uri.Query);
        switch (path)
        {
            case var p when p.StartsWith("/data/pthumb/"):
                return (session?.Thumbnail(int.Parse(p["/data/pthumb/".Length..])), "image/jpeg");
            case var p when p.StartsWith("/data/pfull/"):
                return session?.Full(int.Parse(p["/data/pfull/".Length..])) ?? (null, "");
            case "/data/fthumb":
            {
                var f = query["p"]!;
                return (Thumbnails.PcThumb(f, Thumbnails.GridSize), "image/jpeg");
            }
            case "/data/ffull":
            {
                var f = query["p"]!;
                return MediaTypes.NeedsConversion(f)
                    ? (Thumbnails.Shell(f, Thumbnails.PreviewSize), "image/jpeg")
                    : (File.ReadAllBytes(f), PhoneSession.MimeOf(f));
            }
            default:
                return (Embedded("web" + (path == "/" ? "/index.html" : path)), path switch
                {
                    var x when x.EndsWith(".css") => "text/css; charset=utf-8",
                    var x when x.EndsWith(".js") => "text/javascript; charset=utf-8",
                    var x when x.EndsWith(".svg") => "image/svg+xml",
                    var x when x.EndsWith(".png") => "image/png",
                    _ => "text/html; charset=utf-8",
                });
        }
    }

    static byte[]? Embedded(string name)
    {
        using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream(name.Replace('\\', '/'));
        if (s == null) return null;
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        return ms.ToArray();
    }

    // ------------------------------------------------------------ 화면으로 보내기

    void Push(object msg)
    {
        if (!uiReady) return;
        var json = JsonSerializer.Serialize(msg);
        if (InvokeRequired) BeginInvoke(() => web.CoreWebView2?.PostWebMessageAsJson(json));
        else web.CoreWebView2?.PostWebMessageAsJson(json);
    }

    /// <summary>T11: 폰이 없을 때는 마지막에 꽂았던 폰의 즐겨찾기·폴더로 PC 쪽을 보여 준다(바꾼 건 저장하지 않음).</summary>
    DeviceSettings? Shown => dev ?? store.Last();

    object Snapshot() => new
    {
        ev = "device",
        state,
        device = session == null ? null : new { id = session.Source.DeviceId, name = session.Source.Name },
        owner = Shown?.Name,
        fontPct = Shown?.FontPct ?? 100,
        favs = (Shown?.Favorites ?? [Environment.GetFolderPath(Environment.SpecialFolder.MyPictures)])
            .Where(Directory.Exists).Select(FolderJson).ToArray(),
        folder = PcFolder(Shown?.LastFolder ?? ""),
        items = session?.Items.OrderByDescending(i => i.Taken).Select(ItemJson).ToArray() ?? [],
        done = session?.Done ?? false,
    };

    object Prefs() => new { autoRun = AutoRun.IsOn(), ask = !store.AutoRunDontAsk, version = Application.ProductVersion.Split('+')[0] };

    static object FolderJson(string p) => new { path = p, name = FolderService.Name(p) };

    static object ItemJson(PhoneItem it) => new
    {
        id = it.Id, name = it.Name, size = it.Size, video = it.IsVideo,
        date = it.Taken > DateTime.MinValue ? it.Taken.ToString("yyyy-MM-dd") : "",
        time = it.Taken > DateTime.MinValue ? it.Taken.ToString("HH:mm") : "",
        kind = KindCode(it.Kind),
    };

    static string KindCode(MediaKind k) => k switch
    {
        MediaKind.Camera => "cam", MediaKind.Kakao => "kakao", MediaKind.Screenshot => "shot",
        MediaKind.Video => "video", _ => "etc",
    };

    object PcFolder(string path)
    {
        if (!Directory.Exists(path)) path = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
        var files = FolderService.Media(path);
        return new
        {
            path, name = FolderService.Name(path), display = FolderService.Display(path),
            items = files.Select(f => new
            {
                path = f.FullName, name = f.Name, size = f.Length, video = MediaTypes.IsVideo(f.Name),
                date = f.LastWriteTime.ToString("yyyy-MM-dd"), time = f.LastWriteTime.ToString("HH:mm"),
                kind = KindCode(MediaTypes.Classify(f.FullName, f.Name)),
            }).ToArray(),
        };
    }

    // ------------------------------------------------------------ 폰 연결 (TrayApp → 여기)

    /// <summary>폰이 꽂히거나(source) 빠질 때(null). UI 스레드에서 부른다.</summary>
    public void OnDevice(IPhoneSource? source)
    {
        session?.Dispose(); session = null; dev = null;
        if (source == null)
        {
            state = "none";
            Push(Snapshot());
            return;
        }
        session = new PhoneSession(source);
        dev = store.For(source.DeviceId, source.Name);
        DeviceArrived?.Invoke();
        state = "reading";
        Push(Snapshot());
        _ = OpenAsync(session);
    }

    /// <summary>
    /// E7: 읽을 수 있을 때까지 다시 연결해 가며 기다렸다가 사진을 읽는다.
    /// 잠긴 폰은 저장공간이 안 보이고, "허용"을 누르기 전에는 사진이 0장일 수 있다.
    /// </summary>
    async Task OpenAsync(PhoneSession s)
    {
        for (var tries = 0; ; tries++)
        {
            var ok = await Task.Run(() =>
            {
                if (tries > 0) s.Source.Reconnect();
                return s.Source.IsReadable();
            });
            if (s != session) return;
            if (ok)
            {
                if (tries > 0) Log.Write($"폰을 읽을 수 있게 됨 (다시 연결 {tries}번)");
                break;
            }
            if (tries == 0)
            {
                Log.Write("폰을 읽을 수 없음 (잠김?). 다시 연결하며 기다림");
                state = "locked";
                Push(Snapshot());
            }
            await Task.Delay(RetryMs);
            if (s != session) return;
        }

        state = "reading";
        Push(Snapshot());
        for (var tries = 0; ; tries++)
        {
            await s.ScanAsync(batch =>
            {
                if (s != session) return;
                Push(new { ev = "items", items = batch.Select(ItemJson).ToArray() });
            });
            if (s != session) return;
            var total = s.Items.Count();
            if (tries == 0 || total > 0)
            {
                state = "ready";
                Push(new { ev = "scanDone", total });
                Log.Write($"사진 {total}장 읽음");
            }
            if (total > 0) return;
            await Task.Delay(RetryMs);                   // 0장: 아직 허용 전일 수 있으니 조용히 다시 읽는다
            if (s != session) return;
            await Task.Run(s.Source.Reconnect);
            if (s != session) return;
        }
    }

    // ------------------------------------------------------------ 화면에서 오는 요청

    async void OnMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        JsonElement m;
        try { m = JsonDocument.Parse(e.WebMessageAsJson).RootElement; }
        catch { return; }
        var id = m.TryGetProperty("id", out var idEl) ? idEl.GetInt32() : 0;
        var t = m.GetProperty("t").GetString();
        object? data = null; string? error = null;
        try { data = await HandleRequest(t!, m); }
        catch (Exception ex) { error = ex.Message; Log.Write($"요청 실패 {t}: {ex}"); }
        if (id != 0)
            web.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(new { re = id, data, error }));
    }

    static string Str(JsonElement m, string k) => m.TryGetProperty(k, out var v) ? v.GetString() ?? "" : "";

    async Task<object?> HandleRequest(string t, JsonElement m)
    {
        switch (t)
        {
            case "ready":
                uiReady = true;
                UiReady?.Invoke();
                BeginInvoke(() => Push(updater.State()));
                if (opt.AfterUpdate != null) _ = Updater.CleanUp();
                if (opt.ShotPath == null) BeginInvoke(() => Push(new { ev = "win", max = WindowState == FormWindowState.Maximized, resizable = CanResize }));
                return Snapshot();

            case "setFont":
                if (dev != null) { dev.FontPct = m.GetProperty("pct").GetInt32(); store.Save(); }
                return null;

            case "folder":                                   // T2: 저장 폴더 바꾸기 + 기억
            {
                var p = Str(m, "path");
                if (!Directory.Exists(p)) throw new InvalidOperationException("그 폴더를 찾을 수 없어요.");
                if (dev != null) { dev.LastFolder = p; store.Save(); }
                return await Task.Run(() => PcFolder(p));
            }

            case "prefs": return Prefs();                    // E16
            case "setPrefs":
                if (m.TryGetProperty("autoRun", out var on)) AutoRun.Set(on.GetBoolean());
                if (m.TryGetProperty("ask", out var ask)) { store.AutoRunDontAsk = !ask.GetBoolean(); store.Save(); }
                return Prefs();
            case "updateCheck":                              // E17
                return new { found = await updater.Check() };
            case "updateInstall":
                if (copying) throw new InvalidOperationException("사진을 저장하는 중이에요. 끝난 뒤에 다시 눌러 주세요.");
                _ = updater.Install();
                return null;
            case "updateCancel": updater.Cancel(); return null;

            case "openLog":
                Explorer.Open(Log.Dir, [Path.GetFileName(Log.FilePath)]);
                return null;

            case "favs":                                     // T1, T6, T7
                if (dev != null)
                {
                    dev.Favorites = m.GetProperty("paths").EnumerateArray().Select(x => x.GetString()!).ToList();
                    store.Save();
                }
                return null;

            case "dirs":                                     // T4
            {
                var p = Str(m, "path");
                return await Task.Run<object>(() => p == ""
                    ? new { path = "", crumbs = Array.Empty<Crumb>(), kids = FolderService.Roots() }
                    : new { path = p, crumbs = FolderService.Crumbs(p).ToArray(), kids = FolderService.SubFolders(p) });
            }

            case "resolve":                                  // T10
            {
                var (p, err) = FolderService.Resolve(Str(m, "text"));
                return new { path = p, error = err };
            }

            case "nameCheck":                                // T8 (같은 이름 검사는 실제 폴더로)
                return new { error = FolderService.NameProblem(Str(m, "parent"), Str(m, "name")) };

            case "mkdir":                                    // T8
            {
                var (p, err) = FolderService.CreateFolder(Str(m, "parent"), Str(m, "name"));
                return new { path = p, error = err };
            }

            case "copy":                                     // M1~M5
            {
                var s = session ?? throw new InvalidOperationException("폰이 연결되어 있지 않아요.");
                var dest = Str(m, "dest");
                var list = m.GetProperty("ids").EnumerateArray().Select(x => s.Get(x.GetInt32())).OfType<PhoneItem>().ToList();
                var last = 0L;
                copying = true;
                try
                {
                var r = await Task.Run(() => Copier.Copy(s.Source, list, dest, (i, n, name) =>
                {
                    var now = Environment.TickCount64;
                    if (i < n && now - last < 80) return;
                    last = now;
                    Push(new { ev = "copyProgress", i, n, name });
                }, s.Token));
                return new { saved = r.Saved, skipped = r.Skipped, failed = r.Failed, error = r.FirstError, files = r.Files, folder = PcFolder(dest) };
                }
                finally { copying = false; }
            }

            case "play":                                     // S7: 동영상은 Windows 기본 플레이어로
            {
                var file = Str(m, "src") == "phone"
                    ? await Task.Run(() => session!.DownloadToTemp(m.GetProperty("id").GetInt32()))
                    : Str(m, "path");
                Process.Start(new ProcessStartInfo(file) { UseShellExecute = true });
                return null;
            }

            case "openFolder":                               // M6
                Explorer.Open(Str(m, "path"), m.GetProperty("files").EnumerateArray().Select(x => x.GetString()!).ToList());
                return null;

            case "minimize": WindowState = FormWindowState.Minimized; return null;
            case "maxToggle":
                if (!CanResize) return null;
                if (WindowState == FormWindowState.Maximized) WindowState = FormWindowState.Normal;
                else { FitLimits(); WindowState = FormWindowState.Maximized; }
                UpdateFrame();
                return null;
            case "hide": Hide(); return null;

            case "shotReady":                                // 화면 확인용 캡처
                if (opt.ShotPath != null) await CaptureAndExit();
                return null;

            default:
                throw new InvalidOperationException("알 수 없는 요청: " + t);
        }
    }

    async Task CaptureAndExit()
    {
        await Task.Delay(300);
        using (var fs = File.Create(opt.ShotPath!))
            await web.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, fs);
        Log.Write("화면 캡처: " + opt.ShotPath);
        ExitApp();
        Application.Exit();
    }
}
