# 트레이 상주·자동 창 띄우기(E1) 시험. 가짜 폰 폴더의 UNPLUGGED 파일로 꽂기/빼기를 흉내 낸다.
#   powershell -ExecutionPolicy Bypass -File tray-test.ps1 -Data <make-fake-phone 출력 폴더> -Shots <캡처 폴더>
param(
    [Parameter(Mandatory = $true)][string]$Data,
    [Parameter(Mandatory = $true)][string]$Shots,
    [string]$Exe = ''
)
$ErrorActionPreference = 'Stop'
if (-not $Exe) { $Exe = Join-Path (Split-Path -Parent $MyInvocation.MyCommand.Path) '..\src\bin\Debug\net10.0-windows\PhotoTransfer.exe' }
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
Add-Type @'
using System; using System.Runtime.InteropServices; using System.Text;
public static class W {
  public delegate bool EnumProc(IntPtr h, IntPtr l);
  [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc f, IntPtr l);
  [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
  [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
  public static IntPtr Find(uint pid, string title) {
    IntPtr found = IntPtr.Zero;
    EnumWindows((h, l) => { uint p; GetWindowThreadProcessId(h, out p);
      var sb = new StringBuilder(256); GetWindowText(h, sb, 256);
      if (p == pid && sb.ToString() == title) { found = h; return false; } return true; }, IntPtr.Zero);
    return found;
  }
}
'@

New-Item -ItemType Directory -Force $Shots | Out-Null
$phone = Join-Path $Data 'phone'
$unplug = Join-Path $phone 'UNPLUGGED'
$settings = Join-Path $Data 'settings.json'
$results = @()
function Check([string]$name, [bool]$ok) { $script:results += [pscustomobject]@{ 단계 = $name; 결과 = $(if ($ok) { '통과' } else { '실패' }) } }
function Visible { $h = [W]::Find([uint32]$proc.Id, '사진 옮기기'); return ($h -ne [IntPtr]::Zero) -and [W]::IsWindowVisible($h) }
function Shot([string]$name) {
    try {
        $b = [System.Windows.Forms.SystemInformation]::VirtualScreen
        $bmp = New-Object System.Drawing.Bitmap $b.Width, $b.Height
        $g = [System.Drawing.Graphics]::FromImage($bmp); $g.CopyFromScreen($b.Left, $b.Top, 0, 0, $bmp.Size); $g.Dispose()
        $small = New-Object System.Drawing.Bitmap $bmp, ([int]($b.Width / 2)), ([int]($b.Height / 2))
        $small.Save((Join-Path $Shots "$name.png")); $small.Dispose(); $bmp.Dispose()
    } catch { "  (화면 캡처 안 됨: $($_.Exception.Message))" }
}

Get-Process PhotoTransfer -ErrorAction SilentlyContinue | Stop-Process -Force
New-Item -ItemType File -Force $unplug | Out-Null

# 1. 폰 없이 시작 → 트레이에만 있고 창은 안 뜸
$proc = Start-Process $Exe -ArgumentList @('--fake', "`"$phone`"", '--settings', "`"$settings`"") -PassThru
Start-Sleep 5
Check '1. 폰 없이 시작하면 창이 안 뜸 (트레이에만)' ((-not $proc.HasExited) -and -not (Visible))

# 2. 폰 꽂기 → 창이 저절로 뜸
Remove-Item $unplug
Start-Sleep 5
Check '2. 폰을 꽂으면 창이 저절로 뜸' (Visible)
Shot '2-plugged'

# 3. ✕(창 닫기) → 프로그램은 트레이에 남음
$h = [W]::Find([uint32]$proc.Id, '사진 옮기기')
[W]::PostMessage($h, 0x0112, [IntPtr]0xF060, [IntPtr]::Zero) | Out-Null   # SC_CLOSE = Alt+F4·작업 표시줄 '창 닫기' (WM_CLOSE는 작업 관리자 종료로 취급됨)
Start-Sleep 2
Check '3. 창을 닫아도(Alt+F4) 프로그램은 트레이에 남음' ((-not $proc.HasExited) -and -not (Visible))

# 4. 프로그램을 한 번 더 실행 → 새로 뜨지 않고 기존 창이 나타남
$second = Start-Process $Exe -ArgumentList @('--fake', "`"$phone`"", '--settings', "`"$settings`"") -PassThru
Start-Sleep 4
Check '4. 두 번 실행하면 기존 창이 나타나고 두 번째는 바로 끝남' ($second.HasExited -and (Visible) -and (@(Get-Process PhotoTransfer).Count -eq 1))

# 5. 폰 빼기 → 창은 그대로, "연결해 주세요" 화면
New-Item -ItemType File -Force $unplug | Out-Null
Start-Sleep 5
Check '5. 폰을 빼도 프로그램은 계속 돎' (-not $proc.HasExited)
Shot '5-unplugged'

# 6. 창 닫고 다시 꽂기 → 다시 뜸
$h = [W]::Find([uint32]$proc.Id, '사진 옮기기')
[W]::PostMessage($h, 0x0112, [IntPtr]0xF060, [IntPtr]::Zero) | Out-Null   # SC_CLOSE (Alt+F4·작업 표시줄 '창 닫기'와 같음)
Start-Sleep 2
Check '6a. 다시 닫아도 트레이에 남음' ((-not $proc.HasExited) -and -not (Visible))
Remove-Item $unplug
Start-Sleep 5
Check '6. 창을 닫은 뒤 다시 꽂으면 또 뜸' (Visible)

if (-not $proc.HasExited) { Stop-Process -Id $proc.Id -Force }
Start-Sleep 1
$results | Format-Table -AutoSize | Out-String -Width 200
