// Music Import Limit —— 解除《Chill with You: Lo-Fi Story》本地音乐导入 / 播放队列的 100 首硬上限
// 游戏：Chill with You: Lo-Fi Story（AppID 3548580），Unity 2022 Mono + BepInEx 5
// 许可：MIT
//
// 原理：游戏在 6 个位置把上限写死成字面量 100（ldc.i4 100 / ldc.i4.s 100）。
// 这里用 HarmonyX transpiler 把每处常量换成读配置的 getter，再对 async 状态机的
// MoveNext 做同样处理（批量导入的循环体被编译器搬进了状态机）。
// 不修改任何游戏文件，只在内存里改 IL，卸载 BepInEx 即完全恢复。

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;

namespace MusicImportLimit
{
    /// <summary>运行期上限，由配置写入，供被补丁的 IL 调用。</summary>
    internal static class Limits
    {
        /// <summary>游戏里写死的原始上限。</summary>
        internal const int Hardcoded = 100;

        internal static int LocalMusic = 1000;
        internal static int Playlist = 1000;

        public static int LocalMusicLimit()
        {
            return LocalMusic;
        }

        public static int PlaylistLimit()
        {
            return Playlist;
        }
    }

    [BepInPlugin(Guid, "Music Import Limit", Version)]
    public class MusicImportLimitPlugin : BaseUnityPlugin
    {
        public const string Guid = "local.musicimportlimit";
        public const string Version = "1.0.0";

        private const int MinLimit = 10;
        private const int MaxLimit = 100000;

        internal static ManualLogSource Log;

        private static ConfigEntry<int> localLimitCfg;
        private static ConfigEntry<int> playlistLimitCfg;
        private static ConfigEntry<bool> verboseCfg;

        /// <summary>原始方法（含 async 状态机 MoveNext）→ 该用的 getter。</summary>
        private static readonly Dictionary<MethodBase, MethodInfo> Getters = new Dictionary<MethodBase, MethodInfo>();

        private static readonly Harmony Harmony = new Harmony(Guid);
        private static readonly Harmony UiHarmony = new Harmony(Guid + ".ui");

        private static bool bindLogged;

        private void Awake()
        {
            Log = Logger;

            localLimitCfg = Config.Bind("Limit", "MaxLocalMusic", 1000,
                "本地曲目导入上限（原版 100）。范围 " + MinLimit + "–" + MaxLimit + "。改完重启游戏生效。");
            playlistLimitCfg = Config.Bind("Limit", "MaxPlaylistSize", 1000,
                "播放队列上限（原版 100）。范围 " + MinLimit + "–" + MaxLimit + "。改完重启游戏生效。");
            verboseCfg = Config.Bind("Debug", "VerboseLog", true,
                "导入被拒时打日志，排查问题用。");

            int local = Clamp(localLimitCfg.Value);
            int playlist = Clamp(playlistLimitCfg.Value);
            if (local != localLimitCfg.Value || playlist != playlistLimitCfg.Value)
            {
                Log.LogWarning("配置值超出 [" + MinLimit + ", " + MaxLimit + "]，已钳制：本地=" + local + " 队列=" + playlist);
            }

            Limits.LocalMusic = local;
            Limits.Playlist = playlist;
            Log.LogInfo("本地曲目上限 = " + local + "（原版 " + Limits.Hardcoded + "），播放队列上限 = " + playlist);

            try
            {
                ApplyPatches();
                VerifyPatches();
                PatchUiLogger();
            }
            catch (Exception ex)
            {
                Log.LogError("打补丁失败，模组未生效：" + ex);
            }
        }

        private static int Clamp(int value)
        {
            if (value < MinLimit)
            {
                return MinLimit;
            }
            if (value > MaxLimit)
            {
                return MaxLimit;
            }
            return value;
        }

        // ------------------------------------------------------------------
        // 补丁
        // ------------------------------------------------------------------

        private static void ApplyPatches()
        {
            MethodInfo getLocal = typeof(Limits).GetMethod("LocalMusicLimit");
            MethodInfo getPlaylist = typeof(Limits).GetMethod("PlaylistLimit");

            // 1) 单曲导入的硬拦截
            Type musicService = PatchConstants("MusicService", "AddLocalMusicItem", 1, getLocal, true);

            // 2) 批量导入：预检在 async 方法本体，循环体在状态机 MoveNext 里
            Type facilityMusic = PatchConstants("Bulbul.FacilityMusic", "ImportLocalMusicAsync", 1, getLocal, false);
            PatchAsyncMoveNext(facilityMusic, "ImportLocalMusicAsync", getLocal);

            // 3) 界面“已导入 x/100”与满额变红阈值
            PatchConstants("Bulbul.ImportLimitCountLocalizeConverter", "Convert", 1, getLocal, true);
            PatchConstants("Bulbul.ImportLimitCountLocalizeConverter", "Bind", 2, getLocal, true);

            // 4) 旧的播放队列（MyMusicManager）上限
            PatchConstants("Bulbul.MyMusicManager", "SetMusicItems", 1, getPlaylist, true);
            PatchConstants("Bulbul.MyMusicManager", "AddMusicItems", 1, getPlaylist, true);

            if (verboseCfg.Value && musicService != null)
            {
                PatchAddLocalDiagnostics(musicService);
            }
        }

