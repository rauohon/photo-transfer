using MediaDevices;

namespace PhotoTransfer.Media;

/// <summary>폰이 꽂히고 빠지는 것을 지켜본다 (E1). 한 번에 한 대만 다룬다 (E5).</summary>
public abstract class DeviceWatcher : IDisposable
{
    /// <summary>폰이 연결되면 소스, 빠지면 null. 백그라운드 스레드에서 불린다.</summary>
    public event Action<IPhoneSource?>? Changed;
    protected void Raise(IPhoneSource? s) => Changed?.Invoke(s);

    System.Threading.Timer? timer;
    int busy;

    public void Start(int intervalMs = 2000)
    {
        timer = new System.Threading.Timer(_ =>
        {
            if (Interlocked.Exchange(ref busy, 1) == 1) return;
            try { Poll(); } catch (Exception ex) { Log.Write("watcher: " + ex.Message); }
            finally { Volatile.Write(ref busy, 0); }
        }, null, 0, intervalMs);
    }

    protected abstract void Poll();

    public virtual void Dispose() => timer?.Dispose();
}

/// <summary>실제 MTP 장치 감시. 새 장치 ID가 보일 때만 연결해서 폰인지 확인한다.</summary>
public sealed class MtpWatcher : DeviceWatcher
{
    readonly HashSet<string> ignored = new();   // 폰이 아닌 장치 (USB 메모리 등)
    readonly HashSet<string> failing = new();   // 열다가 실패한 장치: 다음 차례에 다시 시도, 기록은 한 번만
    string? currentId;
    IPhoneSource? current;

    protected override void Poll()
    {
        var devices = (MediaDeviceManager.Instance.GetDevices() ?? []).ToList();
        var ids = devices.Select(d => d.DeviceId).ToHashSet();
        ignored.IntersectWith(ids);
        failing.IntersectWith(ids);

        if (currentId != null && !ids.Contains(currentId))
        {
            Log.Write($"폰 빠짐: {current?.Name}");
            current?.Dispose();
            current = null; currentId = null;
            Raise(null);
        }
        if (currentId != null) return;

        foreach (var d in devices)
        {
            if (ignored.Contains(d.DeviceId)) continue;
            var src = MtpPhoneSource.TryOpen(d, out var failed, failing.Contains(d.DeviceId) ? null : Log.Write);
            if (src == null) { (failed ? failing : ignored).Add(d.DeviceId); continue; }
            failing.Remove(d.DeviceId);
            Log.Write($"폰 연결: {src.Name} ({src.DeviceId})");
            current = src; currentId = d.DeviceId;
            Raise(src);
            return;
        }
    }

    public override void Dispose() { base.Dispose(); current?.Dispose(); }
}

/// <summary>테스트용: 폴더가 있으면 꽂힌 것으로 본다. 폴더 안에 UNPLUGGED 파일이 있으면 빠진 것.</summary>
public sealed class FakeWatcher(string root, int batchDelayMs) : DeviceWatcher
{
    bool present;

    protected override void Poll()
    {
        var now = Directory.Exists(root) && !File.Exists(Path.Combine(root, "UNPLUGGED"));
        if (now == present) return;
        present = now;
        Raise(now ? new FakePhoneSource(root, batchDelayMs) : null);
    }
}
