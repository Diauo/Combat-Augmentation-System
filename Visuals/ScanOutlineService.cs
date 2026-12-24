using System;
using System.Collections.Generic;
using EFT;
using EFT.InventoryLogic;
using CombatAugmentationSystem.Client.Core;
using UnityEngine;
using UnityEngine.Rendering;

namespace CombatAugmentationSystem.Client.Visuals;

/// <summary>Tracks marked players and owns the FPS and optic camera passes for one raid.</summary>
public sealed class ScanOutlineService : IDisposable
{
    private const CameraEvent HookEvent = CameraEvent.AfterForwardAlpha;

    private sealed class TrackedEntry
    {
        public Player Player = null!;
        public TargetKind Kind;
        public readonly List<RendererEntry> Renderers = new();
        public readonly Dictionary<IntPtr, SavedRendererState> SavedStates = new();
        public float NextRendererRefresh;
    }

    private struct SavedRendererState
    {
        public Renderer Renderer;
        public bool AllowOcclusion;
        public SkinnedMeshRenderer? Skinned;
        public bool UpdateWhenOffscreen;
    }

    private struct RendererEntry
    {
        public Renderer Renderer;
        public int SubmeshCount;
        public bool ForceDrawEvenIfDisabled;
    }

    private sealed class CameraAttachment : IDisposable
    {
        internal readonly Camera Camera;
        internal readonly CommandBuffer Cmd = new() { name = "CAS scan silhouettes" };
        internal readonly ScanPass Pass;

        internal CameraAttachment(Camera camera, ScanPass pass)
        {
            Camera = camera;
            Pass = pass;
        }

        public void Dispose()
        {
            try
            {
                if (Camera != null)
                    Camera.RemoveCommandBuffer(HookEvent, Cmd);
            }
            finally
            {
                Cmd.Release();
                Pass.Dispose();
            }
        }
    }

    private readonly List<TrackedEntry> _entries = new();
    private readonly HashSet<IntPtr> _seenRendererPtrs = new();
    private readonly List<IntPtr> _removed = new();
    private readonly List<ScanDraw> _draws = new();
    private readonly List<CameraAttachment> _attachments = new();
    private Shader? _solid, _colored, _ui;
    private bool _initialized;
    private bool _warned;

    internal void EnsureInitialized()
    {
        if (_initialized)
            return;

        _solid = Shader.Find("Unlit/Color");
        _colored = Shader.Find("Hidden/Internal-Colored");
        _ui = Shader.Find("UI/Default");
        _initialized = _solid != null && _solid.isSupported &&
                       _colored != null && _colored.isSupported && _ui != null && _ui.isSupported;
        if (!_initialized)
            WarnOnce($"scan shaders unavailable: solid={_solid != null}, colored={_colored != null}, ui={_ui != null}");
    }

    private void WarnOnce(string message)
    {
        if (_warned) return;
        _warned = true;
        Plugin.Log.LogWarning("[CAS] " + message);
    }

    internal void SyncMarkedTargets(IReadOnlyList<ScannedTarget> marked)
    {
        if (marked.Count == 0)
        {
            if (_entries.Count > 0 || _attachments.Count > 0)
                Clear();
            return;
        }

        if (!_initialized)
            return;

        if (_attachments.Count != 0)
            PruneCameras(CameraResolver.Resolve(), CameraResolver.ResolveOptic());

        float now = Time.unscaledTime;

        for (int i = _entries.Count - 1; i >= 0; i--)
        {
            var e = _entries[i];
            if (Il2CppCompat.IsNull(e.Player) || !ContainsPlayer(marked, e.Player))
            {
                RestoreEntryStates(e);
                _entries.RemoveAt(i);
            }
        }

        for (int i = 0; i < marked.Count; i++)
        {
            var t = marked[i];
            if (Il2CppCompat.IsNull(t.Player) || !t.IsAlive)
                continue;

            var entry = FindEntry(t.Player);
            if (entry == null)
            {
                entry = new TrackedEntry
                {
                    Player = t.Player,
                    Kind = t.Kind,
                    NextRendererRefresh = 0f,
                };
                _entries.Add(entry);
            }
            else
            {
                entry.Player = t.Player;
                entry.Kind = t.Kind;
            }

            if (now >= entry.NextRendererRefresh)
            {
                entry.NextRendererRefresh = now + 0.35f;
                CollectPlayerRenderers(entry);
            }
        }
    }

    internal void Clear()
    {
        PruneCameras(null, null);
        RestoreAllEntryStates();
        _entries.Clear();
        _draws.Clear();
        _warned = false;
    }

    private void PruneCameras(Camera? fps, Camera? optic)
    {
        for (int i = _attachments.Count - 1; i >= 0; --i)
        {
            var att = _attachments[i];
            if (att.Camera != null && (Il2CppCompat.Same(att.Camera, fps) || Il2CppCompat.Same(att.Camera, optic)))
                continue;
            _attachments.RemoveAt(i);
            try { att.Dispose(); }
            catch (Exception ex) { WarnOnce($"scan camera cleanup failed: {ex.Message}"); }
        }
    }

