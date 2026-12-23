namespace PhotoTransfer;

/// <summary>%LOCALAPPDATA%\PhotoTransfer\log.txt 에 남긴다. 실기기 확인(V1~V4) 때 이 파일을 본다.</summary>
public static class Log
{
    static readonly object gate = new();
    public static string Dir { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PhotoTransfer");
    public static string FilePath => Path.Combine(Dir, "log.txt");

    public static void Write(string msg)
    {
        try
        {
            lock (gate)
            {
                Directory.CreateDirectory(Dir);
                var fi = new FileInfo(FilePath);
                if (fi.Exists && fi.Length > 2_000_000) fi.Delete();
                File.AppendAllText(FilePath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {msg}{Environment.NewLine}");
            }
        }
        catch { /* 기록 실패는 무시 */ }
    }
}
