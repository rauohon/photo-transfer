using MediaDevices;

namespace PhotoTransfer.Media;

/// <summary>USB로 연결된 실제 안드로이드 폰 (MTP).</summary>
public sealed class MtpPhoneSource : IPhoneSource
{
    MediaDevice dev;                       // Reconnect 때 새것으로 바뀐다
    bool disposed;
    readonly object gate = new();          // WPD 호출은 한 번에 하나씩

    MtpPhoneSource(MediaDevice dev, string deviceId, string name)
    {
        this.dev = dev;
        DeviceId = deviceId;
        Name = name;
    }

    public string DeviceId { get; }
    public string Name { get; }

    /// <summary>
    /// 연결해서 휴대폰(MTP)이면 소스를 만든다. USB 메모리·카메라 등은 null (E4).
    /// 실기기로 확인할 것: V1 — 갤럭시의 DeviceType/Protocol 값.
    /// </summary>
    /// <param name="failed">열다가 오류가 났으면 true (폰이 아니라는 뜻이 아니므로 나중에 다시 시도한다)</param>
    public static MtpPhoneSource? TryOpen(MediaDevice dev, out bool failed, Action<string>? log = null)
    {
        failed = false;
        try
        {
            if (!dev.IsConnected) dev.Connect();
            var protocol = dev.Protocol ?? "";
            var type = dev.DeviceType;
            log?.Invoke($"장치: {dev.FriendlyName} | 설명={dev.Description} | 제조사={dev.Manufacturer} | 모델={dev.Model} | 종류={type} | 프로토콜={protocol} | 일련번호={dev.SerialNumber}");
            var isPhone = protocol.StartsWith("MTP", StringComparison.OrdinalIgnoreCase)
                          && type is DeviceType.Phone or DeviceType.Generic or DeviceType.MediaPlayer;
            if (!isPhone) { dev.Disconnect(); return null; }
            var id = !string.IsNullOrWhiteSpace(dev.SerialNumber) ? "MTP:" + dev.SerialNumber : "MTPID:" + dev.DeviceId;
            var name = FirstNonEmpty(dev.FriendlyName, dev.Description, dev.Model, "휴대폰");
            return new MtpPhoneSource(dev, id, name);
        }
        catch (Exception ex)
        {
            failed = true;
            log?.Invoke($"장치 열기 실패: {dev.DeviceId} — {ex.Message}");
            try { dev.Disconnect(); } catch { /* 무시 */ }
            return null;
        }
    }

    static string FirstNonEmpty(params string?[] xs) => xs.First(x => !string.IsNullOrWhiteSpace(x))!.Trim();

    /// <summary>잠긴 폰은 저장공간(내장 저장공간)이 보이지 않는다 (E7, V3로 확인 필요).</summary>
    public bool IsReadable()
    {
        lock (gate)
        {
            try { return dev.GetRootDirectory().EnumerateDirectories().Any(); }
            catch { return false; }
        }
    }

    public void Reconnect()
    {
        lock (gate)
        {
            if (disposed) return;
            try
            {
                var fresh = (MediaDeviceManager.Instance.GetDevices() ?? []).FirstOrDefault(d => d.DeviceId == dev.DeviceId);
                if (fresh == null) return;               // 빠짐 — 감시(MtpWatcher)가 처리한다
                try { dev.Disconnect(); } catch { /* 이미 끊긴 연결 */ }
                dev.Dispose();
                dev = fresh;
                dev.Connect();
            }
            catch (Exception ex) { Log.Write($"다시 연결 실패: {ex.Message}"); }
        }
    }

    public void Scan(Action<IReadOnlyList<PhoneItem>> onBatch, CancellationToken ct)
    {
        var id = 0;
        var batch = new List<PhoneItem>();
        void Flush()
        {
            if (batch.Count == 0) return;
            onBatch(batch.ToArray());
            batch.Clear();
        }

        void Walk(string dir)
        {
            ct.ThrowIfCancellationRequested();
            List<MediaFileSystemInfo> entries;
            lock (gate)
            {
                try { entries = dev.GetDirectoryInfo(dir).EnumerateFileSystemInfos().ToList(); }
                catch { return; }                // 읽을 수 없는 폴더는 건너뜀
            }
            foreach (var e in entries.OfType<MediaFileInfo>())
            {
                if (!MediaTypes.IsMedia(e.Name)) continue;
                batch.Add(new PhoneItem
                {
                    Id = ++id, Name = e.Name, Path = e.FullName, Size = (long)e.Length,
                    Taken = e.DateAuthored ?? MediaTypes.DateFromName(e.Name) ?? e.LastWriteTime ?? e.CreationTime ?? DateTime.MinValue,
                    Kind = MediaTypes.Classify(e.FullName, e.Name), IsVideo = MediaTypes.IsVideo(e.Name),
                });
                if (batch.Count >= 100) Flush();
            }
            Flush();
            foreach (var d in entries.OfType<MediaDirectoryInfo>().OrderBy(d => MediaTypes.Priority(d.Name)))
                if (!MediaTypes.SkipDirectory(d.Name, dir)) Walk(d.FullName);
        }

        List<MediaDirectoryInfo> storages;
        lock (gate) storages = dev.GetRootDirectory().EnumerateDirectories().ToList();
        foreach (var s in storages) Walk(s.FullName);
    }

    public byte[]? ReadThumbnail(PhoneItem item)
    {
        lock (gate)
        {
            try
            {
                using var s = dev.GetFileInfo(item.Path).OpenThumbnail();
                using var ms = new MemoryStream();
                s.CopyTo(ms);
                return ms.Length > 0 ? ms.ToArray() : null;
            }
            catch { return null; }
        }
    }

    public void Download(PhoneItem item, Stream destination)
    {
        lock (gate) dev.DownloadFile(item.Path, destination);
    }

    public void Dispose()
    {
        lock (gate)
        {
            if (disposed) return;
            disposed = true;
            try { dev.Disconnect(); } catch { /* 이미 끊김 */ }
            dev.Dispose();
        }
    }
}
