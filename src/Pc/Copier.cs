using PhotoTransfer.Media;

namespace PhotoTransfer.Pc;

/// <param name="Files">폴더에서 짚어 줄 파일 이름: 새로 저장한 것, 하나도 없으면 이미 있던 것 (M6)</param>
public sealed record CopyResult(int Saved, int Skipped, int Failed, string? FirstError, IReadOnlyList<string> Files);

/// <summary>M1: 항상 복사. M4: 같은 이름 + 같은 크기면 건너뜀.</summary>
public static class Copier
{
    public static CopyResult Copy(IPhoneSource src, IReadOnlyList<PhoneItem> items, string destDir,
                                  Action<int, int, string> progress, CancellationToken ct)
    {
        int saved = 0, skipped = 0, failed = 0;
        string? firstError = null;
        List<string> savedNames = [], existing = [];
        Directory.CreateDirectory(destDir);
        for (var i = 0; i < items.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var it = items[i];
            progress(i, items.Count, it.Name);
            string? part = null;
            try
            {
                var (dest, same) = FindDest(Path.Combine(destDir, it.Name), it.Size);
                if (same) { skipped++; existing.Add(Path.GetFileName(dest)); continue; }
                part = dest + ".part";
                using (var fs = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None))
                    src.Download(it, fs);
                File.Move(part, dest);
                if (it.Taken > DateTime.MinValue) File.SetLastWriteTime(dest, it.Taken);
                saved++;
                savedNames.Add(Path.GetFileName(dest));
            }
            catch (Exception ex)
            {
                failed++;
                firstError ??= ex.Message;
                Log.Write($"복사 실패 {it.Path} → {destDir}: {ex.Message}");
                try { if (part != null) File.Delete(part); } catch { /* 무시 */ }
            }
        }
        progress(items.Count, items.Count, "");
        return new CopyResult(saved, skipped, failed, firstError, savedNames.Count > 0 ? savedNames : existing);
    }

    /// <summary>
    /// 저장할 경로. 이름만 같고 다른 사진이 있으면 "이름 (1).jpg", "이름 (2).jpg"…로 비켜 간다.
    /// 비켜 간 이름까지 보면서 크기가 같은 파일이 이미 있으면 그 경로와 Same = true (M4: 건너뜀).
    /// </summary>
    static (string Path, bool Same) FindDest(string path, long size)
    {
        var dir = Path.GetDirectoryName(path)!;
        var stem = Path.GetFileNameWithoutExtension(path);
        var ext = Path.GetExtension(path);
        var p = path;
        for (var n = 1; File.Exists(p); n++)
        {
            if (new FileInfo(p).Length == size) return (p, true);
            p = Path.Combine(dir, $"{stem} ({n}){ext}");
        }
        return (p, false);
    }
}
