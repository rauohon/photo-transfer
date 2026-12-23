using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using PhotoTransfer.Media;
using PhotoTransfer.Pc;

namespace PhotoTransfer;

/// <summary>연결된 폰 한 대: 사진 목록, 썸네일, 원본 읽기.</summary>
public sealed class PhoneSession : IDisposable
{
    public IPhoneSource Source { get; }
    readonly ConcurrentDictionary<int, PhoneItem> items = new();
    readonly CancellationTokenSource cts = new();
    readonly string thumbDir;

    public PhoneSession(IPhoneSource source)
    {
        Source = source;
        thumbDir = Path.Combine(Log.Dir, "thumbs", Hash(source.DeviceId)[..12]);
        Directory.CreateDirectory(thumbDir);
    }

    public CancellationToken Token => cts.Token;
    public bool Done { get; private set; }
    public IEnumerable<PhoneItem> Items => items.Values;
    public PhoneItem? Get(int id) => items.TryGetValue(id, out var it) ? it : null;

    /// <summary>S2: 찾는 대로 batch를 넘긴다. 끝나면 Done.</summary>
    public Task ScanAsync(Action<IReadOnlyList<PhoneItem>> onBatch) => Task.Run(() =>
    {
        try
        {
            Source.Scan(batch =>
            {
                foreach (var it in batch) items[it.Id] = it;
                onBatch(batch);
            }, cts.Token);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Log.Write("사진 목록 읽기 실패: " + ex.Message); }
        finally { Done = true; }
    });

    /// <summary>격자용 썸네일. 디스크에 캐시해서 다음 연결 때는 바로 나온다.</summary>
    public byte[]? Thumbnail(int id)
    {
        var it = Get(id);
        if (it == null) return null;
        var cache = Path.Combine(thumbDir, Hash(it.Path + "|" + it.Size)[..20] + ".jpg");
        if (File.Exists(cache)) return File.ReadAllBytes(cache);

        byte[]? jpg = null;
        var small = Source.ReadThumbnail(it);
        if (small != null) jpg = Thumbnails.Resize(small, Thumbnails.GridSize) ?? small;
        if (jpg == null && !it.IsVideo && it.Size < 40_000_000)
            jpg = MediaTypes.NeedsConversion(it.Name) ? ViaTempFile(it, Thumbnails.GridSize) : Thumbnails.Resize(Read(it), Thumbnails.GridSize);
        if (jpg == null && it.IsVideo && Source is FakePhoneSource)
            jpg = Thumbnails.Shell(it.Path, Thumbnails.GridSize);
        if (jpg != null) { try { File.WriteAllBytes(cache, jpg); } catch { /* 캐시 실패 무시 */ } }
        return jpg;
    }

    /// <summary>미리보기용 큰 이미지. 브라우저가 못 그리는 형식(HEIC 등)은 변환.</summary>
    public (byte[]? Data, string Type) Full(int id)
    {
        var it = Get(id);
        if (it == null || it.IsVideo) return (null, "");
        if (MediaTypes.NeedsConversion(it.Name)) return (ViaTempFile(it, Thumbnails.PreviewSize), "image/jpeg");
        return (Read(it), MimeOf(it.Name));
    }

    /// <summary>동영상 재생: 임시 폴더로 받아서 Windows 기본 플레이어로 연다 (S7).</summary>
    public string DownloadToTemp(int id)
    {
        var it = Get(id) ?? throw new InvalidOperationException("사진을 찾을 수 없어요.");
        var dir = Path.Combine(Path.GetTempPath(), "PhotoTransfer");
        Directory.CreateDirectory(dir);
        var p = Path.Combine(dir, it.Name);
        if (!File.Exists(p) || new FileInfo(p).Length != it.Size)
            using (var fs = File.Create(p)) Source.Download(it, fs);
        return p;
    }

    byte[] Read(PhoneItem it)
    {
        using var ms = new MemoryStream();
        Source.Download(it, ms);
        return ms.ToArray();
    }

    byte[]? ViaTempFile(PhoneItem it, int max)
    {
        var tmp = Path.Combine(Path.GetTempPath(), "PhotoTransfer", "conv_" + Hash(it.Path)[..12] + Path.GetExtension(it.Name));
        Directory.CreateDirectory(Path.GetDirectoryName(tmp)!);
        try
        {
            using (var fs = File.Create(tmp)) Source.Download(it, fs);
            return Thumbnails.Shell(tmp, max);
        }
        catch { return null; }
        finally { try { File.Delete(tmp); } catch { } }
    }

    public static string MimeOf(string name) => Path.GetExtension(name).ToLowerInvariant() switch
    {
        ".png" => "image/png",
        ".gif" => "image/gif",
        ".webp" => "image/webp",
        ".bmp" => "image/bmp",
        _ => "image/jpeg",
    };

    static string Hash(string s) => Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(s)));

    public void Dispose() { cts.Cancel(); }
}
