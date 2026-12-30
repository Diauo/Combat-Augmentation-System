using System;
using EFT.AnimationSequencePlayer;
using EFT.UI;
using TMPro;

namespace CombatAugmentationSystem.Client.Visuals;

internal static class SubtitleVisibility
{
    internal static SubtitleHandler? Sequence;
    private static bool _warned;

    internal static bool IsVisible()
    {
        try
        {
            // 动画序列有独立字幕组件，普通对话及过场使用共享的字幕控制器。
            if (Sequence != null && HasText(Sequence._subtitle))
                return true;

            var context = ItemUiContext.Instance;
            if (context == null)
                return false;
            var controller = context.SubtitlesController;
            if (controller == null)
                return false;

            var group = controller._subtitlesRoot;
            if (group != null && (group.alpha <= 0.01f || !group.gameObject.activeInHierarchy))
                return false;

            var view = controller._subtitlesView;
            return view != null && HasText(view._textField);
        }
        catch (Exception ex)
        {
            // UI 正在切换或版本字段失效时，保留正常技能栏和其他 HUD 的刷新。
            if (!_warned)
            {
                _warned = true;
                Plugin.Log.LogWarning($"[CAS] Cannot read subtitle visibility: {ex.Message}");
            }
            return false;
        }
    }

    private static bool HasText(TMP_Text? label) =>
        label != null && label.isActiveAndEnabled && label.alpha > 0.01f &&
        !string.IsNullOrWhiteSpace(label.text);
}
