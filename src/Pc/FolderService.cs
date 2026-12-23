using PhotoTransfer.Media;

namespace PhotoTransfer.Pc;

public sealed record Crumb(string Name, string Path);
public sealed record FolderEntry(string Name, string Path, int Folders, int Photos, string Icon);

/// <summary>PC 쪽 폴더 (T1~T10). 경로는 항상 실제 Windows 전체 경로.</summary>
public static class FolderService
{
    /// <summary>폴더 고르기 맨 위 단계: 사진 · 바탕 화면 · 문서 · 드라이브들 (T4).</summary>
    public static List<FolderEntry> Roots()
    {
        var list = new List<FolderEntry>();
        foreach (var (name, path, icon) in KnownRoots())
            if (Directory.Exists(path)) list.Add(Entry(name, path, icon));
        foreach (var d in DriveInfo.GetDrives())
        {
            if (!d.IsReady || d.DriveType is not (DriveType.Fixed or DriveType.Removable)) continue;
            list.Add(Entry(DriveName(d.Name), d.RootDirectory.FullName, "💽"));
        }
        return list;
    }

    static IEnumerable<(string Name, string Path, string Icon)> KnownRoots()
    {
        yield return ("사진", Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "🖼️");
        yield return ("바탕 화면", Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "🖥️");
        yield return ("문서", Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "📄");
    }

    static string DriveName(string root) => $"{root.TrimEnd('\\', ':')} 드라이브";

    /// <summary>경로를 화면에 보여줄 단계로 나눈다: 사진 › 아빠 사진. 알려진 폴더를 드라이브보다 먼저 맞춘다.</summary>
    public static List<Crumb> Crumbs(string path)
    {
        path = Normalize(path);
        foreach (var (name, root, _) in KnownRoots())
        {
            if (string.IsNullOrEmpty(root)) continue;
            if (path.Equals(root, StringComparison.OrdinalIgnoreCase)
                || path.StartsWith(root.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase))
                return Build(name, root, path);
        }
        var driveRoot = Path.GetPathRoot(path) ?? path;
        return Build(DriveName(driveRoot), driveRoot, path);

        static List<Crumb> Build(string rootName, string root, string path)
        {
            var list = new List<Crumb> { new(rootName, root) };
            var cur = root;
            foreach (var seg in path[root.Length..].Split('\\', StringSplitOptions.RemoveEmptyEntries))
            {
                cur = Path.Combine(cur, seg);
                list.Add(new Crumb(seg, cur));
            }
            return list;
        }
    }

    public static string Display(string path) => string.Join(" › ", Crumbs(path).Select(c => c.Name));
    public static string Name(string path) => Crumbs(path)[^1].Name;

    public static List<FolderEntry> SubFolders(string path)
    {
        var list = new List<FolderEntry>();
        try
        {
            foreach (var d in new DirectoryInfo(path).EnumerateDirectories())
            {
                if ((d.Attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0) continue;
                list.Add(Entry(d.Name, d.FullName, "📁"));
            }
        }
        catch (Exception ex) { Log.Write($"폴더 목록 실패 {path}: {ex.Message}"); }
        return list.OrderBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    static FolderEntry Entry(string name, string path, string icon)
    {
        int folders = 0, photos = 0;
        try
        {
            foreach (var e in new DirectoryInfo(path).EnumerateFileSystemInfos().Take(2000))
            {
                if ((e.Attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0) continue;
                if (e is DirectoryInfo) folders++;
                else if (MediaTypes.IsMedia(e.Name)) photos++;
            }
        }
        catch { /* 접근 불가 폴더는 0으로 */ }
        return new FolderEntry(name, path, folders, photos, icon);
    }

    /// <summary>폴더 안의 사진·동영상 (하위 폴더는 보지 않음), 최신순 (T3).</summary>
    public static List<FileInfo> Media(string path)
    {
        try
        {
            return new DirectoryInfo(path).EnumerateFiles()
                .Where(f => MediaTypes.IsMedia(f.Name) && (f.Attributes & FileAttributes.Hidden) == 0)
                .OrderByDescending(f => f.LastWriteTime).ToList();
        }
        catch { return new(); }
    }

    static string Normalize(string p)
    {
        p = p.Trim().Trim('"').Replace('/', '\\');
        p = Environment.ExpandEnvironmentVariables(p);
        if (p.Length > 3) p = p.TrimEnd('\\');
        if (p.Length == 2 && p[1] == ':') p += "\\";
        return p;
    }

    /// <summary>
    /// T10: 붙여넣은 경로를 해석한다. 따옴표·슬래시·끝의 \ 정리. 없으면 어디까지 있고 무엇이 없는지 알려준다.
    /// </summary>
    public static (string? Path, string? Error) Resolve(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return (null, "");
        string p;
        try { p = Path.GetFullPath(Normalize(text)); }
        catch { return (null, "경로 모양이 올바르지 않아요. 다시 확인해 주세요."); }
        if (Directory.Exists(p)) return (p, null);
        if (File.Exists(p)) return (Path.GetDirectoryName(p), null);       // 파일 경로면 그 폴더로

        var root = Path.GetPathRoot(p);
        if (string.IsNullOrEmpty(root) || !Directory.Exists(root))
            return (null, "이 컴퓨터에서 그 경로를 찾을 수 없어요. 경로를 다시 확인해 주세요.");
        var cur = root;
        foreach (var seg in p[root.Length..].Split('\\', StringSplitOptions.RemoveEmptyEntries))
        {
            var next = Path.Combine(cur, seg);
            if (!Directory.Exists(next)) return (null, $"\"{Display(cur)}\" 안에 \"{seg}\" 폴더가 없어요.");
            cur = next;
        }
        return (null, "이 컴퓨터에서 그 경로를 찾을 수 없어요.");
    }

    static readonly string[] Reserved = ["CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"];

    /// <summary>T8 이름 검사. 문제없으면 null. 화면(JS)도 같은 규칙으로 미리 검사한다.</summary>
    public static string? NameProblem(string parent, string raw)
    {
        var name = raw.Trim();
        if (name.Length == 0) return "";
        if (name.IndexOfAny(['\\', '/', ':', '*', '?', '"', '<', '>', '|']) >= 0) return "이름에 \\ / : * ? \" < > | 는 쓸 수 없어요.";
        if (name.EndsWith('.')) return "이름 끝에 점(.)은 쓸 수 없어요.";
        if (Reserved.Contains(name.Split('.')[0].ToUpperInvariant())) return "이 이름은 Windows에서 쓸 수 없어요. 다른 이름을 적어 주세요.";
        if (name.Length > 80) return "이름이 너무 길어요. 조금 줄여 주세요.";
        if (Directory.Exists(Path.Combine(parent, name)) || File.Exists(Path.Combine(parent, name)))
            return $"이미 \"{name}\" 폴더가 있어요. 다른 이름을 적어 주세요.";
        return null;
    }

    /// <summary>T8: [만들기]를 누르는 순간 실제로 만든다.</summary>
    public static (string? Path, string? Error) CreateFolder(string parent, string raw)
    {
        var problem = NameProblem(parent, raw);
        if (problem != null) return (null, problem == "" ? "이름을 적어 주세요." : problem);
        try
        {
            var p = Path.Combine(parent, raw.Trim());
            Directory.CreateDirectory(p);
            return (p, null);
        }
        catch (Exception ex)
        {
            Log.Write($"폴더 만들기 실패 {parent}\\{raw}: {ex.Message}");
            return (null, "폴더를 만들 수 없어요. 이 위치에는 만들 수 없을 수도 있어요.");
        }
    }
}
