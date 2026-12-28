using System.Diagnostics;
using System.IO.Compression;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;

namespace PhotoTransfer;

/// <summary>
/// E17: GitHub 릴리스에서 새 버전을 확인하고, 사용자가 누르면 받아서 바꾼다.
/// 순서: 받기 → 크기·SHA-256 확인 → 새 exe가 화면까지 켜지는지 따로 시험(--selftest) → 파일 바꾸기 → 새로 켜기.
/// 시험을 통과하기 전에는 쓰던 exe를 건드리지 않는다. 사진이나 폰 정보는 보내지 않는다.
/// </summary>
public sealed class Updater
{
    const string LatestUrl = "https://api.github.com/repos/rauohon/photo-transfer/releases/latest";
    const string AssetPrefix = "https://github.com/rauohon/photo-transfer/releases/download/";
    const long MaxBytes = 500_000_000;
    static readonly TimeSpan CheckEvery = TimeSpan.FromHours(24);
    static readonly TimeSpan SelfTestLimit = TimeSpan.FromMinutes(3);    // 백신이 새 exe를 검사하느라 늦을 수 있다

    sealed record Release(Version Version, string Url, long Size, string Sha256);

    readonly string latestUrl, assetPrefix;
    readonly HttpClient http = new() { Timeout = Timeout.InfiniteTimeSpan };
    readonly bool enabled;
    Release? found;
    DateTime lastCheck = DateTime.MinValue;
    CancellationTokenSource? working;

    /// <summary>화면에 보일 상태: none | available | download | test | error | done</summary>
    public string Phase { get; private set; } = "none";
    public int Percent { get; private set; }
    public string? Error { get; private set; }
    public event Action? Changed;
    /// <summary>사진을 저장하는 중이면 바꾸지 않는다.</summary>
    public Func<bool> Busy = () => false;
    /// <summary>바꾸기 직전(true)·바꾸다 실패(false): 트레이 아이콘을 숨기거나 되살린다.</summary>
    public Action<bool> Swapping = _ => { };

    public static Version Current { get; } = Version.Parse(Application.ProductVersion.Split('+', '-')[0]);
    static string Exe => Environment.ProcessPath!;
    static string Beside(string kind) => Path.Combine(Path.GetDirectoryName(Exe)!, $"{Path.GetFileNameWithoutExtension(Exe)}.{kind}.exe");
    static string NewExe => Beside("new");
    static string ReadyExe => Beside("ready");
    static string OldExe => Beside("before-update");
    public static string WorkDir => Path.Combine(Log.Dir, "update");

