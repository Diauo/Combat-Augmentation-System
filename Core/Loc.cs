using System;
using Comfort.Common;
using EFT.Settings;

namespace CombatAugmentationSystem.Client.Core;

/// <summary>
/// 界面文案语言：跟随游戏界面语言（"ch" = 中文，其余回退英文）。
/// 用法：Loc.T("中文文案", "English text")。
/// </summary>
internal static class Loc
{
    internal static string Language
    {
        get
        {
            try
            {
                return Singleton<SettingsManager>.Instance?.Game?.Settings?.Language?.Value ?? "en";
            }
            catch
            {
                return "en";
            }
        }
    }

    internal static bool IsChinese => string.Equals(Language, "ch", StringComparison.OrdinalIgnoreCase);

    /// <summary>按游戏语言二选一。</summary>
    internal static string T(string zh, string en) => IsChinese ? zh : en;
}