    internal void OnCameraPreCull(Camera cam)
    {
        if (!_initialized || _entries.Count == 0 || cam == null)
            return;

        CameraAttachment? att = null;
        foreach (var current in _attachments)
            if (Il2CppCompat.Same(current.Camera, cam))
                att = current;

        try
        {
            _draws.Clear();
            foreach (var entry in _entries)
            {
                if (Il2CppCompat.IsNull(entry.Player) || !(entry.Player.HealthController?.IsAlive ?? false))
                    continue;

                // Use one depth for the entire actor, including the muzzle and backpack.
                var centre = entry.Player.Transform.position + Vector3.up * 0.9f;
                float depth = cam.WorldToViewportPoint(centre).z;
                foreach (var re in entry.Renderers)
                {
                    var renderer = re.Renderer;
                    if (renderer == null || !renderer.gameObject.activeInHierarchy ||
                        (!re.ForceDrawEvenIfDisabled && !renderer.enabled))
                        continue;
                    _draws.Add(new ScanDraw(renderer, re.SubmeshCount, (int)entry.Kind, depth));
                }
            }

            if (_draws.Count == 0)
            {
                att?.Cmd.Clear();
                WarnOnce("no drawable meshes for marked targets");
                return;
            }

            if (att == null)
            {
                att = new CameraAttachment(cam, new ScanPass(_solid!, _colored!, _ui!));
                cam.AddCommandBuffer(HookEvent, att.Cmd);
                _attachments.Add(att);
                Plugin.Log.LogInfo($"[CAS] scan overlay on '{cam.name}' ({cam.scaledPixelWidth}x{cam.scaledPixelHeight}, " +
                                   $"targets={_entries.Count}, renderers={_draws.Count})");
            }

            att.Pass.Record(att.Cmd, cam, _draws,
                RzConfig.PmcChamColor.Value, RzConfig.ScavChamColor.Value, RzConfig.BossChamColor.Value,
                RzConfig.OutlineWidthPx.Value, RzConfig.ChamsOpacity.Value);
        }
        catch (Exception ex)
        {
            // Never submit a half-recorded pass (it may still have a private target bound).
            att?.Cmd.Clear();
            if (att != null && !_attachments.Contains(att))
                att.Dispose();
            WarnOnce($"scan overlay failed on '{cam.name}': {ex}");
        }
    }

    private void CollectPlayerRenderers(TrackedEntry entry)
    {
        entry.Renderers.Clear();
        _seenRendererPtrs.Clear();
        var body = entry.Player.PlayerBody;
        try
        {
            if (body != null)
                CollectSkins(entry, body);
        }
        catch (Exception ex)
        {
            Plugin.Dbg($"scan LOD collection failed: {ex.Message}");
        }

        try
        {
            // Custom characters may expose no LoddedSkin, or the IL2CPP collection may be stale.
            if (entry.Renderers.Count == 0)
            {
                foreach (var skin in entry.Player.GetComponentsInChildren<SkinnedMeshRenderer>())
                    TryAddRenderer(entry, skin, forceIfDisabled: false);
            }

            var slotViews = body != null ? body.SlotViews : null;
            if (slotViews != null)
            {
                int count = slotViews.Count;
                for (int i = 0; i < count; i++)
                {
                    var sv = slotViews.GetByIndex(i);
                    if (sv == null || !IsBodyGearSlot(sv.EquipmentSlot))
                        continue;

                    var slotRenderers = sv.Renderers;
                    if (slotRenderers == null)
                        continue;

                    for (int r = 0; r < slotRenderers.Length; r++)
                        TryAddRenderer(entry, slotRenderers[r], forceIfDisabled: false);
                }
            }
        }
        catch (Exception ex)
        {
            WarnOnce($"scan body collection failed: {ex.Message}");
        }

        // The held gun and its attachments live on the hands controller, outside BodySkins.
        try
        {
            var hands = entry.Player.HandsController?.ControllerGameObject;
            if (hands != null && entry.Player.IsWeaponOrKnifeInHands && !Il2CppCompat.Same(hands, entry.Player.gameObject))
            {
                foreach (var part in hands.GetComponentsInChildren<Renderer>())
                {
                    if (part != null && part.enabled && part.shadowCastingMode != ShadowCastingMode.ShadowsOnly)
                        TryAddRenderer(entry, part, forceIfDisabled: false);
                }
            }
        }
        catch (Exception ex)
        {
            Plugin.Dbg($"scan weapon collection failed: {ex.Message}");
        }

        // A dropped gun, changed armour or a previous LOD may be reused before the mark expires.
        _removed.Clear();
        foreach (var pair in entry.SavedStates)
        {
            if (!_seenRendererPtrs.Contains(pair.Key))
            {
                RestoreState(pair.Value);
                _removed.Add(pair.Key);
            }
        }
        foreach (var ptr in _removed)
            entry.SavedStates.Remove(ptr);
    }

