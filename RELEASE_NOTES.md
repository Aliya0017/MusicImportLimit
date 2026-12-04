# Music Import Limit v1.0.0

解除《Chill with You: Lo-Fi Story》的本地音乐导入上限（原版 100 首）与播放队列上限（原版 100 首），默认 1000，可在配置文件里自定。需要 BepInEx **5.x**。

## 安装

1. 先给游戏装好 BepInEx 5.x（游戏目录里出现 `BepInEx\LogOutput.log` 即装好）。
2. 解压本附件，把里面的 `BepInEx` 文件夹整个覆盖到游戏根目录：

   ```
   Chill with You Lo-Fi Story\BepInEx\plugins\MusicImportLimit\MusicImportLimit.dll
   ```

3. 启动游戏。日志出现下面这行即生效：

   ```
   [Info   :Music Import Limit] 本地曲目上限 = 1000（原版 100），播放队列上限 = 1000
   ```

音乐室里的计数会从 `已导入 x/100` 变成 `已导入 x/1000`，第 101 首开始不会再提示已达上限。

## 配置

`BepInEx\config\local.musicimportlimit.cfg`（首次运行自动生成，改完重启游戏）：

```ini
[Limit]
MaxLocalMusic = 1000    ; 本地曲目导入上限，原版 100，范围 10–100000
MaxPlaylistSize = 1000  ; 播放队列上限，原版 100，范围 10–100000
```

## 本次内容

- 6 处写死的上限常量（单曲导入校验、批量导入预检、批量导入循环、界面计数 Convert/Bind、播放队列 SetMusicItems/AddMusicItems）全部改为读配置
- 启动时对每处补丁做 IL 校验并写日志，`残留常量 0`、`调用 LocalMusicLimit N 次`
- 补丁缺失只打 warning，不影响游戏启动
- 不改游戏文件；删掉插件目录即恢复原版行为

## 已知限制

- **曲库很大时进游戏会变慢**：游戏启动会逐首为本地曲目建立流式音频对象，1000 首量级下加载时间明显变长（不影响存档，不会坏档）。
- 导入是逐首写存档的，一次导入几百首会有一小段卡顿。
- 音频格式与原版一致：`wav / mp3 / flac / ogg / m4a`。

## 卸载

删掉 `BepInEx\plugins\MusicImportLimit\` 目录和 `BepInEx\config\local.musicimportlimit.cfg`。

---

### English

Raises the local music import cap (vanilla 100) and the playback queue cap (vanilla 100). Configurable, default 1000. Requires BepInEx 5.x: extract `BepInEx\` over the game folder. Limits live in `BepInEx\config\local.musicimportlimit.cfg` (`MaxLocalMusic`, `MaxPlaylistSize`). No game files are modified. Known limitation: very large libraries slow down the game's startup, since each track builds a streaming audio object at load.