        private static Type PatchConstants(string typeName, string methodName, int paramCount, MethodInfo getter, bool warnWhenEmpty)
        {
            Type type = ResolveType(typeName);
            if (type == null)
            {
                Log.LogWarning("找不到类型 " + typeName + "，跳过（游戏版本不匹配？）");
                return null;
            }

            MethodInfo method = FindMethod(type, methodName, paramCount);
            if (method == null)
            {
                Log.LogWarning("找不到方法 " + typeName + "." + methodName + "，跳过（游戏版本不匹配？）");
                return null;
            }

            PatchMethod(method, getter, warnWhenEmpty);
            return type;
        }

        private static bool PatchMethod(MethodInfo method, MethodInfo getter, bool warnWhenEmpty)
        {
            int found = CountConstants(method);
            Getters[method] = getter;
            Harmony.Patch(method, null, null,
                new HarmonyMethod(typeof(MusicImportLimitPlugin).GetMethod("TranspilerReplaceConstants", BindingFlags.Static | BindingFlags.NonPublic)));

            if (found == 0)
            {
                if (warnWhenEmpty)
                {
                    Log.LogWarning(method.DeclaringType.Name + "." + method.Name + " 里没找到常量 " + Limits.Hardcoded + "，该处补丁可能没生效");
                }
                else
                {
                    Log.LogInfo(method.DeclaringType.Name + "." + method.Name + " 本体无常量（async 方法，循环在状态机里）");
                }
                return found > 0;
            }

            Log.LogInfo("已打补丁 " + method.DeclaringType.Name + "." + method.Name + "（" + found + " 处常量）");
            return true;
        }

        private static void PatchAsyncMoveNext(Type owner, string methodName, MethodInfo getter)
        {
            if (owner == null)
            {
                return;
            }

            bool patched = false;
            foreach (Type nested in owner.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic))
            {
                object[] generated = nested.GetCustomAttributes(typeof(System.Runtime.CompilerServices.CompilerGeneratedAttribute), false);
                if (generated.Length == 0 || !nested.Name.StartsWith("<" + methodName + ">", StringComparison.Ordinal))
                {
                    continue;
                }

                MethodInfo moveNext = nested.GetMethod("MoveNext", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (moveNext == null)
                {
                    continue;
                }

                PatchMethod(moveNext, getter, true);
                patched = true;
            }

            if (!patched)
            {
                Log.LogWarning("没找到 " + methodName + " 的 async 状态机，批量导入中途仍会在 " + Limits.Hardcoded + " 首停下");
            }
        }

        private static void PatchAddLocalDiagnostics(Type musicService)
        {
            MethodInfo add = FindMethod(musicService, "AddLocalMusicItem", 1);
            if (add == null)
            {
                return;
            }

            Harmony.Patch(add, null,
                new HarmonyMethod(typeof(MusicImportLimitPlugin).GetMethod("AfterAddLocal", BindingFlags.Static | BindingFlags.NonPublic)));
        }

        private static void AfterAddLocal(ref bool __result)
        {
            if (!__result)
            {
                Log.LogWarning("AddLocalMusicItem 返回 false（已到上限或该曲目已存在），当前上限=" + Limits.LocalMusic);
            }
        }

        /// <summary>界面第一次渲染“已导入 x/100”时，把实际渲染出来的文字记一行日志，方便确认补丁真实生效。</summary>
        private static void PatchUiLogger()
        {
            Type type = ResolveType("Bulbul.ImportLimitCountLocalizeConverter");
            if (type == null)
            {
                return;
            }

            MethodInfo bind = FindMethod(type, "Bind", 2);
            if (bind == null)
            {
                return;
            }

            UiHarmony.Patch(bind, null,
                new HarmonyMethod(typeof(MusicImportLimitPlugin).GetMethod("AfterBind", BindingFlags.Static | BindingFlags.NonPublic)));
        }

        private static void AfterBind(object text)
        {
            if (bindLogged || text == null)
            {
                return;
            }

            try
            {
                PropertyInfo property = text.GetType().GetProperty("text");
                if (property == null)
                {
                    return;
                }

                object value = property.GetValue(text, null);
                if (value == null)
                {
                    return;
                }

                string shown = value.ToString();
                if (shown.IndexOf('/') >= 0 || shown.IndexOf(Convert.ToString(Limits.LocalMusic), StringComparison.Ordinal) >= 0)
                {
                    bindLogged = true;
                    Log.LogInfo("界面计数实际渲染为：" + shown);
                }
            }
            catch (Exception)
            {
                // 界面日志只是辅助，失败不影响功能
            }
        }

