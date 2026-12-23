using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using PhotoTransfer.Media;

namespace PhotoTransfer.Pc;

/// <summary>썸네일·미리보기 이미지 만들기. 사진은 System.Drawing, 동영상·HEIC는 Windows 탐색기 썸네일.</summary>
public static class Thumbnails
{
    public const int GridSize = 400;
    public const int PreviewSize = 1600;

    /// <summary>이미지 바이트를 긴 변 max 픽셀로 줄인 JPEG로. EXIF 회전 반영. 실패하면 null.</summary>
    public static byte[]? Resize(byte[] data, int max)
    {
        try
        {
            using var ms = new MemoryStream(data);
            using var img = Image.FromStream(ms, useEmbeddedColorManagement: false, validateImageData: false);
            return Resize(img, max);
        }
        catch { return null; }
    }

    /// <summary>
    /// PC 파일 썸네일. 동영상과 클라우드 전용 파일(OneDrive "온라인 전용")은 Windows 썸네일만 쓴다:
    /// 직접 읽으면 OneDrive가 원본을 통째로 내려받고, Windows는 썸네일이 없을 때 플레이어 아이콘을 준다.
    /// </summary>
    public static byte[]? PcThumb(string path, int max)
    {
        if (MediaTypes.IsVideo(path) || IsCloudOnly(path)) return Shell(path, max);
        return ResizeFile(path, max);
    }

    /// <summary>OneDrive 등 "온라인 전용" 파일: 내용을 읽으면 내려받기가 일어난다.</summary>
    public static bool IsCloudOnly(string path)
    {
        try
        {
            const FileAttributes RecallOnOpen = (FileAttributes)0x40000, RecallOnDataAccess = (FileAttributes)0x400000;
            var a = File.GetAttributes(path);
            return (a & (FileAttributes.Offline | RecallOnOpen | RecallOnDataAccess)) != 0;
        }
        catch { return false; }
    }

    public static byte[]? ResizeFile(string path, int max)
    {
        try
        {
            using var fs = File.OpenRead(path);
            using var img = Image.FromStream(fs, false, false);
            return Resize(img, max);
        }
        catch { return Shell(path, max); }                 // System.Drawing이 못 읽는 형식은 탐색기에게
    }

    static byte[] Resize(Image img, int max)
    {
        ApplyOrientation(img);
        var scale = Math.Min(1.0, (double)max / Math.Max(img.Width, img.Height));
        var w = Math.Max(1, (int)(img.Width * scale));
        var h = Math.Max(1, (int)(img.Height * scale));
        using var bmp = new Bitmap(w, h);
        using (var g = Graphics.FromImage(bmp))
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.CompositingQuality = CompositingQuality.HighQuality;
            g.Clear(Color.White);
            g.DrawImage(img, 0, 0, w, h);
        }
        return Jpeg(bmp);
    }

    static void ApplyOrientation(Image img)
    {
        const int OrientationId = 0x0112;
        if (!img.PropertyIdList.Contains(OrientationId)) return;
        var v = img.GetPropertyItem(OrientationId)?.Value;
        if (v == null || v.Length == 0) return;
        var flip = v[0] switch
        {
            2 => RotateFlipType.RotateNoneFlipX,
            3 => RotateFlipType.Rotate180FlipNone,
            4 => RotateFlipType.Rotate180FlipX,
            5 => RotateFlipType.Rotate90FlipX,
            6 => RotateFlipType.Rotate90FlipNone,
            7 => RotateFlipType.Rotate270FlipX,
            8 => RotateFlipType.Rotate270FlipNone,
            _ => RotateFlipType.RotateNoneFlipNone,
        };
        if (flip != RotateFlipType.RotateNoneFlipNone) img.RotateFlip(flip);
    }

    static byte[] Jpeg(Bitmap bmp)
    {
        var codec = ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid);
        using var p = new EncoderParameters(1);
        p.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 85L);
        using var ms = new MemoryStream();
        bmp.Save(ms, codec, p);
        return ms.ToArray();
    }

    // ---------- Windows 탐색기 썸네일 (동영상, HEIC 등) ----------

    [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellItemImageFactory
    {
        [PreserveSig] int GetImage(NativeSize size, int flags, out IntPtr phbm);
    }

    [StructLayout(LayoutKind.Sequential)]
    struct NativeSize { public int cx, cy; }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    static extern void SHCreateItemFromParsingName(string path, IntPtr pbc,
        [MarshalAs(UnmanagedType.LPStruct)] Guid riid, [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory ppv);

    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr h);

    /// <summary>탐색기 썸네일은 STA 스레드 하나에서 차례로 만든다.</summary>
    const int ExtractionPending = unchecked((int)0x8004B205);   // WTS_E_EXTRACTIONPENDING: "가져오는 중, 나중에 다시"

    /// <summary>
    /// Windows(탐색기) 썸네일. OneDrive 온라인 전용 파일은 처음엔 "가져오는 중"이라 답하므로
    /// 잠깐씩 기다리며 다시 묻는다. 기다리는 동안 셸 스레드는 다른 요청을 처리한다.
    /// </summary>
    public static byte[]? Shell(string path, int max)
    {
        for (var attempt = 0; ; attempt++)
        {
            var (data, hr) = Sta.Run(() => ShellCore(path, max));
            if (data != null || hr != ExtractionPending || attempt >= 12) return data;
            Thread.Sleep(500);                                          // 최대 약 6초
        }
    }

    static (byte[]? Data, int Hr) ShellCore(string path, int max)
    {
        try
        {
            SHCreateItemFromParsingName(path, IntPtr.Zero, typeof(IShellItemImageFactory).GUID, out var f);
            // ThumbnailOnly: 썸네일이 없으면 아이콘(플레이어 로고 등) 대신 실패 → 화면이 🎬 칸을 보여준다
            const int BiggerSizeOk = 0x1, ThumbnailOnly = 0x8;
            var hr = f.GetImage(new NativeSize { cx = max, cy = max }, BiggerSizeOk | ThumbnailOnly, out var hbm);
            if (hr != 0 || hbm == IntPtr.Zero) return (null, hr);
            try
            {
                using var bmp = Image.FromHbitmap(hbm);
                return (Resize(bmp, max), 0);
            }
            finally { DeleteObject(hbm); }
        }
        catch (Exception ex) { return (null, ex.HResult); }
    }

    static class Sta
    {
        static readonly System.Collections.Concurrent.BlockingCollection<Action> queue = new();
        static Sta()
        {
            var t = new Thread(() => { foreach (var a in queue.GetConsumingEnumerable()) a(); }) { IsBackground = true, Name = "ShellThumbs" };
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
        }
        public static T Run<T>(Func<T> f)
        {
            var tcs = new TaskCompletionSource<T>();
            queue.Add(() => { try { tcs.SetResult(f()); } catch (Exception ex) { tcs.SetException(ex); } });
            return tcs.Task.GetAwaiter().GetResult();
        }
    }
}