    private void CollectSkins(TrackedEntry entry, PlayerBody body)
    {
        var skins = body.BodySkins;
        if (skins == null)
            return;

        foreach (var pair in skins)
        {
            var skin = pair.Value;
            if (skin == null)
                continue;

            // Prefer the active LOD. If the game disables all LODs behind a wall, DrawRenderer
            // can still submit the highest-detail mesh without enabling it in the scene.
            var lods = skin._lods;
            SkinnedMeshRenderer? chosen = null;
            if (lods != null)
            {
                for (int i = 0; i < lods.Length; i++)
                {
                    var candidate = lods[i]?.SkinnedMeshRenderer;
                    if (candidate == null || !candidate.gameObject.activeInHierarchy)
                        continue;
                    chosen ??= candidate;
                    if (candidate.enabled)
                    {
                        chosen = candidate;
                        break;
                    }
                }
            }
            if (chosen != null)
                TryAddRenderer(entry, chosen, forceIfDisabled: true);
            else
                foreach (var renderer in Il2CppCompat.Enumerate(skin.GetRenderers()))
                    TryAddRenderer(entry, renderer, forceIfDisabled: true);
        }
    }

    private void TryAddRenderer(TrackedEntry entry, Renderer? renderer, bool forceIfDisabled)
    {
        if (Il2CppCompat.IsNull(renderer))
            return;

        if (!_seenRendererPtrs.Add(renderer!.Pointer))
            return;

        int subMeshCount;
        var skinned = Il2CppCompat.TryCast<SkinnedMeshRenderer>(renderer);
        if (skinned != null)
        {
            var mesh = skinned.sharedMesh;
            if (mesh == null)
                return;
            subMeshCount = mesh.subMeshCount;
        }
        else
        {
            var meshRenderer = Il2CppCompat.TryCast<MeshRenderer>(renderer);
            if (meshRenderer == null)
                return;

            var mf = renderer.GetComponent<MeshFilter>();
            if (mf == null || mf.sharedMesh == null)
                return;
            subMeshCount = mf.sharedMesh.subMeshCount;
        }

        if (subMeshCount == 0)
            return;

        EnsureSkinningActive(entry, renderer, skinned);

        entry.Renderers.Add(new RendererEntry
        {
            Renderer = renderer,
            SubmeshCount = subMeshCount,
            ForceDrawEvenIfDisabled = forceIfDisabled,
        });
    }

    private static void EnsureSkinningActive(TrackedEntry entry, Renderer renderer, SkinnedMeshRenderer? skinned)
    {
        try
        {
            var ptr = renderer.Pointer;
            if (!entry.SavedStates.ContainsKey(ptr))
            {
                entry.SavedStates[ptr] = new SavedRendererState
                {
                    Renderer = renderer,
                    AllowOcclusion = renderer.allowOcclusionWhenDynamic,
                    Skinned = skinned,
                    UpdateWhenOffscreen = skinned != null && skinned.updateWhenOffscreen,
                };
            }

            if (renderer.allowOcclusionWhenDynamic)
                renderer.allowOcclusionWhenDynamic = false;
            if (skinned != null && !skinned.updateWhenOffscreen)
                skinned.updateWhenOffscreen = true;
        }
        catch (Exception ex)
        {
            Plugin.Dbg($"scan offscreen skinning unavailable: {ex.Message}");
        }
    }

    private static void RestoreState(SavedRendererState state)
    {
        try
        {
            if (state.Renderer != null)
                state.Renderer.allowOcclusionWhenDynamic = state.AllowOcclusion;
            if (state.Skinned != null)
                state.Skinned.updateWhenOffscreen = state.UpdateWhenOffscreen;
        }
        catch (Exception ex)
        {
            Plugin.Dbg($"scan renderer restore failed: {ex.Message}");
        }
    }

    private static void RestoreEntryStates(TrackedEntry entry)
    {
        foreach (var state in entry.SavedStates.Values)
            RestoreState(state);
        entry.SavedStates.Clear();
    }

    private void RestoreAllEntryStates()
    {
        for (int i = 0; i < _entries.Count; i++)
            RestoreEntryStates(_entries[i]);
    }

    private static bool IsBodyGearSlot(EquipmentSlot slot) => slot switch
    {
        EquipmentSlot.FirstPrimaryWeapon => true,
        EquipmentSlot.SecondPrimaryWeapon => true,
        EquipmentSlot.Holster => true,
        EquipmentSlot.Scabbard => true,
        EquipmentSlot.Headwear => true,
        EquipmentSlot.Earpiece => true,
        EquipmentSlot.FaceCover => true,
        EquipmentSlot.Eyewear => true,
        EquipmentSlot.ArmorVest => true,
        EquipmentSlot.TacticalVest => true,
        EquipmentSlot.Backpack => true,
        EquipmentSlot.ArmBand => true,
        _ => false,
    };

    private static bool ContainsPlayer(IReadOnlyList<ScannedTarget> list, Player player)
    {
        for (int i = 0; i < list.Count; i++)
        {
            if (Il2CppCompat.Same(list[i].Player, player))
                return true;
        }

        return false;
    }

    private TrackedEntry? FindEntry(Player player)
    {
        for (int i = 0; i < _entries.Count; i++)
        {
            if (Il2CppCompat.Same(_entries[i].Player, player))
                return _entries[i];
        }

        return null;
    }

    public void Dispose() => Clear();
}
