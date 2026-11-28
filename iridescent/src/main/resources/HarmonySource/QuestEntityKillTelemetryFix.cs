// 游戏 3.4 ObjectiveEntityKill 遥测 NRE 修复（Harmony 补丁）
//
// 根因（Assembly-CSharp.dll IL 反汇编取证）：
//   1. ObjectiveEntityKill.ParseProperties 把 entity_names 属性的值写入 BaseObjective.ID（字符串字段），
//      而 entityNames（string[]）字段在 ParseProperties / SetupObjective / HandleVariables 中均无赋值代码
//      —— TFP 加了字段、属性常量（PropEntityNames="entity_names"）和遥测读取，但数组解析逻辑没写，属半成品。
//   2. 3.4 新增遥测事件 quest_progression：QuestProgressionEventData 构造函数无条件调用
//      ObjectiveEntityKill.InternalToParametersDictionary，后者对 null 的 entityNames 调用 Array.Clone → NRE。
//   3. 影响三条路径：
//      击杀路径 Refresh→refreshQuestCompletion 中断 → 击杀计数虽更新但任务无法完成；
//      离开任务区域 StayWithin 失败 → CloseQuest 每帧重试 NRE → 无限刷错；
//      手动移除任务 QuestJournal.RemoveQuest→CloseQuest → NRE → 任务删不掉。
//   4. 计数匹配用 target_tags（FastTags.Parse），与 entityNames 无关 —— 所以计数一直正常。
//
// 修复：遥测参数字典构造前（InternalToParametersDictionary Prefix）惰性补全 entityNames：
//   若为 null 且 BaseObjective.ID 非空，则 ID.Split(',') 填入。单点覆盖击杀/关闭/移除全部路径，
//   不依赖任务 setup 生命周期，对存档中已卡死的任务即时生效。
//   若官方后续版本补全了该解析（entityNames 已有值），补丁自动跳过不干扰。
//
// 编译（Windows 自带编译器，无需 SDK；在 resources 目录下执行）：
//   C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe /target:library /optimize+ ^
//     /out:IridescentAlchemy3-TraceOfBattle\IridescentQuestEntityKillFix.dll ^
//     /r:"C:\Program Files (x86)\Steam\steamapps\common\7 Days To Die\7DaysToDie_Data\Managed\Assembly-CSharp.dll" ^
//     /r:"C:\Program Files (x86)\Steam\steamapps\common\7 Days To Die\7DaysToDie_Data\Managed\UnityEngine.CoreModule.dll" ^
//     /r:"C:\Program Files (x86)\Steam\steamapps\common\7 Days To Die\Mods\0_TFP_Harmony\0Harmony.dll" ^
//     HarmonySource\QuestEntityKillTelemetryFix.cs
//
// 部署：dll 放模组根目录（与 ModInfo.xml 同级），游戏自动扫描并调用 IModApi.InitMod（同 MainMenuMusic.dll 机制）；
// .cs 源码仅作维护用，游戏不读取，放在本目录（resources\HarmonySource\）即可，无需随模组发布。

using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;

namespace Marisa.TraceOfBattle.QuestFix
{
    public class QuestEntityKillTelemetryFix : IModApi
    {
        public void InitMod(Mod mod)
        {
            Harmony harmony = new Harmony("com.neatmarisa.traceofbattle.questentitykillfix");
            harmony.PatchAll(typeof(QuestEntityKillTelemetryFix).Assembly);
            LogHelper();
        }

        private static void LogHelper()
        {
            UnityEngine.Debug.Log("[TraceOfBattle] QuestEntityKillTelemetryFix: patched ObjectiveEntityKill.InternalToParametersDictionary (game 3.4 entityNames null telemetry NRE fix)");
        }
    }

    [HarmonyPatch(typeof(ObjectiveEntityKill), "InternalToParametersDictionary")]
    public static class ObjectiveEntityKill_TelemetryFix_Patch
    {
        private static FieldInfo _entityNamesField;
        private static FieldInfo _idField;

        public static void Prefix(ObjectiveEntityKill __instance)
        {
            try
            {
                if (_entityNamesField == null)
                {
                    _entityNamesField = typeof(ObjectiveEntityKill).GetField(
                        "entityNames", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                }
                if (_idField == null)
                {
                    _idField = typeof(BaseObjective).GetField(
                        "ID", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                }
                if (_entityNamesField == null || _idField == null)
                {
                    return;
                }

                string[] current = _entityNamesField.GetValue(__instance) as string[];
                if (current != null && current.Length > 0)
                {
                    return; // 官方未来版本若补全了解析，避免干扰
                }

                string names = _idField.GetValue(__instance) as string;
                if (string.IsNullOrEmpty(names))
                {
                    return;
                }

                _entityNamesField.SetValue(__instance,
                    names.Split(new char[] { ',' }, StringSplitOptions.RemoveEmptyEntries));
            }
            catch (Exception)
            {
                // 防御性：补丁内部异常绝不传播到游戏任务流程
            }
        }
    }
}
