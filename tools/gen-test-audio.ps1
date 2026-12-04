<#
.SYNOPSIS
    生成用于测试“导入上限是否真的解除”的音频文件。

.DESCRIPTION
    用 ffmpeg 生成 N 个 1 秒的测试音频（默认 120 个），其中最后若干个是 .m4a，
    用来验证超过 100 首时游戏是否还能继续导入、以及 m4a 格式是否正常。
    需要 ffmpeg（在 PATH 里，或装在 WinGet 默认位置）。

.EXAMPLE
    .\tools\gen-test-audio.ps1 -OutDir D:\MusicImportTest

.EXAMPLE
    .\tools\gen-test-audio.ps1 -OutDir D:\MusicImportTest -Count 150 -M4aCount 10
#>
[CmdletBinding()]
param(
    [string]$OutDir,
    [int]$Count = 120,
    [int]$M4aCount = 5
)

$ErrorActionPreference = 'Stop'

if (-not $OutDir) { $OutDir = Join-Path $env:TEMP 'MusicImportTest' }
if ($M4aCount -lt 0 -or $M4aCount -ge $Count) { throw 'M4aCount 必须在 0 和 Count 之间' }

function Find-Ffmpeg {
    $cmd = Get-Command ffmpeg.exe -ErrorAction SilentlyContinue
    if ($cmd) { return $cmd.Source }

    $candidates = @(
        (Join-Path $env:LOCALAPPDATA 'Microsoft\WinGet\Links\ffmpeg.exe'),
        (Join-Path $env:ProgramFiles 'ffmpeg\bin\ffmpeg.exe'),
        'C:\ffmpeg\bin\ffmpeg.exe'
    )
    foreach ($c in $candidates) {
        if (Test-Path $c) { return $c }
    }
    return $null
}

$ffmpeg = Find-Ffmpeg
if (-not $ffmpeg) {
    throw '找不到 ffmpeg。请先安装：winget install Gyan.FFmpeg，或把 ffmpeg.exe 放进 PATH。'
}

New-Item -ItemType Directory -Force -Path $OutDir | Out-Null
Write-Host "ffmpeg：$ffmpeg"
Write-Host "输出目录：$OutDir（共 $Count 个，其中 $M4aCount 个 .m4a）"

$wavCount = $Count - $M4aCount
for ($i = 1; $i -le $wavCount; $i++) {
    $name = 'MIL-TEST-{0:D3}.wav' -f $i
    $path = Join-Path $OutDir $name
    $freq = 300 + ($i * 7) % 600          # 每个文件不同频率，方便听出是哪一首
    & $ffmpeg -hide_banner -loglevel error -y -f lavfi -i "sine=frequency=$freq`:duration=1" -ac 2 $path
    if ($LASTEXITCODE -ne 0) { throw "生成失败：$name" }
}

for ($j = 1; $j -le $M4aCount; $j++) {
    $name = 'MIL-TEST-M4A-{0:D2}.m4a' -f $j
    $path = Join-Path $OutDir $name
    $freq = 500 + ($j * 43) % 400
    & $ffmpeg -hide_banner -loglevel error -y -f lavfi -i "sine=frequency=$freq`:duration=1" -ac 2 -c:a aac -b:a 96k $path
    if ($LASTEXITCODE -ne 0) { throw "生成失败：$name" }
}

$files = Get-ChildItem -File $OutDir | Where-Object { $_.Extension -in '.wav', '.m4a' }
$totalMb = [math]::Round((($files | Measure-Object Length -Sum).Sum / 1MB), 1)

Write-Host ''
Write-Host "完成：$($files.Count) 个文件，合计 $totalMb MB" -ForegroundColor Green
Write-Host '进游戏 → 音乐室 → 导入本地音乐，全选这个目录，看看能不能导入超过 100 首。'
