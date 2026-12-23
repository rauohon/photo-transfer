# 테스트용 가짜 폰 + PC 폴더 + 설정 파일을 만든다.
#   powershell -ExecutionPolicy Bypass -File make-fake-phone.ps1 -Out <폴더>
# 만들어지는 것
#   <Out>\phone\        가짜 폰 (DCIM\Camera, Pictures\Screenshots, Pictures\KakaoTalk, Download, 동영상, 앱 캐시)
#   <Out>\pc\           PC 쪽 폴더 (아빠 사진 = 11월 사진 일부가 이미 들어 있음 → 중복 건너뛰기 확인)
#   <Out>\settings.json 가짜 폰의 즐겨찾기·마지막 폴더
param([Parameter(Mandatory = $true)][string]$Out)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

if (Test-Path $Out) { Remove-Item -Recurse -Force $Out }
$phone = Join-Path $Out 'phone'
$pc = Join-Path $Out 'pc'
$dirs = @('DCIM\Camera', 'Pictures\Screenshots', 'Pictures\KakaoTalk', 'Download', 'Android\data\com.example\cache', '.thumbnails')
foreach ($d in $dirs) { New-Item -ItemType Directory -Force (Join-Path $phone $d) | Out-Null }
foreach ($d in @('아빠 사진', '가족 여행', '손주', '2025 제주도', '카톡에서 받은 사진')) { New-Item -ItemType Directory -Force (Join-Path $pc $d) | Out-Null }
Set-Content -Path (Join-Path $phone 'device.txt') -Value 'Galaxy S24 (테스트)' -Encoding UTF8

$jpeg = [System.Drawing.Imaging.ImageCodecInfo]::GetImageEncoders() | Where-Object { $_.MimeType -eq 'image/jpeg' }
$ep = New-Object System.Drawing.Imaging.EncoderParameters 1
$ep.Param[0] = New-Object System.Drawing.Imaging.EncoderParameter ([System.Drawing.Imaging.Encoder]::Quality), 85L
$scenes = @('꽃', '아기', '산', '국수', '노을', '강아지', '생일', '나무', '바다', '가족', '딸기', '자동차', '성당', '물고기', '단풍', '커피')

function New-Photo([string]$path, [datetime]$when, [int]$n, [string]$label, [int]$w = 1600, [int]$h = 1200, [string]$fmt = 'jpg') {
    $bmp = New-Object System.Drawing.Bitmap $w, $h
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'; $g.TextRenderingHint = 'AntiAlias'
    $hue = ($n * 47) % 360
    $c1 = [System.Drawing.Color]::FromArgb(255, [int](128 + 127 * [math]::Sin($hue * 0.0174)), [int](128 + 127 * [math]::Sin(($hue + 120) * 0.0174)), [int](128 + 127 * [math]::Sin(($hue + 240) * 0.0174)))
    $c2 = [System.Drawing.Color]::FromArgb(255, [int]($c1.R * 0.55), [int]($c1.G * 0.55), [int]($c1.B * 0.55))
    $rect = New-Object System.Drawing.Rectangle 0, 0, $w, $h
    $brush = New-Object System.Drawing.Drawing2D.LinearGradientBrush $rect, $c1, $c2, 45
    $g.FillRectangle($brush, $rect)
    $white = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(220, 255, 255, 255))
    $g.FillEllipse($white, [int]($w * 0.3), [int]($h * 0.18), [int]($w * 0.4), [int]($w * 0.4))
    $f1 = New-Object System.Drawing.Font 'Malgun Gothic', ([float]($h / 9)), ([System.Drawing.FontStyle]::Bold)
    $f2 = New-Object System.Drawing.Font 'Malgun Gothic', ([float]($h / 18))
    $dark = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(230, 30, 35, 45))
    $sf = New-Object System.Drawing.StringFormat; $sf.Alignment = 'Center'
    $g.DrawString($label, $f1, $dark, [float]($w / 2), [float]($h * 0.33), $sf)
    $g.DrawString(('{0:M월 d일 HH:mm}  #{1}' -f $when, $n), $f2, $white, [float]($w / 2), [float]($h * 0.8), $sf)
    $g.Dispose()
    if ($fmt -eq 'png') { $bmp.Save($path, [System.Drawing.Imaging.ImageFormat]::Png) } else { $bmp.Save($path, $jpeg, $ep) }
    $bmp.Dispose()
    (Get-Item $path).LastWriteTime = $when
}

