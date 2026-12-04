<#
.SYNOPSIS
    编译 Music Import Limit（不需要 .NET SDK，用系统自带的 .NET Framework csc）。

.EXAMPLE
    .\build.ps1
    .\build.ps1 -GameDir "D:\SteamLibrary\steamapps\common\Chill with You Lo-Fi Story"

.EXAMPLE
    .\build.ps1 -Install     # 编译完直接装进游戏的 BepInEx\plugins
#>
[CmdletBinding()]
param(
    [string]$GameDir,
    [string]$OutputDir,
    [switch]$Install
)

$ErrorActionPreference = 'Stop'

if (-not $OutputDir) { $OutputDir = Join-Path $PSScriptRoot 'build' }

function Resolve-GameDir {
    param([string]$Hint)

    if ($Hint) {
        if (Test-Path (Join-Path $Hint 'Chill With You_Data\Managed\Assembly-CSharp.dll')) { return (Resolve-Path $Hint).Path }
        throw "指定的目录不像游戏根目录（找不到 Chill With You_Data\Managed\Assembly-CSharp.dll）：$Hint"
    }

    $candidates = @()
    $steam = $null
    foreach ($key in @('HKCU:\Software\Valve\Steam', 'HKLM:\SOFTWARE\WOW6432Node\Valve\Steam', 'HKLM:\SOFTWARE\Valve\Steam')) {
        if (-not $steam -and (Test-Path $key)) {
            $steam = (Get-ItemProperty -Path $key -ErrorAction SilentlyContinue).SteamPath
            if (-not $steam) { $steam = (Get-ItemProperty -Path $key -ErrorAction SilentlyContinue).InstallPath }
        }
    }

    $libraries = @()
    if ($steam) {
        $steam = $steam -replace '/', '\'
        $libraries += $steam
        $vdf = Join-Path $steam 'steamapps\libraryfolders.vdf'
        if (Test-Path $vdf) {
            foreach ($line in Get-Content $vdf) {
                if ($line -match '"path"\s+"([^"]+)"') {
                    $libraries += ($matches[1] -replace '\\\\', '\')
                }
            }
        }
    }

    foreach ($drive in @('C', 'D', 'E', 'F', 'G')) {
        foreach ($name in @('SteamLibrary', 'Steam', 'SteamLibrary2')) {
            $libraries += "$($drive):\$name"
        }
    }

    foreach ($library in ($libraries | Select-Object -Unique)) {
        if (-not $library -or -not (Test-Path $library)) { continue }
        $candidate = Join-Path $library 'steamapps\common\Chill with You Lo-Fi Story'
        if ($candidate -and (Test-Path (Join-Path $candidate 'Chill With You_Data\Managed\Assembly-CSharp.dll'))) {
            $candidates += (Resolve-Path $candidate).Path
        }
    }

    if ($candidates.Count -eq 0) {
        throw "没找到游戏目录，请用 -GameDir 指定游戏根目录。"
    }
    return $candidates[0]
}

$game = Resolve-GameDir -Hint $GameDir
Write-Host "游戏目录：$game"

$managed = Join-Path $game 'Chill With You_Data\Managed'
$bepinex = Join-Path $game 'BepInEx\core'
foreach ($dll in @('netstandard.dll', 'UnityEngine.dll', 'UnityEngine.CoreModule.dll')) {
    if (-not (Test-Path (Join-Path $managed $dll))) { throw "缺少 $managed\$dll" }
}
foreach ($dll in @('BepInEx.dll', '0Harmony.dll')) {
    if (-not (Test-Path (Join-Path $bepinex $dll))) { throw "缺少 $bepinex\$dll，游戏里需要先装 BepInEx 5" }
}

$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $csc)) { $csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe' }
if (-not (Test-Path $csc)) { throw "找不到 .NET Framework 4 的 csc.exe（Windows 自带，正常都会有）" }

New-Item -ItemType Directory -Path $OutputDir -Force | Out-Null
$out = Join-Path $OutputDir 'MusicImportLimit.dll'
$src = Join-Path $PSScriptRoot 'src\MusicImportLimit.cs'

$cscArgs = @(
    '/nologo', '/target:library', '/optimize+', "/out:`"$out`"",
    "/r:`"$managed\netstandard.dll`"",
    "/r:`"$bepinex\BepInEx.dll`"",
    "/r:`"$bepinex\0Harmony.dll`"",
    "/r:`"$managed\UnityEngine.dll`"",
    "/r:`"$managed\UnityEngine.CoreModule.dll`"",
    "`"$src`""
)
$cscArgsLine = $cscArgs -join ' '
Write-Verbose "csc $cscArgsLine"
& $csc @cscArgs
if ($LASTEXITCODE -ne 0) { throw "编译失败（exit $LASTEXITCODE）" }

Write-Host "已生成：$out"

if ($Install) {
    $target = Join-Path $game 'BepInEx\plugins\MusicImportLimit'
    New-Item -ItemType Directory -Path $target -Force | Out-Null
    Copy-Item $out $target -Force
    Write-Host "已安装到：$target"
}
