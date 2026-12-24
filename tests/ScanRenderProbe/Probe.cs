using BepInEx;
using BepInEx.Unity.IL2CPP;
using UnityEngine;
using UnityEngine.Rendering;
using Il2CppInterop.Runtime.Injection;
using CombatAugmentationSystem.Client.Visuals;

[BepInPlugin("com.cas.probe", "ScannerProbe", "1.0.0")]
public sealed class ProbePlugin : BasePlugin
{
    public override void Load()
    {
        if (!Application.isBatchMode || !Environment.GetCommandLineArgs().Contains("-casScanProbe"))
            return;
        ClassInjector.RegisterTypeInIl2Cpp<RunTest>();
        AddComponent<RunTest>();
    }
}

public sealed class RunTest : MonoBehaviour
{
    public RunTest(IntPtr ptr) : base(ptr) { }
    private void Update()
    {
        enabled = false;
        try
        {
            Directory.CreateDirectory("ScanProbe");
            File.WriteAllText("ScanProbe/measurements.txt", "");
            Run();
            File.WriteAllText("ScanProbe/result.txt", "PASS");
        }
        catch (Exception ex)
        {
            File.WriteAllText("ScanProbe/result.txt", ex.ToString());
        }
        Application.Quit();
    }

    [Il2CppInterop.Runtime.Attributes.HideFromIl2Cpp]
    private static void Run()
    {
        var solid = Shader.Find("Unlit/Color");
        using var pass = new ScanPass(solid, Shader.Find("Hidden/Internal-Colored"), Shader.Find("UI/Default"));
        var cam = new GameObject().AddComponent<Camera>();
        cam.enabled = false;
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = new Color(.11f, .14f, .17f);
        cam.cullingMask = 1 << 30;
        cam.fieldOfView = 30;
        cam.nearClipPlane = 0.1f;
        cam.farClipPlane = 1000;
        var targets = new List<ScanDraw>();
        var roots = new List<Transform>();
        Renderer Shape(int id, PrimitiveType type, float x, float y, float z, float w, float h, float d, Color c, float tilt = 0)
        {
            var go = GameObject.CreatePrimitive(type);
            go.layer = 30;
            go.transform.position = new Vector3(x, y, z);
            go.transform.localScale = new Vector3(w, h, d);
            go.transform.rotation = Quaternion.Euler(0f, 0f, tilt);
            var r = go.GetComponent<Renderer>();
            r.sharedMaterial = new Material(solid) { color = c };
            if (type == PrimitiveType.Capsule)
            {
                // Exercise the skinned draw path as well as regular weapon/gear meshes.
                var child = new GameObject("Skinned part") { layer = 30 };
                child.transform.SetParent(go.transform, false);
                var skinned = child.AddComponent<SkinnedMeshRenderer>();
                skinned.sharedMesh = go.GetComponent<MeshFilter>().sharedMesh;
                skinned.sharedMaterial = r.sharedMaterial;
                skinned.updateWhenOffscreen = true;
                r.enabled = false;
                r = skinned;
            }
            if (id >= 0)
            {
                targets.Add(new ScanDraw(r, 1, id, 5f));
                roots.Add(go.transform);
            }
            return r;
        }
        var olive = new Color(.35f, .40f, .26f);
        var sand = new Color(.67f, .54f, .38f);
        var skin = new Color(.84f, .62f, .48f);
        var dark = new Color(.12f, .13f, .10f);
        var wall = new Color(.26f, .28f, .30f);
        for (int k = 0; k < 3; k++)
        {
            float x = (k - 1) * 1.5f;
            void Part(PrimitiveType t, float dx, float y, float z, float w, float h, float d, Color c, float tilt = 0) =>
                Shape(k, t, x + dx, y, 5 + z, w, h, d, c, tilt);
            const PrimitiveType box = PrimitiveType.Cube, round = PrimitiveType.Sphere, limb = PrimitiveType.Capsule;
            Part(round, 0, .77f, 0, .28f, .35f, .29f, skin);
            Part(round, 0, .87f, 0, .34f, .20f, .33f, olive);
            Part(box, 0, .75f, -.135f, .235f, .055f, .05f, dark);
            Part(limb, 0, .26f, 0, .44f, .44f, .3f, olive);
            Part(box, 0, .35f, -.10f, .36f, .34f, .18f, sand);
            Part(box, 0, .275f, -.22f, .29f, .16f, .08f, olive);
            Part(limb, -.245f, .32f, 0, .135f, .225f, .135f, olive, -25);
            Part(limb, .225f, .37f, 0, .135f, .225f, .135f, olive, 25);
            Part(limb, -.18f, .24f, -.24f, .12f, .22f, .12f, sand, 52);
            Part(box, .22f, .37f, -.36f, .74f, .09f, .085f, dark, 5);
            Part(box, .62f, .40f, -.36f, .18f, .034f, .034f, dark, 5);
            Part(box, .22f, .28f, -.36f, .08f, .14f, .085f, dark, 12);
            Part(limb, -.14f, -.46f, 0, .181f, .477f, .211f, olive, -8);
            Part(limb, .14f, -.46f, 0, .181f, .477f, .211f, olive, 8);
            Part(box, -.193f, -.89f, -.04f, .17f, .14f, .28f, dark);
            Part(box, .193f, -.89f, -.04f, .17f, .14f, .28f, dark);
        }
        var half = Shape(-1, PrimitiveType.Cube, 0, -.485f, 3, .89f, .96f, .1f, wall);
        var full = Shape(-1, PrimitiveType.Cube, 1.025f, 0, 3, 1.13f, 1.54f, .1f, wall);
        const CameraEvent hook = CameraEvent.AfterForwardAlpha;
        var cmd = new CommandBuffer { name = "CAS render probe" };
        Color32[] Capture(string name, Rect? crop = null)
        {
            cam.Render();
            var rt = cam.targetTexture;
            var prev = RenderTexture.active;
            RenderTexture.active = rt;
            var region = crop ?? new Rect(0, 0, rt.width, rt.height);
            var tex = new Texture2D((int)region.width, (int)region.height, TextureFormat.RGB24, false);
            tex.ReadPixels(region, 0, 0);
            tex.Apply();
            RenderTexture.active = prev;
            File.WriteAllBytes($"ScanProbe/{name}.png", ImageConversion.EncodeToPNG(tex));
            return tex.GetPixels32();
        }

        void Record(List<ScanDraw> meshes, float width = 3f) =>
            pass.Record(cmd, cam, meshes, new Color(.95f, .24f, .22f), new Color(.96f, .78f, .16f),
                new Color(.92f, .22f, .85f), width, .75f);

        cam.allowMSAA = false;
        cam.renderingPath = RenderingPath.DeferredShading;
        cam.targetTexture = new RenderTexture(1080, 540, 24, RenderTextureFormat.ARGB32);
        half.enabled = full.enabled = false;
        var uncovered = Capture("uncovered");
        half.enabled = full.enabled = true;
        var baseline = Capture("baseline");

        Record(targets);
        Camera.CameraCallback attach = (Camera.CameraCallback)(Action<Camera>)(camera =>
        {
            if (camera.Pointer == cam.Pointer)
                camera.AddCommandBuffer(hook, cmd);
        });
        Camera.onPreCull += attach;
        var scan = Capture("scan");
        Camera.onPreCull -= attach;
        Verify(uncovered, baseline, scan);

        Record(new());
        var expired = Capture("expired");
        if (!baseline.SequenceEqual(expired))
            throw new Exception("Clearing the mark left residual pixels");

        cam.targetTexture = new RenderTexture(512, 512, 24, RenderTextureFormat.DefaultHDR);
        cam.fieldOfView = 23;
        Record(targets, 2.2f);
        Capture("optic");

        cam.renderingPath = RenderingPath.Forward;
        cam.fieldOfView = 30;
        cam.targetTexture = new RenderTexture(1080, 540, 24, RenderTextureFormat.DefaultHDR);
        Record(targets);
        Verify(uncovered, baseline, Capture("forward"));

        // Recreate the FPS camera resolution and the reported 9 m and 40 m distances.
        // Compare three radii in a single frame, including a partially covered middle target.
        cam.targetTexture = new RenderTexture(1505, 847, 24);
        cam.fieldOfView = 90f;
        float[] depths = { 9f, 15f, 40f };
        var original = roots.Select(root => root.position).ToArray();
        for (int i = 0; i < targets.Count; ++i)
        {
            int actor = targets[i].Group;
            float z = depths[actor];
            float dx = (actor - 1) * (120f * z / 423.5f - 1.5f);
            roots[i].position = original[i] + new Vector3(dx, 0, z - 5f);
            targets[i] = targets[i] with { TargetDepth = z };
        }
        var strip = new Rect(572, 348, 360, 150);
        cmd.Clear();
        half.enabled = full.enabled = false;
        var silhouettes = Capture("distances-clear", strip);
        half.enabled = full.enabled = true;
        var covered = Capture("distances-baseline", strip);
        Record(targets.Select(d => d with { TargetDepth = 5f }).ToList());
        Capture("distances-fixed", strip);
        Record(targets);
        var scaled = Capture("distances-scaled", strip);
        Verify(silhouettes, covered, scaled);
        VerifyWidths(cam, depths, silhouettes, scaled, strip, 3, 2, 1);

        // Apply the F12 minimum live without resetting the camera or its cached meshes.
        Record(targets, 1f);
        var thin = Capture("distances-minimum", strip);
        Verify(silhouettes, covered, thin);
        VerifyWidths(cam, depths, silhouettes, thin, strip, 1, 1, 1);

        // Narrow the FOV without moving the actors. The 40 m target now fills more pixels.
        cam.fieldOfView = 25f;
        cmd.Clear();
        half.enabled = full.enabled = false;
        var zoomClear = Capture("zoom-clear");
        half.enabled = full.enabled = true;
        Record(targets);
        var zoomRect = new Rect(0, 0, 1505, 847);
        VerifyWidths(cam, depths, zoomClear, Capture("zoom"), zoomRect, 3, 3, 3);
        Record(targets, 1f);
        VerifyWidths(cam, depths, zoomClear, Capture("zoom-minimum"), zoomRect, 1, 1, 1);
        Record(targets, 5f);
        VerifyWidths(cam, depths, zoomClear, Capture("zoom-maximum"), zoomRect, 5, 5, 5);

        for (int i = 0; i < targets.Count; ++i)
        {
            roots[i].position = original[i];
            targets[i] = targets[i] with { TargetDepth = 5f };
        }
        cam.fieldOfView = 30f;
        cam.targetTexture = new RenderTexture(1080, 540, 24) { antiAliasing = 4 };
        cam.allowMSAA = true;
        QualitySettings.antiAliasing = 4;
        Record(targets);
        Capture("msaa");
        cam.RemoveCommandBuffer(hook, cmd);
        cmd.Release();
    }

