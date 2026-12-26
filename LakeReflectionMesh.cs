using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
namespace NuclearOcean
{
    internal sealed class LakeReflectionMesh : ReflectionOverlay
    {
        private const float DepthBandRatio = 1.15f; 
        private const float TilePx = 128f;
        private readonly List<Vector3> _verts = new List<Vector3>(16384);
        private readonly List<Vector2> _uvs = new List<Vector2>(16384);
        private readonly List<Color32> _colors = new List<Color32>(16384);
        private readonly List<int> _tris = new List<int>(32768);
        private readonly Vector3[] _view = new Vector3[16], _band = new Vector3[16], _column = new Vector3[16],
            _tile = new Vector3[16], _temp = new Vector3[16];
        private ReflectionShading _shading;
        private Vector4 _rowX, _rowY, _rowW; 
        private bool _reflect;
        private Vector3 _camPos;
        private float _near;
        private int _columns, _rows;
        internal LakeReflectionMesh(string name, Material depth, Material mat) : base(name, mat)
        {
            if ((object)depth != null && (object)mat != null) Renderer.sharedMaterials = new[] { depth, mat };
            MeshData.indexFormat = IndexFormat.UInt32;
        }
        internal void Begin(Camera cam, Vector3 camPos, float planeY, Color envReflTint, float reflMaster, float altFade)
        {
            Place(camPos, planeY);
            _camPos = camPos;
            _shading = new ReflectionShading(envReflTint, reflMaster, altFade);
            Matrix4x4 viewProj = cam.projectionMatrix * cam.worldToCameraMatrix * Matrix4x4.Translate(camPos);
            _rowX = viewProj.GetRow(0);
            _rowY = viewProj.GetRow(1);
            _rowW = viewProj.GetRow(3);
            _near = cam.nearClipPlane;
            _columns = Mathf.Max(1, Mathf.CeilToInt(cam.pixelWidth / TilePx));
            _rows = Mathf.Max(1, Mathf.CeilToInt(cam.pixelHeight / TilePx));
            _verts.Clear();
            _uvs.Clear();
            _colors.Clear();
            _tris.Clear();
        }
        internal void Add(Vector3[] corners, Matrix4x4 localToWorld, WaterSheet sheet, float planeY, bool reflect)
        {
            _reflect = reflect;
            float meshY = _camPos.y - planeY; 
            Vector4 near = _rowW;
            near.w -= _near;
            for (int t = 0; t + 2 < corners.Length; t += 3)
            {
                for (int k = 0; k < 3; k++)
                {
                    Vector3 w = localToWorld.MultiplyPoint3x4(corners[t + k]);
                    _view[k] = new Vector3(w.x - _camPos.x, sheet.HeightAt(w.x, w.z) - _camPos.y, w.z - _camPos.z);
                }
                int n = Cut(_view, 3, near, _temp);
                n = Cut(_temp, n, _rowW + _rowX, _view);
                n = Cut(_view, n, _rowW - _rowX, _temp);
                n = Cut(_temp, n, _rowW + _rowY, _view);
                n = Cut(_view, n, _rowW - _rowY, _temp);
                if (n < 3) continue;
                if (!reflect)
                {
                    Emit(_temp, n, meshY);
                    continue;
                }
                System.Array.Copy(_temp, _view, n);
                CutDepthBands(n, meshY);
            }
        }
        internal void End()
        {
            MeshData.Clear();
            MeshData.SetVertices(_verts);
            MeshData.SetUVs(0, _uvs);
            MeshData.SetColors(_colors);
            MeshData.SetTriangles(_tris, 0, false);
            MeshData.bounds = new Bounds(Vector3.zero, new Vector3(BoundsExtentM, 4000f, BoundsExtentM));
            Renderer.enabled = _tris.Count > 0;
        }
        private void CutDepthBands(int count, float meshY)
        {
            float min = float.MaxValue, max = 0f;
            for (int i = 0; i < count; i++)
            {
                float w = Eval(_rowW, _view[i]);
                if (w < min) min = w;
                if (w > max) max = w;
            }
            float lo = _near;
            while (lo * DepthBandRatio <= min) lo *= DepthBandRatio;
            for (; lo < max; lo *= DepthBandRatio)
            {
                Vector4 above = _rowW, below = -_rowW;
                above.w -= lo;
                below.w += lo * DepthBandRatio;
                int n = Cut(_view, count, above, _temp);
                n = Cut(_temp, n, below, _band);
                if (n >= 3) CutTiles(n, meshY);
            }
        }
        private void CutTiles(int count, float meshY)
        {
            TileRange(_band, count, _rowX, _columns, out int first, out int last);
            for (int c = first; c <= last; c++)
            {
                int n = CutStrip(_band, count, _rowX, c, _columns, _column);
                if (n < 3) continue;
                TileRange(_column, n, _rowY, _rows, out int bottom, out int top);
                for (int r = bottom; r <= top; r++)
                {
                    int m = CutStrip(_column, n, _rowY, r, _rows, _tile);
                    if (m >= 3) Emit(_tile, m, meshY);
                }
            }
        }
        private void TileRange(Vector3[] poly, int count, Vector4 row, int tiles, out int first, out int last)
        {
            float min = 1f, max = -1f;
            for (int i = 0; i < count; i++)
            {
                float ndc = Eval(row, poly[i]) / Eval(_rowW, poly[i]);
                if (ndc < min) min = ndc;
                if (ndc > max) max = ndc;
            }
            first = Mathf.Clamp((int)((min + 1f) * 0.5f * tiles), 0, tiles - 1);
            last = Mathf.Clamp((int)((max + 1f) * 0.5f * tiles), 0, tiles - 1);
        }
        private int CutStrip(Vector3[] poly, int count, Vector4 row, int index, int tiles, Vector3[] result)
        {
            float lo = -1f + 2f * index / tiles, hi = -1f + 2f * (index + 1) / tiles;
            int n = Cut(poly, count, row - _rowW * lo, _temp);
            return Cut(_temp, n, _rowW * hi - row, result);
        }
        private static float Eval(Vector4 row, Vector3 p) => row.x * p.x + row.y * p.y + row.z * p.z + row.w;
        private static int Cut(Vector3[] poly, int count, Vector4 plane, Vector3[] result)
        {
            if (count < 3) return 0;
            int kept = 0;
            Vector3 prev = poly[count - 1];
            float prevDist = Eval(plane, prev);
            for (int i = 0; i < count && kept < result.Length - 1; i++)
            {
                Vector3 cur = poly[i];
                float curDist = Eval(plane, cur);
                if ((curDist >= 0f) != (prevDist >= 0f)) result[kept++] = Vector3.LerpUnclamped(prev, cur, prevDist / (prevDist - curDist));
                if (curDist >= 0f) result[kept++] = cur;
                prev = cur;
                prevDist = curDist;
            }
            return kept;
        }
        private void Emit(Vector3[] poly, int count, float meshY)
        {
            int first = _verts.Count;
            for (int i = 0; i < count; i++)
            {
                Vector3 p = poly[i];
                float invW = 1f / Eval(_rowW, p);
                float u = Eval(_rowX, p) * invW * 0.5f + 0.5f, v = Eval(_rowY, p) * invW * 0.5f + 0.5f;
                _verts.Add(new Vector3(p.x, p.y + meshY, p.z));
                Color32 color = _shading.Hidden;
                if (_reflect)
                {
                    color = _shading.Shade(p.x, p.z, -p.y);
                }
                _colors.Add(color);
                _uvs.Add(new Vector2(u, v));
            }
            for (int i = 2; i < count; i++)
            {
                _tris.Add(first);
                _tris.Add(first + i - 1);
                _tris.Add(first + i);
            }
        }
    }
}