$today = (Get-Date).Date
# (며칠 전, 장수)
$days = @(@(0, 6), @(1, 9), @(3, 4), @(7, 7), @(15, 5), @(22, 8), @(43, 4))
$n = 0
$all = @()
foreach ($d in $days) {
    for ($i = 0; $i -lt $d[1]; $i++) {
        $n++
        $when = $today.AddDays(-$d[0]).AddHours(9 + (($n * 5) % 12)).AddMinutes(($n * 17) % 60)
        $r = $n % 9
        if ($r -eq 4) {
            $name = 'Screenshot_{0:yyyyMMdd_HHmmss}_Gallery.png' -f $when
            $p = Join-Path $phone "Pictures\Screenshots\$name"
            New-Photo $p $when $n '스크린샷' 1080 2340 'png'
        } elseif ($r -eq 2 -or $r -eq 7) {
            $name = 'KakaoTalk_{0:yyyyMMdd_HHmmssfff}.jpg' -f $when
            $p = Join-Path $phone "Pictures\KakaoTalk\$name"
            New-Photo $p $when $n ('카톡 ' + $scenes[$n % $scenes.Count])
        } elseif ($r -eq 8) {
            $name = '{0:yyyyMMdd_HHmmss}.mp4' -f $when
            $p = Join-Path $phone "DCIM\Camera\$name"
            $bytes = New-Object byte[] (2MB + $n * 1000); (New-Object Random $n).NextBytes($bytes)
            [IO.File]::WriteAllBytes($p, $bytes); (Get-Item $p).LastWriteTime = $when
        } elseif ($n % 13 -eq 0) {
            $name = 'download_{0}.jpg' -f $n
            $p = Join-Path $phone "Download\$name"
            New-Photo $p $when $n '다운로드'
        } else {
            $name = '{0:yyyyMMdd_HHmmss}.jpg' -f $when
            $p = Join-Path $phone "DCIM\Camera\$name"
            New-Photo $p $when $n $scenes[$n % $scenes.Count]
        }
        $all += [pscustomobject]@{ Path = $p; When = $when; Days = $d[0] }
    }
}
# 건너뛰어야 하는 곳 (S1): 앱 캐시, 숨김 썸네일 폴더
New-Photo (Join-Path $phone 'Android\data\com.example\cache\cache_1.jpg') $today 999 '앱 캐시 (보이면 안 됨)' 400 300
New-Photo (Join-Path $phone '.thumbnails\thumb_1.jpg') $today 998 '썸네일 (보이면 안 됨)' 400 300

# PC "아빠 사진": 2주 넘은 사진은 이미 옮겨 둔 상태 (M4 중복 건너뛰기)
foreach ($x in $all | Where-Object { $_.Days -ge 15 -and $_.Path -notlike '*.mp4' }) {
    Copy-Item $x.Path (Join-Path $pc '아빠 사진') -Force
}
# 가족 여행: 몇 장
$k = 0
foreach ($x in $all | Where-Object { $_.Path -like '*DCIM*.jpg' } | Select-Object -First 3) {
    $k++; New-Photo (Join-Path $pc "가족 여행\trip_$k.jpg") $today.AddDays(-200 + $k) (500 + $k) "여행 $k"
}

$settings = @{
    Devices = @{
        'FAKE:Galaxy S24 (테스트)' = @{
            Name = 'Galaxy S24 (테스트)'; FontPct = 100
            LastFolder = (Join-Path $pc '아빠 사진')
            Favorites = @('아빠 사진', '가족 여행', '손주', '2025 제주도', '카톡에서 받은 사진') | ForEach-Object { Join-Path $pc $_ }
        }
    }
}
$json = $settings | ConvertTo-Json -Depth 5
[IO.File]::WriteAllText((Join-Path $Out 'settings.json'), $json, (New-Object System.Text.UTF8Encoding $false))

"폰 사진 $n 장, PC 아빠 사진 $((Get-ChildItem (Join-Path $pc '아빠 사진')).Count) 장 → $Out"