    [Il2CppInterop.Runtime.Attributes.HideFromIl2Cpp]
    private static void VerifyWidths(Camera cam, float[] depths, Color32[] clear, Color32[] marked, Rect crop, params int[] expected)
    {
        int w = (int)crop.width;
        var projection = new ScanProjection(cam, expected.Max());
        var canvas = new Rect(-960, -540, 1920, 1080);
        for (int actor = 0; actor < expected.Length; ++actor)
        {
            int top = -1, rim = -1;
            for (int i = 0; i < clear.Length; ++i)
            {
                if ((i % w) * expected.Length / w != actor)
                    continue;
                if (!clear[i].Equals(clear[0]))
                    top = i / w;
                if (marked[i].r > 200 && (marked[i].g < 100 || marked[i].b < 100))
                    rim = i / w;
            }
            if (top < 0 || rim - top != expected[actor])
                throw new Exception($"Actor {actor} expected {expected[actor]} px, measured {rim - top} px");

            // The entire original 15-unit marker box must sit clear of the measured outline.
            Vector3 Project(float y) => cam.WorldToViewportPoint(new Vector3(0, y, depths[actor]));
            float centre = projection.MarkerY(canvas, Project(.77f), Project(.26f), Project(0));
            float bottom = (centre - 7.5f - canvas.yMin) / canvas.height * cam.scaledPixelHeight;
            float gap = bottom - (crop.yMin + rim + 1);
            if (gap < 3f || ScanProjection.ChevronSize != 15f)
                throw new Exception($"Actor {actor} has invalid chevron size or clearance ({gap:F1} px)");
            var high = Project(.77f);
            high.y = 0.999f;
            if (projection.MarkerY(canvas, high, default, default) < canvas.yMax + 7.5f)
                throw new Exception("Marker folds onto the head at the top of the viewport");
            File.AppendAllText("ScanProbe/measurements.txt",
                $"{cam.fieldOfView:F0} deg, setting {expected.Max()} px, {depths[actor]} m: {rim - top} px outline, {gap:F1} px clearance\n");
        }
    }

