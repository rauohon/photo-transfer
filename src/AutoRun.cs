using Microsoft.Win32;

namespace PhotoTransfer;

/// <summary>Windows 시작할 때 자동 실행 (E1). 지금 실행 중인 exe의 위치를 등록한다.</summary>
public static class AutoRun
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string RunName = "PhotoTransfer";

    /// <summary>시험(--fake, --shot)에서는 이 값만 바꾸고 실제 등록은 건드리지 않는다.</summary>
    static bool? simulated;
    public static void Simulate() => simulated = false;

    public static bool IsOn()
    {
        if (simulated is bool s) return s;
        using var k = Registry.CurrentUser.OpenSubKey(RunKey);
        return k?.GetValue(RunName) is string;
    }

    public static void Set(bool on)
    {
        if (simulated != null) { simulated = on; return; }
        using var k = Registry.CurrentUser.CreateSubKey(RunKey);
        if (on) k.SetValue(RunName, $"\"{Environment.ProcessPath}\"");
        else k.DeleteValue(RunName, false);
    }

    /// <summary>E15: 꺼져 있으면 실행할 때마다 묻는다. "다시 묻지 않음"을 체크했으면 묻지 않는다. zip 안에서 바로 연 임시 파일이면 묻지 않는다(곧 지워질 위치라서).</summary>
    public static bool ShouldAsk(bool dontAsk, bool isOn, string? exe, string tempDir) =>
        !dontAsk && !isOn && exe != null
        && !Path.GetFullPath(exe).StartsWith(Path.GetFullPath(tempDir), StringComparison.OrdinalIgnoreCase);
}

/// <summary>E15: 자동 실행을 켤지 묻는 창. 답(✕로 닫으면 null)과 "다시 묻지 않음" 체크를 돌려준다.</summary>
public sealed class AutoRunPrompt : Form
{
    public Button Yes { get; }
    public Button No { get; }
    public CheckBox DontAsk { get; }
    bool? answer;

    public AutoRunPrompt(Action<bool?, bool> onClosed)
    {
        Text = "사진 옮기기";
        Font = new Font("Malgun Gothic", 13f);
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoSize = true; AutoSizeMode = AutoSizeMode.GrowAndShrink;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        TopMost = true;                                      // 폰을 꽂아 큰 창이 떠도 가려지지 않게
        BackColor = Color.White;
        Icon = AppIcon.Create();

        Yes = MakeButton("예, 자동으로 실행", Color.FromArgb(31, 111, 235), Color.White);
        No = MakeButton("아니요", Color.FromArgb(233, 236, 240), Color.FromArgb(31, 35, 40));
        Yes.Click += (_, _) => { answer = true; Close(); };
        No.Click += (_, _) => { answer = false; Close(); };
        DontAsk = new CheckBox { Text = "다시 묻지 않음", AutoSize = true, Margin = new Padding(2, 16, 0, 0), ForeColor = Color.FromArgb(31, 35, 40) };
        FormClosed += (_, _) => onClosed(answer, DontAsk.Checked);

        var buttons = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 20, 0, 0) };
        buttons.Controls.Add(Yes); buttons.Controls.Add(No);

        var box = new TableLayoutPanel { AutoSize = true, ColumnCount = 1, Padding = new Padding(28, 24, 28, 24) };
        box.Controls.Add(MakeLabel("PC를 켤 때 자동으로 실행할까요?", new Font("Malgun Gothic", 18f, FontStyle.Bold), 0));
        box.Controls.Add(MakeLabel("켜 두면 폰을 USB로 꽂을 때마다 사진 창이 저절로 떠요.\n평소에는 화면 오른쪽 아래 시계 옆에 사진기 아이콘으로 있어요.", Font, 14));
        box.Controls.Add(MakeLabel("나중에 바꾸려면 사진 창 위쪽의 [⚙ 설정]을 누르세요.\n이 프로그램 파일을 다른 곳으로 옮기면 다시 켜야 해요.", new Font("Malgun Gothic", 11f), 12, Color.FromArgb(95, 104, 115)));
        box.Controls.Add(buttons);
        box.Controls.Add(DontAsk);
        Controls.Add(box);
    }

    static Label MakeLabel(string text, Font font, int top, Color? color = null) =>
        new() { Text = text, Font = font, AutoSize = true, Margin = new Padding(0, top, 0, 0), ForeColor = color ?? Color.FromArgb(31, 35, 40) };

    static Button MakeButton(string text, Color back, Color fore)
    {
        var b = new Button
        {
            Text = text, AutoSize = true, Padding = new Padding(18, 8, 18, 8), Margin = new Padding(0, 0, 12, 0),
            FlatStyle = FlatStyle.Flat, BackColor = back, ForeColor = fore, Font = new Font("Malgun Gothic", 14f, FontStyle.Bold),
        };
        b.FlatAppearance.BorderSize = 0;
        return b;
    }

    /// <summary>--shot --scene autorun: 화면 확인용.</summary>
    public static void Capture(string png)
    {
        using var f = new AutoRunPrompt((_, _) => { });
        f.Show();
        Application.DoEvents();
        using var bmp = new Bitmap(f.Width, f.Height);
        f.DrawToBitmap(bmp, new Rectangle(Point.Empty, f.Size));
        bmp.Save(png);
    }
}