        // ------------------------------------------------------------------
        // transpiler
        // ------------------------------------------------------------------

        internal static IEnumerable<CodeInstruction> TranspilerReplaceConstants(IEnumerable<CodeInstruction> instructions, MethodBase original)
        {
            MethodInfo getter;
            if (original == null || !Getters.TryGetValue(original, out getter))
            {
                return instructions;
            }

            List<CodeInstruction> result = new List<CodeInstruction>(instructions);
            for (int i = 0; i < result.Count; i++)
            {
                CodeInstruction current = result[i];
                if (!IsHardcodedLimit(current))
                {
                    continue;
                }

                CodeInstruction call = new CodeInstruction(OpCodes.Call, getter);
                call.labels.AddRange(current.labels);
                call.blocks.AddRange(current.blocks);
                result[i] = call;
            }

            return result;
        }

        private static bool IsHardcodedLimit(CodeInstruction instruction)
        {
            if (instruction.opcode == OpCodes.Ldc_I4_S)
            {
                if (instruction.operand is sbyte)
                {
                    return (sbyte)instruction.operand == Limits.Hardcoded;
                }
                if (instruction.operand is int)
                {
                    return (int)instruction.operand == Limits.Hardcoded;
                }
                return false;
            }

            if (instruction.opcode == OpCodes.Ldc_I4)
            {
                return instruction.operand is int && (int)instruction.operand == Limits.Hardcoded;
            }

            return false;
        }

        // ------------------------------------------------------------------
        // 校验与类型解析
        // ------------------------------------------------------------------

        private static void VerifyPatches()
        {
            Verify("MusicService", "AddLocalMusicItem", 1, "LocalMusicLimit");
            Verify("Bulbul.ImportLimitCountLocalizeConverter", "Convert", 1, "LocalMusicLimit");
            Verify("Bulbul.MyMusicManager", "AddMusicItems", 1, "PlaylistLimit");
        }

        private static void Verify(string typeName, string methodName, int paramCount, string getterName)
        {
            Type type = ResolveType(typeName);
            if (type == null)
            {
                return;
            }

            MethodInfo method = FindMethod(type, methodName, paramCount);
            if (method == null)
            {
                return;
            }

            int leftover = 0;
            int calls = 0;
            foreach (CodeInstruction instruction in PatchProcessor.GetCurrentInstructions(method))
            {
                if (IsHardcodedLimit(instruction))
                {
                    leftover++;
                }
                else if (instruction.opcode == OpCodes.Call && instruction.operand is MethodInfo)
                {
                    MethodInfo callee = (MethodInfo)instruction.operand;
                    if (callee.Name == getterName && callee.DeclaringType == typeof(Limits))
                    {
                        calls++;
                    }
                }
            }

            if (leftover == 0 && calls > 0)
            {
                Log.LogInfo("补丁校验通过：" + type.Name + "." + method.Name + " 残留常量 0，调用 " + getterName + " " + calls + " 次");
            }
            else
            {
                Log.LogWarning("补丁校验异常：" + type.Name + "." + method.Name + " 残留常量 " + leftover + "，调用 " + getterName + " " + calls + " 次");
            }
        }

        private static int CountConstants(MethodInfo method)
        {
            int count = 0;
            foreach (CodeInstruction instruction in PatchProcessor.GetOriginalInstructions(method))
            {
                if (IsHardcodedLimit(instruction))
                {
                    count++;
                }
            }
            return count;
        }

        /// <summary>
        /// 先按全名问 Harmony，再按短名扫一遍所有已加载程序集 —— 这个游戏里
        /// MusicService 在全局命名空间（没有 namespace），按全名找不到。
        /// </summary>
        internal static Type ResolveType(string name)
        {
            try
            {
                Type direct = AccessTools.TypeByName(name);
                if (direct != null)
                {
                    return direct;
                }
            }
            catch (Exception)
            {
            }

            string shortName = name;
            int dot = name.LastIndexOf('.');
            if (dot >= 0)
            {
                shortName = name.Substring(dot + 1);
            }

            foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                Type[] types;
                try
                {
                    types = assembly.GetTypes();
                }
                catch (ReflectionTypeLoadException ex)
                {
                    types = ex.Types;
                }
                catch (Exception)
                {
                    continue;
                }

                if (types == null)
                {
                    continue;
                }

                foreach (Type type in types)
                {
                    if (type != null && (type.Name == shortName || type.FullName == name))
                    {
                        return type;
                    }
                }
            }

            return null;
        }

        private static MethodInfo FindMethod(Type type, string name, int paramCount)
        {
            foreach (MethodInfo method in type.GetMethods(
                BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
            {
                if (method.Name == name && method.GetParameters().Length == paramCount)
                {
                    return method;
                }
            }
            return null;
        }
    }
}
