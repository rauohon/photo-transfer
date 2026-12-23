namespace PhotoTransfer.Media;

/// <summary>
/// 테스트용 가짜 폰: PC 폴더 하나를 폰처럼 다룬다 (폰 없이 화면 테스트).
/// 폴더 안 파일:
///   device.txt  — 첫 줄이 폰 이름 (없으면 "Galaxy S24 (테스트)")
///   LOCKED      — 있으면 잠긴 폰처럼 사진을 못 읽음 (E7). 지워도 다시 연결(Reconnect)해야 읽힌다
///   NOTYET      — 있으면 저장공간은 보이지만 사진이 0장 ("허용"을 누르기 전)
///   UNPLUGGED   — 있으면 연결이 끊긴 것으로 봄 (FakeWatcher)
/// </summary>
public sealed class FakePhoneSource : IPhoneSource
{
    readonly string root;
    readonly int batchDelayMs;

    public FakePhoneSource(string root, int batchDelayMs = 0)
    {
        this.root = Path.GetFullPath(root);
        this.batchDelayMs = batchDelayMs;
        var nameFile = Path.Combine(this.root, "device.txt");
        Name = File.Exists(nameFile) ? File.ReadLines(nameFile).FirstOrDefault()?.Trim() ?? "" : "";
        if (Name.Length == 0) Name = "Galaxy S24 (테스트)";
        DeviceId = "FAKE:" + Name;
        Reconnect();
    }

    public string DeviceId { get; }
    public string Name { get; }

    bool readable, empty;                  // 연결할 때의 상태로 굳는다 (실제 폰처럼)
    public bool IsReadable() => readable;
    public void Reconnect()
    {
        readable = !File.Exists(Path.Combine(root, "LOCKED"));
        empty = File.Exists(Path.Combine(root, "NOTYET"));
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
            if (batchDelayMs > 0) Thread.Sleep(batchDelayMs);
        }

        void Walk(string dir)
        {
            ct.ThrowIfCancellationRequested();
            foreach (var f in Directory.EnumerateFiles(dir))
            {
                var name = Path.GetFileName(f);
                if (!MediaTypes.IsMedia(name)) continue;
                var info = new FileInfo(f);
                batch.Add(new PhoneItem
                {
                    Id = ++id, Name = name, Path = f, Size = info.Length,
                    Taken = info.LastWriteTime, Kind = MediaTypes.Classify(f, name), IsVideo = MediaTypes.IsVideo(name),
                });
                if (batch.Count >= 50) Flush();
            }
            Flush();
            foreach (var d in Directory.EnumerateDirectories(dir).OrderBy(d => MediaTypes.Priority(Path.GetFileName(d))))
                if (!MediaTypes.SkipDirectory(Path.GetFileName(d), dir)) Walk(d);
        }
        if (!empty) Walk(root);
    }

    public byte[]? ReadThumbnail(PhoneItem item) => null;     // 가짜 폰은 원본에서 만든다

    public void Download(PhoneItem item, Stream destination)
    {
        using var s = File.OpenRead(item.Path);
        s.CopyTo(destination);
    }

    public void Dispose() { }
}
