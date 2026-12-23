namespace PhotoTransfer.Media;

public enum MediaKind { Camera, Kakao, Screenshot, Video, Other }

/// <summary>폰에 있는 사진/동영상 하나.</summary>
public sealed class PhoneItem
{
    public required int Id { get; init; }
    public required string Name { get; init; }
    /// <summary>소스 안에서의 전체 경로 (MTP 경로 또는 가짜 폰의 실제 파일 경로).</summary>
    public required string Path { get; init; }
    public required DateTime Taken { get; init; }
    public required long Size { get; init; }
    public required MediaKind Kind { get; init; }
    public bool IsVideo { get; init; }
}

public static class MediaTypes
{
    static readonly HashSet<string> Images = new(StringComparer.OrdinalIgnoreCase)
        { ".jpg", ".jpeg", ".png", ".heic", ".heif", ".webp", ".gif", ".bmp", ".dng" };
    static readonly HashSet<string> Videos = new(StringComparer.OrdinalIgnoreCase)
        { ".mp4", ".mov", ".3gp", ".mkv", ".webm", ".avi", ".m4v" };

    public static bool IsImage(string name) => Images.Contains(System.IO.Path.GetExtension(name));
    public static bool IsVideo(string name) => Videos.Contains(System.IO.Path.GetExtension(name));
    public static bool IsMedia(string name) => IsImage(name) || IsVideo(name);

    /// <summary>브라우저(WebView2)가 바로 그릴 수 없는 형식 — 미리보기 때 변환이 필요.</summary>
    public static bool NeedsConversion(string name)
    {
        var ext = System.IO.Path.GetExtension(name).ToLowerInvariant();
        return ext is ".heic" or ".heif" or ".dng";
    }

    /// <summary>S1/S4: 경로로 종류를 나눈다. 동영상은 어디 있든 동영상.</summary>
    public static MediaKind Classify(string fullPath, string name)
    {
        if (IsVideo(name)) return MediaKind.Video;
        var p = fullPath.Replace('\\', '/').ToLowerInvariant();
        if (p.Contains("screenshot") || p.Contains("스크린샷")) return MediaKind.Screenshot;
        if (p.Contains("kakaotalk")) return MediaKind.Kakao;
        if (p.Contains("/dcim/")) return MediaKind.Camera;
        return MediaKind.Other;
    }

    /// <summary>S1: 앱 내부 캐시 등 사진이 아닌 곳은 건너뛴다. 이름은 폴더 이름 하나.</summary>
    public static bool SkipDirectory(string dirName, string parentPath)
    {
        if (dirName.StartsWith('.')) return true;                         // .thumbnails, .Trash 등
        var parent = parentPath.Replace('\\', '/').TrimEnd('/').ToLowerInvariant();
        if (parent.EndsWith("/android") && (dirName.Equals("data", StringComparison.OrdinalIgnoreCase)
                                          || dirName.Equals("obb", StringComparison.OrdinalIgnoreCase)))
            return true;
        return false;
    }

    /// <summary>검사 순서: 카메라 사진이 먼저 보이도록 (S2).</summary>
    public static int Priority(string dirName) => dirName.ToLowerInvariant() switch
    {
        "dcim" => 0,
        "pictures" => 1,
        "movies" => 2,
        "download" => 3,
        "android" => 9,
        _ => 5,
    };

    /// <summary>파일 이름의 날짜(20261215_143012 등)를 읽는다. 없으면 null.</summary>
    public static DateTime? DateFromName(string name)
    {
        var m = System.Text.RegularExpressions.Regex.Match(name, @"(20\d{2})(\d{2})(\d{2})[_-]?(\d{2})(\d{2})(\d{2})");
        if (!m.Success) return null;
        try
        {
            return new DateTime(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), int.Parse(m.Groups[3].Value),
                                int.Parse(m.Groups[4].Value), int.Parse(m.Groups[5].Value), int.Parse(m.Groups[6].Value));
        }
        catch (ArgumentOutOfRangeException) { return null; }
    }
}
