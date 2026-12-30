using EFT;
using EFT.UI;

namespace CombatAugmentationSystem.Client.Core;

/// <summary>Flea labels use the direct handbook parent, not the template's inheritance chain.</summary>
internal sealed class LootCategory
{
    private readonly Dictionary<string, string> _names = new();
    private string? _language;

    internal string Resolve(string templateId, string language)
    {
        if (_language != language)
        {
            _language = language;
            _names.Clear();
        }
        if (_names.TryGetValue(templateId, out var name)) return name;
        try
        {
            var nodes = ItemUiContext.Instance?.Handbook?.AllNodes;
            if (nodes == null || nodes.Count == 0) return ""; // UI may still be initializing
            if (nodes.TryGetValue(templateId, out var node) && node != null)
            {
                var parentId = node.Data?.ParentId ?? node.Parent?.Id;
                if (!string.IsNullOrWhiteSpace(parentId))
                {
                    string localized = parentId.Localized();
                    if (!string.IsNullOrWhiteSpace(localized) && !localized.Contains(parentId, StringComparison.Ordinal))
                        return _names[templateId] = localized;
                }
            }
        }
        catch (Exception ex) { Plugin.Dbg($"Handbook category unavailable: {ex.Message}"); }
        return _names[templateId] = ""; // Uncatalogued mod item: keep the name, never print a raw ID.
    }

    internal static string Title(string category, string name, int count)
    {
        string prefix = string.IsNullOrWhiteSpace(category) ? "" : category + "  |  ";
        return count > 1 ? $"{prefix}{name} x{count}" : prefix + name;
    }
}
