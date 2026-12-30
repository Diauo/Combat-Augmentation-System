using System.Reflection;
using CombatAugmentationSystem.Client.Visuals;
using EFT.AnimationSequencePlayer;
using SPTushonka.Reflection.Patching;

namespace CombatAugmentationSystem.Client.Patches;

// 只在动画切换字幕时记录控件，避免逐帧遍历场景。
internal sealed class SequenceSubtitlePatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() =>
        typeof(SubtitleHandler).GetMethod(nameof(SubtitleHandler.SequencePlayerOnOnSubtitleChanged),
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)!;

    [PatchPostfix]
    private static void Postfix(SubtitleHandler __instance) => SubtitleVisibility.Sequence = __instance;
}
