using UnityEngine;

namespace CombatAugmentationSystem.Client.Visuals;

internal sealed partial class ShieldVisual
{
    // 对齐正面垂直窗口中心（Y = 0.92m ~ 1.38m 的中上部 1.18m），让正面垂直区域正对玩家视线
    private const float SightlineY = 1.18f;

    // 12 个顶点，以正面视窗的瞄准高度为原点。
    private const int V_TL = 0, V_TR = 1, V_UL = 2, V_UR = 3, V_LL = 4, V_LR = 5;
    private const int V_BL = 6, V_BR = 7, V_WLT = 8, V_WLB = 9, V_WRT = 10, V_WRB = 11;

    private static readonly Vector3[] BaseVertices =
    {
        new(-0.45f, 1.90f - SightlineY, 0.50f), // 0: TL  (+0.72m)
        new(+0.45f, 1.90f - SightlineY, 0.50f), // 1: TR  (+0.72m)
        new(-0.45f, 1.38f - SightlineY, 0.78f), // 2: UL  (+0.20m，正面垂直区上沿)
        new(+0.45f, 1.38f - SightlineY, 0.78f), // 3: UR  (+0.20m)
        new(-0.45f, 0.92f - SightlineY, 0.78f), // 4: LL  (-0.26m，正面垂直区下沿)
        new(+0.45f, 0.92f - SightlineY, 0.78f), // 5: LR  (-0.26m)
        new(-0.45f, 0.40f - SightlineY, 0.50f), // 6: BL  (-0.78m)
        new(+0.45f, 0.40f - SightlineY, 0.50f), // 7: BR  (-0.78m)
        new(-0.90f, 1.68f - SightlineY, 0.30f), // 8: WLT (+0.50m)
        new(-0.90f, 0.62f - SightlineY, 0.30f), // 9: WLB (-0.56m)
        new(+0.90f, 1.68f - SightlineY, 0.30f), // 10: WRT (+0.50m)
        new(+0.90f, 0.62f - SightlineY, 0.30f), // 11: WRB (-0.56m)
    };

    private readonly struct FacetDef
    {
        public readonly int[] Indices;
        public readonly float AlphaMul;
        public readonly float BrightnessMul;

        public FacetDef(float alphaMul, float brightnessMul, params int[] indices)
        {
            AlphaMul = alphaMul;
            BrightnessMul = brightnessMul;
            Indices = indices;
        }
    }

    // 玻璃材质双面可见；下方单独计算单面物理网格的绕序。
    private static readonly FacetDef[] Facets =
    {
        // 中段上内收面
        new(0.75f, 0.96f, V_TL, V_TR, V_UR, V_UL),
        // 中段正面竖直装甲窗（正对视线：最通透，确保举枪瞄准零遮挡感）
        new(0.32f, 0.96f, V_UL, V_UR, V_LR, V_LL),
        // 中段下内收面
        new(0.85f, 0.92f, V_LL, V_LR, V_BR, V_BL),
        // 左侧翼上三角
        new(0.75f, 1.05f, V_TL, V_UL, V_WLT),
        // 左侧翼中梯形（47° 后掠竖直面）
        new(0.95f, 1.08f, V_UL, V_LL, V_WLB, V_WLT),
        // 左侧翼下三角
        new(0.90f, 0.96f, V_LL, V_BL, V_WLB),
        // 右侧翼上三角
        new(0.75f, 1.05f, V_TR, V_WRT, V_UR),
        // 右侧翼中梯形（47° 后掠竖直面）
        new(0.95f, 1.08f, V_UR, V_WRT, V_WRB, V_LR),
        // 右侧翼下三角
        new(0.90f, 0.96f, V_LR, V_WRB, V_BR),
    };

    // 20 条结构棱边（true = 外轮廓加粗棱边，false = 内部折缝细棱边）
    private static readonly (int A, int B, bool Outer)[] Edges =
    {
        // 外廓 8 边
        (V_TL, V_TR, true),
        (V_TR, V_WRT, true),
        (V_WRT, V_WRB, true),
        (V_WRB, V_BR, true),
        (V_BR, V_BL, true),
        (V_BL, V_WLB, true),
        (V_WLB, V_WLT, true),
        (V_WLT, V_TL, true),
        // 内部折缝 12 边
        (V_UL, V_UR, false),
        (V_LL, V_LR, false),
        (V_TL, V_UL, false),
        (V_UL, V_LL, false),
        (V_LL, V_BL, false),
        (V_TR, V_UR, false),
        (V_UR, V_LR, false),
        (V_LR, V_BR, false),
        (V_UL, V_WLT, false),
        (V_LL, V_WLB, false),
        (V_UR, V_WRT, false),
        (V_LR, V_WRB, false),
    };

    internal static (Vector3[] Vertices, int[] Indices) CollisionGeometry()
    {
        var pivot = new Vector3(0f, -0.03f, 0.30f);
        var vertices = new Vector3[BaseVertices.Length];
        for (int i = 0; i < vertices.Length; i++)
            vertices[i] = pivot + (BaseVertices[i] - pivot) * 1.06f;

        var indices = new List<int>(42);
        foreach (var facet in Facets)
        {
            var face = facet.Indices;
            int a = face[0];
            for (int i = 1; i < face.Length - 1; i++)
            {
                int b = face[i], c = face[i + 1];
                // PhysX uses winding, not the normal saved for impact effects. The origin
                // is inside the wedge, so it must lie on the back of every triangle.
                var normal = Vector3.Cross(vertices[b] - vertices[a], vertices[c] - vertices[a]);
                if (Vector3.Dot(normal, vertices[a]) < 0f)
                    (b, c) = (c, b);
                indices.Add(a);
                indices.Add(b);
                indices.Add(c);
            }
        }
        return (vertices, indices.ToArray());
    }
}
