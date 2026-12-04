# Music Import Limit

给《Chill with You: Lo-Fi Story》解除**本地音乐导入上限**（原版 100 首）和**播放队列上限**（原版 100 首）的小模组。上限可自行配置，默认 1000。

- 游戏：Chill with You: Lo-Fi Story（Steam AppID `3548580`）
- 依赖：BepInEx **5.x**（5.4.23 测试通过）
- 不改游戏文件，纯 Harmony 内存补丁，删掉 dll 即恢复原样

## 安装

1. 先给游戏装好 BepInEx 5（能正常生成 `BepInEx\LogOutput.log` 就说明装好了）；
2. 把 `MusicImportLimit.dll` 放进：

   ```
   <游戏目录>\BepInEx\plugins\MusicImportLimit\MusicImportLimit.dll
   ```

3. 启动游戏。日志里出现下面几行就说明生效了：

   ```
   [Info   :Music Import Limit] 本地曲目上限 = 1000（原版 100），播放队列上限 = 1000
   [Info   :Music Import Limit] 补丁校验通过：MusicService.AddLocalMusicItem 残留常量 0，调用 LocalMusicLimit 1 次
   ...
   ```

音乐室里的计数会从 `已导入 x/100` 变成 `已导入 x/1000`，第 101 首开始不会再弹“已达上限”。

## 配置

首次运行后生成 `BepInEx\config\local.musicimportlimit.cfg`：

```ini
[Limit]
## 本地曲目导入上限（原版 100）。范围 10–100000。改完重启游戏生效。
MaxLocalMusic = 1000

## 播放队列上限（原版 100）。范围 10–100000。改完重启游戏生效。
MaxPlaylistSize = 1000

[Debug]
## 导入被拒时打日志，排查问题用。
VerboseLog = true
```

## 支持的音频格式

游戏本身支持 `wav / mp3 / flac / ogg / m4a`，其中 `.m4a` 走 Windows Media Foundation 原生解码。这个模组只是解除数量限制，不改变格式支持。

## 已知限制

- **曲库很大时进游戏会变慢**：游戏启动时会逐首为本地曲目建立流式音频对象，1000 首的量级下加载时间会明显拉长（存档本身没有上限校验，不会坏档）。
- 导入是逐首写存档的，一次性导入几百首会有一小段写盘卡顿。
- 只对本地导入的曲目生效，游戏自带曲目不受影响。

## 原理

游戏在 6 处把上限写死成字面量 `100`：

| 位置 | 作用 |
| --- | --- |
| `MusicService.AddLocalMusicItem` | 单首导入的硬拦截（返回 false） |
| `FacilityMusic.<ImportLocalMusicAsync>d__52.MoveNext` | 批量导入的预检 + 循环内拦截（async 状态机） |
| `ImportLimitCountLocalizeConverter.Convert` / `Bind` | 界面“已导入 x/100”和满额变红阈值 |
| `MyMusicManager.SetMusicItems` / `AddMusicItems` | 旧播放队列的 100 首上限 |

模组用 HarmonyX transpiler 把这些 `ldc.i4 100` / `ldc.i4.s 100` 换成读配置的 getter，并对 async 状态机的 `MoveNext` 做同样处理。启动时会对补丁结果做一次 IL 校验并写进日志。细节见 [docs/HOW-IT-WORKS.md](docs/HOW-IT-WORKS.md)。

## 自己编译

不需要 .NET SDK，用 Windows 自带的 .NET Framework `csc` 即可：

```powershell
.\build.ps1                    # 自动从 Steam 库探测游戏目录
.\build.ps1 -GameDir "D:\SteamLibrary\steamapps\common\Chill with You Lo-Fi Story"
.\build.ps1 -Install           # 编译并直接装进游戏
```

产物在 `build\MusicImportLimit.dll`。源码只有一个文件：`src\MusicImportLimit.cs`。

## 下载

从 [Releases](https://github.com/Aliya0017/MusicImportLimit/releases/latest) 下载
`MusicImportLimit-1.0.0.zip`，解压后把 `BepInEx` 文件夹覆盖到游戏根目录。

## 测试素材

`tools\gen-test-audio.ps1` 会用 ffmpeg 生成 120 个测试音频（含 m4a），方便验证超过 100 首是否真的能导入：

```powershell
.\tools\gen-test-audio.ps1 -OutDir D:\MusicImportTest
```

## 卸载

删掉 `BepInEx\plugins\MusicImportLimit\` 目录和 `BepInEx\config\local.musicimportlimit.cfg` 即可，游戏恢复原版 100 首上限。

## License

MIT，见 [LICENSE](LICENSE)。

本模组与游戏开发者无关，不包含任何游戏资源。仅修改进程内 IL，不修改游戏文件。

---

## English

**Music Import Limit** raises the local-music import cap (vanilla: 100 tracks) and the playback-queue cap (vanilla: 100) in *Chill with You: Lo-Fi Story*. Requires BepInEx 5. Drop `MusicImportLimit.dll` into `BepInEx\plugins\MusicImportLimit\`. Limits are configurable in `BepInEx\config\local.musicimportlimit.cfg` (`MaxLocalMusic`, `MaxPlaylistSize`, default 1000). Supported formats are unchanged: wav/mp3/flac/ogg/m4a. Note that very large libraries make the game's startup slower, since every track builds a streaming audio object at load.
