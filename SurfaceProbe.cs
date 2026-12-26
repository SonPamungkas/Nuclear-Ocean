using System.Collections.Generic;
using System.Text;
using UnityEngine;
namespace NuclearOcean
{
    internal sealed class SurfaceProbe
    {
        private const float IntervalS = 2f;
        private const int Listed = 3;
        private static readonly string[] ShineProps = { "_Smoothness", "_WaterSmoothness", "_Glossiness", "_Metallic" };
        private readonly Dictionary<Mesh, (Vector3[] verts, int[][] subs)> _meshes = new Dictionary<Mesh, (Vector3[], int[][])>();
        private readonly List<(float distance, MeshRenderer renderer, int sub)> _hits = new List<(float, MeshRenderer, int)>();
        private float _next;
        internal void Update(Camera cam, InlandWaterSurface lakes)
        {
            if (!NuclearOceanPlugin.IsDebugLogging || cam == null || Time.unscaledTime < _next) return;
            _next = Time.unscaledTime + IntervalS;
            Ray ray = cam.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f));
            _hits.Clear();
            foreach (MeshRenderer mr in Object.FindObjectsOfType<MeshRenderer>())
            {
                if (!mr.enabled || mr.gameObject.name.StartsWith("NO_") || (cam.cullingMask & (1 << mr.gameObject.layer)) == 0) continue;
                if (!mr.bounds.IntersectRay(ray)) continue;
                MeshFilter mf = mr.GetComponent<MeshFilter>();
                if (mf != null && mf.sharedMesh != null) Test(ray, mr, mf.sharedMesh);
            }
            _hits.Sort((a, b) => a.distance.CompareTo(b.distance));
            StringBuilder log = new StringBuilder("[SurfaceProbe] screen centre:");
            for (int i = 0; i < _hits.Count && i < Listed; i++)
            {
                (float distance, MeshRenderer mr, int sub) = _hits[i];
                Material[] mats = mr.sharedMaterials;
                Material m = mats.Length > 0 ? mats[Mathf.Min(sub, mats.Length - 1)] : null;
                log.Append($"\n  {i + 1}. '{mr.gameObject.name}' layer={mr.gameObject.layer} dist={distance:F0} y={ray.GetPoint(distance).y - Datum.LocalSeaY:F1}");
                Transform tr = mr.transform;
                log.Append($" pos={tr.position - Datum.originPosition:F1} rot={tr.eulerAngles:F2} size={tr.lossyScale:F1}");
                if (m == null) continue;
                log.Append($" mat='{m.name}' shader='{m.shader.name}' queue={m.renderQueue}");
                foreach (string prop in ShineProps)
                {
                    if (m.HasProperty(prop)) log.Append($" {prop}={m.GetFloat(prop):F2}");
                }
            }
            if (_hits.Count == 0) log.Append(" no mesh");
            float reach = 25000f;
            if (lakes.TryHit(ray.origin, ray.direction, ref reach, out int lake))
            {
                log.Append($"\n  picker: water={lake} dist={reach:F0} y={lakes.SurfaceY(lake) - Datum.LocalSeaY:F1} buried={lakes.IsBuried(lake)}");
                if (Physics.Raycast(ray, out RaycastHit land, reach - 1f, PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore))
                {
                    log.Append($" land in front: '{land.collider.name}' dist={land.distance:F0}");
                }
            }
            else log.Append("\n  picker: no water on this ray");
            NuclearOceanPlugin.Log?.LogInfo(log.ToString());
        }
        private void Test(Ray ray, MeshRenderer mr, Mesh mesh)
        {
            if (!_meshes.TryGetValue(mesh, out var data))
            {
                if (!InlandWaterSurface.ReadMeshData(mesh, out Vector3[] verts, out int[][] subs)) verts = null;
                _meshes[mesh] = data = (verts, subs);
            }
            if (data.verts == null) return;
            Matrix4x4 toLocal = mr.transform.worldToLocalMatrix;
            Vector3 o = toLocal.MultiplyPoint3x4(ray.origin), d = toLocal.MultiplyVector(ray.direction);
            for (int s = 0; s < data.subs.Length; s++)
            {
                int[] tris = data.subs[s];
                float best = float.MaxValue;
                for (int t = 0; tris != null && t + 2 < tris.Length; t += 3)
                {
                    Vector3 a = data.verts[tris[t]], e1 = data.verts[tris[t + 1]] - a, e2 = data.verts[tris[t + 2]] - a;
                    Vector3 p = Vector3.Cross(d, e2);
                    float det = Vector3.Dot(e1, p);
                    if (det <= 0f) continue;
                    Vector3 from = o - a;
                    float u = Vector3.Dot(from, p);
                    if (u < 0f || u > det) continue;
                    Vector3 q = Vector3.Cross(from, e1);
                    float v = Vector3.Dot(d, q);
                    if (v < 0f || u + v > det) continue;
                    float distance = Vector3.Dot(e2, q) / det;
                    if (distance > 0f && distance < best) best = distance;
                }
                if (best < float.MaxValue) _hits.Add((best, mr, s));
            }
        }
    }
}