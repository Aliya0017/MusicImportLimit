# 工作原理

这个模组不修改游戏文件，只在游戏进程内用 Harmony（BepInEx 自带的 HarmonyX）替换几处方法的 IL 指令：把写死的上限常量 `100` 换成读取配置的方法调用。

目标游戏：*Chill with You: Lo-Fi Story*，Unity 2022.3.62f2，Mono 运行时，逻辑代码全在 `Chill With You_Data\Managed\Assembly-CSharp.dll`。

## 为什么是常量

反编译 `Assembly-CSharp.dll` 可以看到，开发者把 100 这个数字直接写进了代码，没有做成配置或字段：

```csharp
// MusicService.AddLocalMusicItem
if (_allMusicList.Count((GameAudioInfo m) => m.PathType == AudioMode.LocalPc) >= 100
    || music.PathType != AudioMode.LocalPc
    || string.IsNullOrEmpty(music.LocalPath))
{
    return false;
}
```

同理还有批量导入、界面计数、播放队列。所以最小的改动方式就是在 IL 层面把这些常量换成变量。

## 六处补丁点

| # | 方法 | 原版行为 | 替换成 |
| --- | --- | --- | --- |
| 1 | `MusicService.AddLocalMusicItem(GameAudioInfo)` | 单首导入，本地曲目已满 100 直接 `return false` | `Limits.LocalMusicLimit()` |
| 2 | `FacilityMusic.ImportLocalMusicAsync(...)` 本体 | 批量导入前的预检，满了就弹“无法导入”提示并返回 | `Limits.LocalMusicLimit()` |
| 3 | `FacilityMusic.<ImportLocalMusicAsync>d__52.MoveNext()` | 批量循环里再次判断，满了就 `break` 并标记失败 | `Limits.LocalMusicLimit()`（2 处） |
| 4 | `ImportLimitCountLocalizeConverter.Convert(string)` | 生成 `已导入 x/100` 文案，`num < 100` 时用普通色 | `Limits.LocalMusicLimit()` |
| 5 | `ImportLimitCountLocalizeConverter.Bind(TMP_Text, string)` | 同上，UI 绑定时走这条 | `Limits.LocalMusicLimit()` |
| 6 | `MyMusicManager.SetMusicItems` / `AddMusicItems` | 另一套播放队列逻辑里的 100 首上限（`Take(100)` / `Count >= 100`） | `Limits.PlaylistLimit()` |

第 2 处要特别注意：`ImportLocalMusicAsync` 是 `async` 方法，C# 编译器会把方法体搬进一个嵌套的编译器生成结构体，名字是 `<ImportLocalMusicAsync>d__52`（末尾数字由编译器分配，不同版本会变）。所以补丁时不能硬编码这个名字，而是：

1. 用 `AccessTools.Method` 找到 `FacilityMusic.ImportLocalMusicAsync` 本体（它本身只负责创建状态机，不含常量）；
2. 通过 `method.DeclaringType.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic)` 找到扁平的、带 `[CompilerGenerated]` 且名字以 `<ImportLocalMusicAsync>` 开头的嵌套类型；
3. 对它上面的 `MoveNext()` 打同样的 transpiler。

这样即使游戏更新导致编译器重新编号，也能找到。

## Transpiler 怎么替换

HarmonyX 的 transpiler 拿到的是一条条 `CodeInstruction`。目标是匹配“把常量 100 压栈”的指令，注意 C# 编译器会按值的大小选择不同 opcode：

- 值在 `sbyte` 范围内时用 `ldc.i4.s 100`（`CodeInstruction.opcode == OpCodes.Ldc_I4_S`，`operand` 是 `sbyte` 或 `int`）；
- 少数情况用 `ldc.i4 100`（`OpCodes.Ldc_I4`，`operand` 是 `int`）；
- 0 到 8 这类极小值会是 `ldc.i4.0` ~ `ldc.i4.8`，100 不会命中。

命中后直接换成 `call Limits.LocalMusicLimit()`：

```csharp
private static IEnumerable<CodeInstruction> TranspilerReplaceConstants(
    IEnumerable<CodeInstruction> instructions, MethodBase original)
{
    var getter = Getters[original];
    var method = getter.GetMethodInfo();
    var list = instructions.ToList();
    int replaced = 0;

    for (int i = 0; i < list.Count; i++)
    {
        if (!IsHardcodedLimit(list[i])) continue;

        // 保留原指令的标签（分支目标可能指向这条 ldc），再换成调用
        list[i] = new CodeInstruction(OpCodes.Call, method)
        {
            labels = list[i].labels,
            blocks = list[i].blocks
        };
        replaced++;
    }
    ...
}
```

保留 `labels` 很关键：批量循环里的 `break` 目标可能正好落在这条 `ldc.i4 100` 上，丢掉标签会让跳转错位、直接崩游戏。

调用时用 `harmony.Patch(original, transpiler: new HarmonyMethod(...))` 挂上去。因为每个方法要调用的 getter 不同，这里用一个静态字典 `Getters` 以方法为 key 区分。

## 启动时的自检

补丁是“尽力而为”的：游戏更新后方法签名可能变。所以每次启动都会：

1. 逐个打补丁，打印命中的常量数；
2. 用 `PatchProcessor.GetCurrentInstructions` 重新读一遍补丁后的 IL，确认残留的 `100` 常量为 0、目标 getter 的调用次数正确；
3. 打一条 `补丁校验通过：... 残留常量 0，调用 LocalMusicLimit 3 次`。

任何一处没打上只打 warning，不会抛异常，游戏照常玩——只是那一处仍然限制 100 首。

## 兼容性说明

- 只依赖 BepInEx 5 + HarmonyX，不依赖游戏自身的任何自定义框架，也不改存档结构（存档本来就没有曲目数量校验）。
- 和 SatoneMurmur 之类的其它模组没有冲突：它们改的是不同的方法。
- 理论上同样适用于其它 Unity + Mono 游戏，只要把 `Limits` 的默认值和补丁点换成对应的方法即可。
