# 업데이트(E17) 시험. 쓰고 있는 프로그램은 건드리지 않는다(--settings가 다르면 따로 켜진다).
#   powershell -ExecutionPolicy Bypass -File update-test.ps1 -Work <빈 폴더> -Old <이전 버전 exe> -New <새 버전 exe> -NewVersion 0.1.7 [-Cases ok,badhash]
param([string]$Work, [string]$Old, [string]$New, [string]$NewVersion, [string]$Cases = 'badhash,broken,slow,ok')
$ErrorActionPreference = 'Stop'
$log = "$env:LOCALAPPDATA\PhotoTransfer\log.txt"
$port = 4699
$phone = "$Work\phone"; New-Item -ItemType File -Force "$phone\UNPLUGGED" | Out-Null       # 폰이 없으면 창이 뜨지 않는다
$server = Start-Process python -ArgumentList "`"$PSScriptRoot\update-server.py`"", $port, "`"$New`"", $NewVersion -PassThru -WindowStyle Hidden
$oldHash = (Get-FileHash $Old).Hash; $newHash = (Get-FileHash $New).Hash
$expect = @{ badhash = '온전하지 않아요'; broken = '켜지지 않아서'; slow = '업데이트 취소'; ok = '새 프로그램을 켜고 끝냄' }
try {
    Start-Sleep 2
    foreach ($case in $Cases.Split(',')) {
        $dir = "$Work\$case 시험"; New-Item -ItemType Directory -Force $dir | Out-Null
        $exe = "$dir\PhotoTransfer.exe"; Copy-Item $Old $exe
        $from = @(Get-Content $log -Encoding UTF8).Count
        $scene = if ($case -eq 'slow') { 'none+doupdate+cancel' } else { 'none+doupdate' }
        $w = [Diagnostics.Stopwatch]::StartNew()
        $p = Start-Process $exe -PassThru -ArgumentList '--fake', "`"$phone`"", '--settings', "`"$dir\settings.json`"", '--update-url', "http://127.0.0.1:$port/$case/latest", '--scene', $scene
        do { Start-Sleep -Milliseconds 300; $new = @(Get-Content $log -Encoding UTF8 | Select-Object -Skip $from) } until (($new -match "$($expect[$case])|업데이트 실패") -or $w.Elapsed.TotalSeconds -gt 170)
        $sec = [int]$w.Elapsed.TotalSeconds
        Start-Sleep $(if ($case -eq 'ok') { 6 } else { 1 })
        $run = @(Get-Process | Where-Object { $_.Path -eq $exe })
        $swapped = (Get-FileHash $exe).Hash -eq $newHash
        $kept = (Get-FileHash $exe).Hash -eq $oldHash
        $left = (Get-ChildItem $dir -Name | Where-Object { $_ -notin 'PhotoTransfer.exe', 'settings.json' }) -join ','
        $good = [bool]($new -match $expect[$case]) -and $run.Count -eq 1 -and -not $left -and $(if ($case -eq 'ok') { $swapped -and $run[0].Id -ne $p.Id } else { $kept -and $run[0].Id -eq $p.Id })
        "$case : $(if ($good) { '통과' } else { '실패' }) (${sec}초, 실행 중 $($run.Count), 바뀜 $swapped, 남은 파일 '$left')"
        $new | Where-Object { $_ -match '끊김|시험:|받음|잡혀' }
        if (-not $good) { $new }
        $run | Stop-Process
    }
} finally { Stop-Process $server.Id }
