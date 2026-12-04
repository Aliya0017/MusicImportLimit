<#
.SYNOPSIS
    编译并打包成可分发的 zip（放进 GitHub Release 用）。

.DESCRIPTION
    调用 build.ps1 编译，然后把 MusicImportLimit.dll、README、LICENSE、CHANGELOG
    打进 dist\MusicImportLimit-<Version>.zip，里面附一份简短的安装说明。

.EXAMPLE
    .\package.ps1

.EXAMPLE
    .\package.ps1 -Version 1.0.1 -GameDir "D:\SteamLibrary\steamapps\common\Chill with You Lo-Fi Story"
#>
[CmdletBinding()]
param(
    [string]$Version = '1.0.0',
    [string]$GameDir
)

$ErrorActionPreference = 'Stop'

$root = $PSScriptRoot
$distDir = Join-Path $root 'dist'
$stageDir = Join-Path $distDir 'MusicImportLimit'
$zipPath = Join-Path $distDir "MusicImportLimit-$Version.zip"

Write-Host "== 编译 v$Version =="
& (Join-Path $root 'build.ps1') -GameDir $GameDir
if ($LASTEXITCODE -ne 0) { throw "编译失败（exit $LASTEXITCODE）" }

$dll = Join-Path $root 'build\MusicImportLimit.dll'
if (-not (Test-Path $dll)) { throw "找不到编译产物：$dll" }

Write-Host '== 准备打包内容 =='
if (Test-Path $stageDir) { Remove-Item $stageDir -Recurse -Force }
New-Item -ItemType Directory -Force -Path (Join-Path $stageDir 'BepInEx\plugins\MusicImportLimit') | Out-Null

Copy-Item $dll (Join-Path $stageDir 'BepInEx\plugins\MusicImportLimit\MusicImportLimit.dll')
Copy-Item (Join-Path $root 'README.md') $stageDir
Copy-Item (Join-Path $root 'LICENSE') $stageDir
Copy-Item (Join-Path $root 'CHANGELOG.md') $stageDir

$installNote = @"
Music Import Limit v$Version
============================

安装
----
1. 先给《Chill with You: Lo-Fi Story》装好 BepInEx 5.x
2. 把 BepInEx 文件夹整个覆盖到游戏根目录（和游戏 exe 同级）
   也就是：<游戏目录>\BepInEx\plugins\MusicImportLimit\MusicImportLimit.dll
3. 启动游戏，日志出现 "[Music Import Limit] 本地曲目上限 = 1000" 即生效

配置
----
BepInEx\config\local.musicimportlimit.cfg
  MaxLocalMusic  = 1000   （本地曲目导入上限，原版 100）
  MaxPlaylistSize= 1000   （播放队列上限，原版 100）

卸载
----
删掉 BepInEx\plugins\MusicImportLimit\ 目录即可恢复原版上限。

详细说明见 README.md / docs/HOW-IT-WORKS.md（GitHub 仓库里）。
"@
Set-Content -Path (Join-Path $stageDir '安装说明.txt') -Value $installNote -Encoding UTF8

if (Test-Path $zipPath) { Remove-Item $zipPath -Force }
Compress-Archive -Path $stageDir -DestinationPath $zipPath -CompressionLevel Optimal

$sizeKb = [math]::Round((Get-Item $zipPath).Length / 1KB, 1)
Write-Host ''
Write-Host "打包完成：$zipPath（$sizeKb KB）" -ForegroundColor Green
