using UnityEngine;
using UnityEngine.Sprites;
using UnityEngine.UI;

namespace AuctionRemake.UI
{
    /// <summary>将地块底图替换为四边虚线，保留原有点击区域和子节点底色。</summary>
    [DisallowMultipleComponent, RequireComponent(typeof(Image))]
    public sealed class AuctionDashedBorder : BaseMeshEffect
    {
        /// <summary>在格子四角对齐线段，随单格大小缩放，关闭效果时恢复原始图像。</summary>
        public override void ModifyMesh(VertexHelper mesh)
        {
            if (!IsActive()) return;
            var image = (Image)graphic;
            var rect = image.GetPixelAdjustedRect();
            mesh.Clear();
            if (rect.width <= 0 || rect.height <= 0) return;

            // 取底图中心的纯色像素，避免把圆角纹理拉伸到每条短线。
            var uv = image.sprite != null ? DataUtility.GetOuterUV(image.sprite) : new Vector4(0, 0, 1, 1);
            var center = new Vector2((uv.x + uv.z) / 2, (uv.y + uv.w) / 2);
            float thickness = Mathf.Clamp(rect.width / 24f, 1f, 2.5f);
            const int periods = 5;
            for (int i = 0; i <= periods; i++)
            {
                float start = Mathf.Max(0, (i - 0.31f) / periods);
                float end = Mathf.Min(1, (i + 0.31f) / periods);
                float x = rect.xMin + start * rect.width, y = rect.yMin + start * rect.height;
                float w = (end - start) * rect.width, h = (end - start) * rect.height;
                AddDash(mesh, center, image.color, x, rect.yMin, w, thickness);
                AddDash(mesh, center, image.color, x, rect.yMax - thickness, w, thickness);
                AddDash(mesh, center, image.color, rect.xMin, y, thickness, h);
                AddDash(mesh, center, image.color, rect.xMax - thickness, y, thickness, h);
            }
        }

        /// <summary>用两个三角形绘制一段短线，所有线段共用同一个网格。</summary>
        private static void AddDash(VertexHelper mesh, Vector2 uv, Color32 color, float x, float y, float w, float h)
        {
            int first = mesh.currentVertCount;
            mesh.AddVert(new Vector3(x, y), color, uv);
            mesh.AddVert(new Vector3(x, y + h), color, uv);
            mesh.AddVert(new Vector3(x + w, y + h), color, uv);
            mesh.AddVert(new Vector3(x + w, y), color, uv);
            mesh.AddTriangle(first, first + 1, first + 2);
            mesh.AddTriangle(first, first + 2, first + 3);
        }
    }
}
