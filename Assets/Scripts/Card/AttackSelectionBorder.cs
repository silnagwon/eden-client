using UnityEngine;
using UnityEngine.UI;

/// <summary>화면 외곽에서 안쪽으로 투명해지는 테두리입니다. 별도 텍스처가 필요 없습니다.</summary>
[RequireComponent(typeof(CanvasRenderer))]
public sealed class AttackSelectionBorder : MaskableGraphic
{
    protected override void OnPopulateMesh(VertexHelper mesh)
    {
        mesh.Clear();
        Rect r = rectTransform.rect;
        float inset = Mathf.Min(r.width, r.height) * 0.15f;
        AddCorners(mesh, r, color);
        Color inner = color;
        inner.a = 0f;
        AddCorners(mesh, Rect.MinMaxRect(r.xMin + inset, r.yMin + inset,
            r.xMax - inset, r.yMax - inset), inner);

        for (int i = 0; i < 4; i++)
        {
            int next = (i + 1) % 4;
            mesh.AddTriangle(i, next, next + 4);
            mesh.AddTriangle(i, next + 4, i + 4);
        }
    }

    private static void AddCorners(VertexHelper mesh, Rect rect, Color tint)
    {
        mesh.AddVert(new Vector2(rect.xMin, rect.yMin), tint, Vector2.zero);
        mesh.AddVert(new Vector2(rect.xMin, rect.yMax), tint, Vector2.zero);
        mesh.AddVert(new Vector2(rect.xMax, rect.yMax), tint, Vector2.zero);
        mesh.AddVert(new Vector2(rect.xMax, rect.yMin), tint, Vector2.zero);
    }
}