    [Il2CppInterop.Runtime.Attributes.HideFromIl2Cpp]
    private static void Verify(Color32[] uncovered, Color32[] baseline, Color32[] scan)
    {
        int visible = 0, hidden = 0;
        var outlines = new HashSet<Color32>();
        var stripes = new HashSet<Color32>();
        for (int i = 0; i < uncovered.Length; i++)
        {
            bool changed = !baseline[i].Equals(scan[i]);
            if (uncovered[i].Equals(uncovered[0]))
            {
                if (changed) outlines.Add(scan[i]);
            }
            else if (uncovered[i].Equals(baseline[i]))
            {
                if (changed) throw new Exception($"Visible pixel {i} was modified");
                visible++;
            }
            else
            {
                if (!changed) throw new Exception($"Missing hatching at pixel {i}");
                stripes.Add(scan[i]);
                hidden++;
            }
        }
        if (!outlines.Any(c => c.r > 200 && c.g < 100 && c.b < 100) ||
            !outlines.Any(c => c.r > 200 && c.g > 150 && c.b < 100) ||
            !outlines.Any(c => c.r > 200 && c.g < 100 && c.b > 150))
            throw new Exception("Missing red, yellow or magenta outer contour");

        if (stripes.Any(c => Math.Abs(c.r - c.g) > 4 || Math.Abs(c.g - c.b) > 4))
            throw new Exception("Hatching is tinted by a faction colour");

        if (visible == 0 || hidden == 0 || outlines.Count != 3 || stripes.Count != 2)
            throw new Exception($"Unexpected coverage: visible={visible}, hidden={hidden}, colours={outlines.Count}, stripes={stripes.Count}");
    }
}
