using System.Diagnostics;
using System.Runtime.InteropServices;

namespace PhotoTransfer.Pc;

/// <summary>M6: 탐색기로 폴더를 열고, 방금 저장한 파일들을 선택해 그 자리로 스크롤한다.</summary>
public static class Explorer
{
    public static void Open(string folder, IReadOnlyList<string> names)
    {
        var files = names.Select(n => Path.Combine(folder, Path.GetFileName(n))).Where(File.Exists).ToList();
        if (files.Count == 0) { OpenPlain(folder); return; }
        // 셸 API는 STA에서 부른다. 탐색기가 뜰 때까지 기다릴 수 있어 화면 스레드와 나눈다.
        var t = new Thread(() =>
        {
            try { Select(folder, files); }
            catch (Exception ex)
            {
                Log.Write($"파일을 선택해 폴더 열기 실패 {folder}: {ex.Message}");
                try { OpenPlain(folder); } catch (Exception ex2) { Log.Write($"폴더 열기 실패 {folder}: {ex2.Message}"); }
            }
        }) { IsBackground = true };
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
    }

    static void OpenPlain(string folder) =>
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{folder}\"") { UseShellExecute = true });

    static void Select(string folder, List<string> files)
    {
        var dir = IntPtr.Zero;
        var items = new List<IntPtr>();
        try
        {
            dir = ILCreateFromPathW(folder);
            if (dir == IntPtr.Zero) throw new IOException("폴더를 찾지 못함");
            foreach (var f in files)
            {
                var p = ILCreateFromPathW(f);
                if (p != IntPtr.Zero) items.Add(p);
            }
            // 항목이 0개면 이 API는 폴더 대신 그 위 폴더를 연다
            if (items.Count == 0) throw new IOException("파일을 찾지 못함");
            var children = items.Select(ILFindLastID).ToArray();
            AllowSetForegroundWindow(-1);                    // 탐색기 창이 우리 창 뒤에 숨지 않게
            Marshal.ThrowExceptionForHR(SHOpenFolderAndSelectItems(dir, (uint)children.Length, children, 0));
        }
        finally
        {
            foreach (var p in items) ILFree(p);
            if (dir != IntPtr.Zero) ILFree(dir);
        }
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern IntPtr ILCreateFromPathW(string path);
    [DllImport("shell32.dll")] static extern IntPtr ILFindLastID(IntPtr pidl);
    [DllImport("shell32.dll")] static extern void ILFree(IntPtr pidl);
    [DllImport("shell32.dll")] static extern int SHOpenFolderAndSelectItems(IntPtr folder, uint count, IntPtr[] items, uint flags);
    [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int pid);
}
