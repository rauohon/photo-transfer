using System.Runtime.InteropServices;
using PhotoTransfer.Media;

namespace PhotoTransfer;

/// <summary>
/// 실행 옵션
///   (없음)                     트레이에 상주, 폰이 꽂히면 창이 뜬다 (E1)
///   --show                     시작하자마자 창을 띄운다
///   --fake &lt;폴더&gt;            폰 대신 PC 폴더를 폰처럼 쓴다 (테스트)
///   --fake-delay &lt;ms&gt;        가짜 폰 읽기를 일부러 느리게 (S2 "읽는 중" 화면 확인)
///   --settings &lt;파일&gt;        설정 파일 위치 바꾸기 (테스트)
///   --shot &lt;png&gt; [--scene 이름] [--size 1920x1032]   화면을 캡처하고 끝낸다 (테스트)
///   --probe                    연결된 장치 정보를 log.txt에 적고 알려준다 (실기기 확인 V1~V4)
///   --dev                      개발자 도구 켜기
/// </summary>
public sealed class Options
{
    public string? Fake { get; private set; }
    public int FakeDelay { get; private set; }
    public string? SettingsPath { get; private set; }
    public string? ShotPath { get; private set; }
    public string? Scene { get; private set; }
    public int ShotWidth { get; private set; } = 1920;
    public int ShotHeight { get; private set; } = 1032;
    public bool Show { get; private set; }
    public bool Probe { get; private set; }
    public bool Dev { get; private set; }

    public static Options Parse(string[] args)
    {
        var o = new Options();
        for (var i = 0; i < args.Length; i++)
        {
            string Next() => i + 1 < args.Length ? args[++i] : throw new ArgumentException(args[i] + " 뒤에 값이 필요합니다");
            switch (args[i])
            {
                case "--fake": o.Fake = Next(); break;
                case "--fake-delay": o.FakeDelay = int.Parse(Next()); break;
                case "--settings": o.SettingsPath = Next(); break;
                case "--shot": o.ShotPath = Path.GetFullPath(Next()); break;
                case "--scene": o.Scene = Next(); break;
                case "--size":
                    var wh = Next().Split('x');
                    o.ShotWidth = int.Parse(wh[0]); o.ShotHeight = int.Parse(wh[1]);
                    break;
                case "--show": o.Show = true; break;
                case "--probe": o.Probe = true; break;
                case "--dev": o.Dev = true; break;
            }
        }
        return o;
    }
}

static class Program
{
    const string ShowEventName = "PhotoTransfer.ShowWindow";

    [STAThread]
    static int Main(string[] args)
    {
        var opt = Options.Parse(args);
        ApplicationConfiguration.Initialize();

        if (opt.Probe) { Probe.Run(); return 0; }
        if (opt.Fake != null || opt.ShotPath != null) AutoRun.Simulate();
        if (opt.ShotPath != null && opt.Scene == "autorun") { AutoRunPrompt.Capture(opt.ShotPath); return 0; }

        // 한 번만 실행: 이미 떠 있으면 그 창을 띄우라고 알리고 끝 (테스트 캡처는 예외)
        EventWaitHandle? showEvent = null;
        if (opt.ShotPath == null)
        {
            showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName, out var created);
            if (!created) { showEvent.Set(); return 0; }
        }

        Log.Write($"시작 {string.Join(' ', args)}");
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => Log.Write($"오류 {e.Exception}");      // 화면 오류로 꺼지지 않게, 기록만
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Write($"치명적 오류 {e.ExceptionObject}");
        Application.Run(new TrayApp(opt, showEvent));
        return 0;
    }
}

/// <summary>--probe: 실기기 확인용 (V1~V4). 장치 목록과 폰 판정 결과를 log.txt와 창으로 보여준다.</summary>
static class Probe
{
    public static void Run()
    {
        var lines = new List<string>();
        void Add(string s) { lines.Add(s); Log.Write("[probe] " + s); }
        try
        {
            var devices = (MediaDevices.MediaDeviceManager.Instance.GetDevices() ?? []).ToList();
            Add($"장치 {devices.Count}개");
            foreach (var d in devices)
            {
                var src = MtpPhoneSource.TryOpen(d, out _, Add);
                if (src == null) { Add("  → 폰 아님 (무시)"); continue; }
                Add($"  → 폰으로 인식: 이름 \"{src.Name}\", ID {src.DeviceId}");
                Add($"  → 사진 읽기 가능: {(src.IsReadable() ? "예" : "아니요 (잠김?)")}");
                src.Dispose();
            }
        }
        catch (Exception ex) { Add("오류: " + ex.Message); }
        MessageBox.Show(string.Join(Environment.NewLine, lines) + $"\n\n(기록: {Log.FilePath})", "사진 옮기기 — 장치 확인");
    }
}