    public Updater(Options opt)
    {
        latestUrl = opt.UpdateUrl ?? LatestUrl;
        assetPrefix = opt.UpdateUrl is null or LatestUrl ? AssetPrefix : new Uri(new Uri(opt.UpdateUrl), "/").ToString();
        // 배포한 exe 하나짜리만 바꿀 수 있다(개발 빌드 제외). zip 안에서 바로 연 임시 파일은 곧 지워질 위치라 제외.
#pragma warning disable IL3000
        var single = typeof(Updater).Assembly.Location == "";
#pragma warning restore IL3000
        enabled = single && opt.ShotPath == null && opt.SelfTestPath == null && (opt.Fake == null || opt.UpdateUrl != null)
            && (opt.UpdateUrl != null || !Path.GetFullPath(Exe).StartsWith(Path.GetFullPath(Path.GetTempPath()), StringComparison.OrdinalIgnoreCase));
        http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("PhotoTransfer", Current.ToString()));
        if (opt.AfterUpdate != null) Phase = "done";
    }

    public object State() => new { ev = "update", phase = Phase, version = (found?.Version ?? Current).ToString(), pct = Percent, error = Error };

    void Set(string phase, int pct = 0, string? error = null)
    {
        (Phase, Percent, Error) = (phase, pct, error);
        Changed?.Invoke();
    }

    /// <summary>하루 한 번 조용히 확인. 인터넷이 없으면 다음에 다시.</summary>
    public async Task CheckIfDue()
    {
        if (!enabled || working != null || DateTime.UtcNow - lastCheck < CheckEvery) return;
        try { await Check(); }
        catch (Exception ex) { Log.Write("새 버전 확인 못 함: " + ex.Message); }
    }

    /// <summary>→ 새 버전이 있는지. 확인하지 못하면 예외.</summary>
    public async Task<bool> Check()
    {
        if (!enabled) throw new InvalidOperationException("이 프로그램 파일로는 업데이트할 수 없어요. PhotoTransfer.exe를 폴더에 풀어 놓고 실행해 주세요.");
        if (working != null) return true;
        Release? r;
        try
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            r = Parse(await http.GetStringAsync(latestUrl, limit.Token), assetPrefix);
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException)
        {
            throw new InvalidOperationException("새 버전을 확인하지 못했어요. 인터넷 연결을 확인해 주세요.", ex);
        }
        lastCheck = DateTime.UtcNow;
        if (working != null) return true;
        found = r != null && r.Version > Current ? r : null;
        Log.Write(found == null ? $"새 버전 없음 (지금 {Current})" : $"새 버전 {found.Version} 있음 (지금 {Current})");
        if (found != null) Set("available");
        else if (Phase != "done") Set("none");
        return found != null;
    }

    /// <summary>릴리스 정보 → 받을 파일. 파일이 아직 없거나 해시가 없으면 null (바꾸지 않는다).</summary>
    static Release? Parse(string json, string assetPrefix)
    {
        var root = JsonDocument.Parse(json).RootElement;
        if (!Version.TryParse(root.GetProperty("tag_name").GetString()?.TrimStart('v'), out var v) || v.Build < 0) return null;
        foreach (var a in root.GetProperty("assets").EnumerateArray())
        {
            if (a.GetProperty("name").GetString() != $"PhotoTransfer-{v}-win-x64.zip") continue;
            var url = a.GetProperty("browser_download_url").GetString() ?? "";
            var digest = a.TryGetProperty("digest", out var d) ? d.GetString() ?? "" : "";
            var size = a.GetProperty("size").GetInt64();
            if (url.StartsWith(assetPrefix, StringComparison.Ordinal) && digest.StartsWith("sha256:") && size is > 0 and < MaxBytes)
                return new Release(v, url, size, digest["sha256:".Length..]);
        }
        return null;
    }

    public void Cancel() => working?.Cancel();

    public async Task Install()
    {
        if (found == null || working != null) return;
        var r = found;
        using var cts = working = new CancellationTokenSource();
        try
        {
            Log.Write($"업데이트 시작 {Current} → {r.Version}");
            Set("download");
            await Task.Run(() => Prepare(r, cts.Token));
            cts.Token.ThrowIfCancellationRequested();
            Set("test");
            await SelfTest(cts.Token);
            if (Busy()) throw new InvalidOperationException("사진을 저장하는 중이에요. 끝난 뒤에 다시 눌러 주세요.");
            await SwapAndStart();
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested) { Log.Write("업데이트 취소"); Set("available"); }
        catch (Exception ex)
        {
            Log.Write("업데이트 실패: " + ex);
            Set("error", error: ex switch
            {
                InvalidOperationException => ex.Message,
                UnauthorizedAccessException => "프로그램이 있는 폴더에 쓸 수 없어요. 문서 폴더처럼 쓸 수 있는 곳으로 옮긴 뒤 다시 해 주세요.",
                HttpRequestException or OperationCanceledException => "받다가 끊겼어요. 인터넷 연결을 확인하고, 잠시 뒤에 다시 해 주세요.",
                _ => "업데이트하지 못했어요. " + ex.Message,
            });
        }
        finally
        {
            working = null;
            TryDelete(NewExe);
            TryDelete(ReadyExe);
            TryDelete(Path.Combine(WorkDir, "download.zip"));
        }
    }

    async Task Prepare(Release r, CancellationToken stop)
    {
        Directory.CreateDirectory(WorkDir);
        using (File.Create(NewExe)) { }                    // 폴더에 쓸 수 있는지 받기 전에 안다
        var zip = Path.Combine(WorkDir, "download.zip");
        // 백신(Norton 등)은 처음 보는 프로그램 파일의 끝부분을 붙잡아 두고 검사하다가 20초쯤 뒤 연결을 끊는다(2026-12-28 확인).
        // 검사가 끝난 뒤 다시 받으면 되므로 간격을 늘려 가며 몇 번 더 받는다.
        int[] waits = [3, 10, 20, 30];
        for (var tries = 0; ; tries++)
        {
            try { await Download(r, zip, stop); break; }
            catch (Exception ex) when (tries < waits.Length && !stop.IsCancellationRequested && (ex is HttpRequestException or OperationCanceledException))
            {
                Log.Write($"받다가 끊김, 다시 받음 ({tries + 1}): {ex.Message}");
                await Task.Delay(waits[tries] * 1000, stop);
            }
        }
        string hash;
        await using (var f = File.OpenRead(zip)) hash = Convert.ToHexString(await SHA256.HashDataAsync(f, stop));
        if (!hash.Equals(r.Sha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("받은 파일이 온전하지 않아요. 다시 해 주세요.");

        using var z = ZipFile.OpenRead(zip);
        z.Entries.Single(e => e.Name == "PhotoTransfer.exe").ExtractToFile(NewExe, overwrite: true);
        var v = FileVersionInfo.GetVersionInfo(NewExe).ProductVersion?.Split('+', '-')[0];
        if (v != r.Version.ToString()) throw new InvalidOperationException($"받은 프로그램의 버전이 달라요 ({v}).");
    }

    async Task Download(Release r, string zip, CancellationToken stop)
    {
        using var stall = CancellationTokenSource.CreateLinkedTokenSource(stop);
        stall.CancelAfter(TimeSpan.FromSeconds(60));
        using var res = await http.GetAsync(r.Url, HttpCompletionOption.ResponseHeadersRead, stall.Token);
        res.EnsureSuccessStatusCode();
        await using var src = await res.Content.ReadAsStreamAsync(stall.Token);
        await using var dst = File.Create(zip);
        var buf = new byte[1 << 17];
        long got = 0;
        while (true)
        {
            int n;
            try { n = await src.ReadAsync(buf, stall.Token); }
            catch (IOException ex) { throw new HttpRequestException($"{got}/{r.Size}바이트에서 끊김: {ex.Message}", ex); }
            if (n == 0) break;
            stall.CancelAfter(TimeSpan.FromSeconds(60));         // 1분 동안 아무것도 안 오면 끊긴 것
            if ((got += n) > r.Size) break;                      // 해시 확인에서 걸린다
            await dst.WriteAsync(buf.AsMemory(0, n), stall.Token);
            var pct = (int)(got * 100 / r.Size);
            if (pct != Percent) Set("download", pct);
        }
        Log.Write($"받음 {got}바이트");
    }

    /// <summary>새 exe가 이 PC에서 화면까지 켜지는지 본다. 창은 뜨지 않는다.</summary>
    static async Task SelfTest(CancellationToken stop)
    {
        var report = Path.Combine(WorkDir, "selftest.txt");
        TryDelete(report);
        var start = new ProcessStartInfo(NewExe) { ArgumentList = { "--selftest", report }, UseShellExecute = false };
        start.Environment["DOTNET_DISABLE_GUI_ERRORS"] = "1";     // 깨진 exe가 오류 창을 띄우고 기다리지 않게
        using var p = await Task.Run(() => Process.Start(start)!, stop);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
        limit.CancelAfter(SelfTestLimit);
        try { await p.WaitForExitAsync(limit.Token); }
        catch (OperationCanceledException)
        {
            try { p.Kill(true); p.WaitForExit(5000); } catch { }
            if (stop.IsCancellationRequested) throw;
        }
        var ok = p.HasExited && p.ExitCode == 0 && File.Exists(report) && File.ReadAllText(report) == "ok";
        Log.Write("새 프로그램 시험: " + (ok ? "통과" : "실패"));
        if (!ok) throw new InvalidOperationException("새 버전이 이 컴퓨터에서 켜지지 않아서 바꾸지 않았어요. 지금 버전을 그대로 쓰면 돼요.");
    }

    /// <summary>실행 중인 exe는 지울 수 없지만 이름은 바꿀 수 있다. 같은 이름을 유지해야 자동 실행 등록이 그대로 맞는다.</summary>
    async Task SwapAndStart()
    {
        await Move(NewExe, ReadyExe);                      // 새 파일을 아무도 잡고 있지 않은지, 쓰던 exe를 건드리기 전에 본다
        Swapping(true);
        try { File.Move(Exe, OldExe, overwrite: true); }
        catch { Swapping(false); throw; }
        try
        {
            await Move(ReadyExe, Exe);
            var p = new ProcessStartInfo(Exe) { UseShellExecute = false };
            p.ArgumentList.Add("--after-update");
            p.ArgumentList.Add(Environment.ProcessId.ToString());
            var args = Environment.GetCommandLineArgs().Skip(1).ToArray();
            for (var i = 0; i < args.Length; i++)
            {
                if (args[i] is "--after-update" or "--scene") { i++; continue; }
                p.ArgumentList.Add(args[i]);
            }
            using var started = Process.Start(p);
            // 하나짜리 exe는 부품(DLL)을 필요할 때마다 자기 파일에서 읽는다. 그 파일이 이제 새 버전이라, 평소처럼
            // 창을 닫으며 끝내면 엉뚱한 곳을 읽다 멈춘다(2026-12-28 확인). 더 읽지 않게 바로 끝낸다.
            Log.Write("새 프로그램을 켜고 끝냄");
            TerminateProcess(-1, 0);
        }
        catch
        {
            await Move(OldExe, Exe);
            Swapping(false);
            throw;
        }
    }

    /// <summary>방금 시험한 exe는 백신 등이 잠깐 잡고 있을 수 있다. 놓을 때까지 기다린다(30초).</summary>
    static async Task Move(string from, string to)
    {
        for (var i = 0; ; i++)
        {
            try { File.Move(from, to, overwrite: true); return; }
            catch (Exception ex) when (i < 60 && ex is (IOException or UnauthorizedAccessException))
            {
                if (i == 0) Log.Write($"{Path.GetFileName(from)} 잡혀 있음, 기다림: {ex.Message}");
                await Task.Delay(500);
            }
        }
    }

    /// <summary>업데이트 뒤 새 프로그램의 화면이 떴을 때: 이전 exe와 작업 파일을 지운다.</summary>
    public static async Task CleanUp()
    {
        for (var i = 0; i < 20 && File.Exists(OldExe); i++) { TryDelete(OldExe); if (File.Exists(OldExe)) await Task.Delay(500); }
        try { if (Directory.Exists(WorkDir)) Directory.Delete(WorkDir, true); } catch { }
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    static extern bool TerminateProcess(nint process, uint code);    // -1 = 이 프로그램

    static void TryDelete(string f) { try { File.Delete(f); } catch { } }
}

/// <summary>--selftest: 창 없이 화면(WebView2)이 켜지는지만 보고 끝낸다. 업데이트가 새 exe를 바꾸기 전에 부른다.</summary>
static class SelfTest
{
    public static int Run(Options opt)
    {
        var ok = false;
        using var form = new MainForm(opt, SettingsStore.Load(Path.Combine(Updater.WorkDir, "selftest-settings.json")), new Updater(opt));
        form.UiReady += () => { ok = true; Application.ExitThread(); };
        _ = form.Handle;
        using var limit = new System.Windows.Forms.Timer { Interval = 90_000, Enabled = true };
        limit.Tick += (_, _) => Application.ExitThread();
        Application.Run();
        File.WriteAllText(opt.SelfTestPath!, ok ? "ok" : "fail");
        return ok ? 0 : 1;
    }
}
