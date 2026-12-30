using System;

namespace CombatAugmentationSystem.Client.Visuals;

internal readonly record struct SkillBarLayout(
    bool Scan, bool Shield, bool Boost, bool Header, bool Keycap, bool Progress)
{
    internal int CardCount => (Scan ? 1 : 0) + (Shield ? 1 : 0) + (Boost ? 1 : 0);

    internal bool ShowsCard(int index) => index switch
    {
        0 => Scan,
        1 => Shield,
        2 => Boost,
        _ => false
    };
}

// 只跟踪技能栏实际展示的状态。脉冲动画、技能剩余持续时间和持续耗能不刷新计时。
internal readonly record struct SkillBarState(
    int Selected, int Key, bool LowEnergy, int? MarkedCount,
    float? ShieldLeft, float? ShieldMax, bool BoostActive, bool Cooling, bool KeyHeld);

internal readonly record struct SkillBarOptions(
    bool Enabled, SkillBarLayout Layout, bool AutoHide, float Delay, bool HideForSubtitles);

internal sealed class SkillBarVisibility
{
    private SkillBarState? _previous;
    private SkillBarOptions _options;
    private float _lastChange;

    internal bool ShouldShow(float now, SkillBarState state, SkillBarOptions options, Func<bool> hasSubtitles)
    {
        // 松键和最后一个冷却结束本身也是状态变化，从那一帧开始完整计时。
        if (_previous != state || _options != options)
        {
            _lastChange = now;
            _previous = state;
            _options = options;
        }

        if (!options.Enabled || (!options.Layout.Header && options.Layout.CardCount == 0))
            return false;
        if (state.KeyHeld)
            return true;
        if (options.AutoHide && !state.Cooling && now - _lastChange >= options.Delay)
            return false;

        // 字幕不重置计时，长对话结束后不闪回已过期的技能栏。
        return !options.HideForSubtitles || !hasSubtitles();
    }
}
