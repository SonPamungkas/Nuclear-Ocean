using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
namespace NuclearOcean
{
    internal sealed class InlandWaterSurface : IDisposable
    {
        private const float MaxTiltDeg = 10f;
        private const float VisibilityCellM = 40f;
        private const float TopSurfaceToleranceM = 1.5f;
        private const float ReflYOffsetM = 0.04f;
        private static readonly int PropSrcBlend = Shader.PropertyToID("_SrcBlend");
        private static readonly int PropDstBlend = Shader.PropertyToID("_DstBlend");
        private static readonly int PropZTest = Shader.PropertyToID("_ZTest");
        private static readonly int PropZWrite = Shader.PropertyToID("_ZWrite");
        private static readonly int PropSoftEnabled = Shader.PropertyToID("_SoftParticlesEnabled");
        private static readonly int PropSoftParams = Shader.PropertyToID("_SoftParticleFadeParams");
        private static readonly int PropEdgeStrength = Shader.PropertyToID("_EdgeStrength");
        private sealed class Entry
        {
            public MeshRenderer VanillaRenderer;
            public Vector3[] Surface; 
            public Matrix4x4 WorldToLocal;
            public bool[] Cells;      
            public int CellsX;
            public int CellsZ;
            public Vector2 CellMin;
            public Vector2 CellInvStep;
            public Vector3 LocalAnchor; 
            public Vector3 Normal;      
            public WaterSheet Sheet;    
            public bool VisibleThisFrame;
            public bool IsPool;       
            public Vector3 LocalCentre;
            public bool Buried;       
        }
        private readonly List<Entry> _entries = new List<Entry>(8);
        private readonly Plane[] _frustumPlanes = new Plane[6];
        private sealed class Mirror
        {
            public readonly NuclearOceanPlanarReflection Reflection = new NuclearOceanPlanarReflection();
            public LakeReflectionMesh Overlay;
            public Material Material;
            public bool HasFrame;
            public WaterSheet Sheet;
            public int Target = WaterVisibility.None;
            public bool Reflect;
            public float AltFade;
        }
        private readonly Mirror[] _mirrors = { new Mirror(), new Mirror(), new Mirror(), new Mirror() };
        private bool _usesBaseMap;
        private Material _depthMat;
        private int _lastWaterBlockCount = -1;
        internal int EntryCount => _entries.Count;
        internal InlandWaterSurface()
        {
            _depthMat = NuclearOceanRenderer.CreateTransparentUnlitMaterial("NO_InlandDepthMat", 2503, out _);
            if ((object)_depthMat != null)
            {
                if (_depthMat.HasProperty(PropSrcBlend)) _depthMat.SetFloat(PropSrcBlend, (float)BlendMode.Zero);
                if (_depthMat.HasProperty(PropDstBlend)) _depthMat.SetFloat(PropDstBlend, (float)BlendMode.One);
                if (_depthMat.HasProperty(PropZWrite)) _depthMat.SetInt(PropZWrite, 1);
            }
            for (int i = 0; i < _mirrors.Length; i++)
            {
                Material material = NuclearOceanRenderer.CreateTransparentUnlitMaterial("NO_InlandReflMat", 2504, out _usesBaseMap);
                if ((object)material != null)
                {
                    if (material.HasProperty(PropSrcBlend)) material.SetFloat(PropSrcBlend, (float)BlendMode.SrcAlpha);
                    if (material.HasProperty(PropDstBlend)) material.SetFloat(PropDstBlend, (float)BlendMode.One);
                    if (material.HasProperty(PropZTest)) material.SetInt(PropZTest, (int)CompareFunction.LessEqual);
                    if (material.HasProperty(PropZWrite)) material.SetInt(PropZWrite, 1);
                }
                _mirrors[i].Material = material;
                _mirrors[i].Overlay = new LakeReflectionMesh("NO_InlandRefl" + i, _depthMat, material);
            }
        }
        internal void Clear()
        {
            _entries.Clear();
            _farScenery.Clear();
            _scenery = null;
            foreach (Mirror m in _mirrors) m.HasFrame = false;
            HideWrappersAndRestoreVanilla();
        }
        internal void RegisterFromRescan(MeshRenderer mr)
        {
            if ((object)mr == null || (UnityEngine.Object)mr == null)
            {
                return;
            }
            string goName = mr.gameObject.name;
            for (int i = 0; i < _entries.Count; i++)
            {
                if (ReferenceEquals(_entries[i].VanillaRenderer, mr))
                {
                    return;
                }
            }
            Material[] origMats = mr.sharedMaterials;
            if (origMats == null || origMats.Length == 0)
            {
                return;
            }
            bool hasLakeSlot = false;
            for (int m = 0; m < origMats.Length; m++)
            {
                if (NuclearOceanRenderer.IsLakeMaterial(origMats[m]))
                {
                    hasLakeSlot = true;
                    FadeShallowEdges(origMats[m]);
                    LogEdge(origMats[m]);
                    break;
                }
            }
            if (!hasLakeSlot)
            {
                return;
            }
            MeshFilter mf = mr.GetComponent<MeshFilter>();
            Mesh origMesh = ((object)mf != null && (UnityEngine.Object)mf != null) ? mf.sharedMesh : null;
            if ((object)origMesh == null || (UnityEngine.Object)origMesh == null)
            {
                return;
            }
            if (!ReadMeshData(origMesh, out Vector3[] localVerts, out int[][] subTris))
            {
                return;
            }
            Matrix4x4 l2w = mr.transform.localToWorldMatrix;
            List<int> lakeTris = new List<int>(origMesh.vertexCount * 3);
            for (int s = 0; s < subTris.Length; s++)
            {
                bool isLakeSub = (origMats.Length <= 1 && s == 0)
                    || (s < origMats.Length && NuclearOceanRenderer.IsLakeMaterial(origMats[s]));
                if (isLakeSub && subTris[s] != null)
                {
                    lakeTris.AddRange(subTris[s]);
                }
            }
            if (lakeTris.Count < 3)
            {
                return;
            }
            if (goName == "reservoir")
            {
                var reaches = new List<(WaterSheet sheet, List<int> tris)>();
                var levels = new Dictionary<int, List<int>>();
                for (int t = 0; t + 2 < lakeTris.Count; t += 3)
                {
                    Vector3 w0 = l2w.MultiplyPoint3x4(localVerts[lakeTris[t]]);
                    Vector3 w1 = l2w.MultiplyPoint3x4(localVerts[lakeTris[t + 1]]);
                    Vector3 w2 = l2w.MultiplyPoint3x4(localVerts[lakeTris[t + 2]]);
                    float low = Mathf.Min(w0.y, Mathf.Min(w1.y, w2.y)), high = Mathf.Max(w0.y, Mathf.Max(w1.y, w2.y));
                    Vector3 cross = Vector3.Cross(w1 - w0, w2 - w0);
                    if (cross.y <= 1e-4f) continue;
                    if (high - low > 0.5f)
                    {
                        WaterSheet sheet = new WaterSheet(w0, cross.normalized);
                        if (sheet.Normal.y < Mathf.Cos(MaxTiltDeg * Mathf.Deg2Rad)) continue;
                        int r = reaches.FindIndex(x => x.sheet.Matches(sheet) && Mathf.Abs(x.sheet.Above(w1)) <= 1f && Mathf.Abs(x.sheet.Above(w2)) <= 1f);
                        if (r < 0) reaches.Add((sheet, lakeTris.GetRange(t, 3)));
                        else reaches[r].tris.AddRange(lakeTris.GetRange(t, 3));
                        continue;
                    }
                    int key = Mathf.RoundToInt(low);
                    if (!levels.TryGetValue(key, out List<int> level)) levels[key] = level = new List<int>();
                    level.AddRange(lakeTris.GetRange(t, 3));
                }
                foreach (List<int> level in levels.Values) AddEntry(mr, localVerts, level, l2w);
                foreach ((WaterSheet sheet, List<int> tris) in reaches) AddEntry(mr, localVerts, tris, l2w, sheet);
                return;
            }
            float topMaxY = mr.bounds.max.y;
            float topMinY = topMaxY - TopSurfaceToleranceM;
            List<int> topTris = new List<int>(lakeTris.Count);
            for (int t = 0; t + 2 < lakeTris.Count; t += 3)
            {
                int i0 = lakeTris[t], i1 = lakeTris[t + 1], i2 = lakeTris[t + 2];
                Vector3 w0 = l2w.MultiplyPoint3x4(localVerts[i0]);
                Vector3 w1 = l2w.MultiplyPoint3x4(localVerts[i1]);
                Vector3 w2 = l2w.MultiplyPoint3x4(localVerts[i2]);
                if (w0.y < topMinY || w1.y < topMinY || w2.y < topMinY) continue;
                Vector3 cross = Vector3.Cross(w1 - w0, w2 - w0);
                if (cross.y <= 1e-4f) continue;
                topTris.Add(i0);
                topTris.Add(i1);
                topTris.Add(i2);
            }
            if (topTris.Count < 3)
            {
                return;
            }
            AddEntry(mr, localVerts, topTris, l2w);
        }
        private void AddEntry(MeshRenderer mr, Vector3[] localVerts, List<int> topTris, Matrix4x4 l2w, WaterSheet? tilted = null)
        {
            float[] sortedYs = new float[topTris.Count];
            for (int i = 0; i < topTris.Count; i++) sortedYs[i] = localVerts[topTris[i]].y;
            Array.Sort(sortedYs);
            float medianLocalY = sortedYs[sortedYs.Length / 2];
            WaterSheet sheet = tilted ?? new WaterSheet(l2w.MultiplyPoint3x4(new Vector3(0f, medianLocalY, 0f)), Vector3.up);
            Entry entry = new Entry
            {
                VanillaRenderer = mr,
                LocalAnchor = mr.transform.worldToLocalMatrix.MultiplyPoint3x4(sheet.Point),
                Normal = sheet.Normal,
                Sheet = sheet,
                Surface = new Vector3[topTris.Count]
            };
            for (int i = 0; i < topTris.Count; i++) entry.Surface[i] = localVerts[topTris[i]];
            entry.WorldToLocal = mr.transform.worldToLocalMatrix;
            entry.IsPool = !tilted.HasValue && mr.gameObject.name == "reservoir"; 
            entry.Buried = tilted.HasValue || mr.gameObject.name == "waterblock_river1";
            Bounds localBounds = new Bounds(entry.Surface[0], Vector3.zero);
            foreach (Vector3 v in entry.Surface) localBounds.Encapsulate(v);
            entry.LocalCentre = localBounds.center;
            BuildCells(entry, l2w);
            _entries.Add(entry);
            if (NuclearOceanPlugin.IsDebugLogging)
            {
                NuclearOceanPlugin.Log?.LogInfo(
                    $"[InlandWaterSurface] Overlay '{mr.gameObject.name}' tris={topTris.Count / 3} y={sheet.Point.y:F1} tilt={Vector3.Angle(sheet.Normal, Vector3.up):F2}");
            }
        }
        private static void BuildCells(Entry e, Matrix4x4 l2w)
        {
            Vector2 min = new Vector2(float.MaxValue, float.MaxValue), max = new Vector2(float.MinValue, float.MinValue);
            foreach (Vector3 v in e.Surface)
            {
                Vector2 p = new Vector2(v.x, v.z);
                min = Vector2.Min(min, p);
                max = Vector2.Max(max, p);
            }
            float scaleX = new Vector3(l2w.m00, l2w.m10, l2w.m20).magnitude;
            float scaleZ = new Vector3(l2w.m02, l2w.m12, l2w.m22).magnitude;
            int nx = Mathf.Clamp(Mathf.CeilToInt((max.x - min.x) * scaleX / VisibilityCellM), 1, 1024);
            int nz = Mathf.Clamp(Mathf.CeilToInt((max.y - min.y) * scaleZ / VisibilityCellM), 1, 1024);
            Vector2 step = new Vector2(Mathf.Max(max.x - min.x, 1e-3f) / nx, Mathf.Max(max.y - min.y, 1e-3f) / nz);
            bool[] cells = new bool[nx * nz];
            for (int t = 0; t + 2 < e.Surface.Length; t += 3)
            {
                Vector2 a = new Vector2(e.Surface[t].x, e.Surface[t].z);
                Vector2 b = new Vector2(e.Surface[t + 1].x, e.Surface[t + 1].z);
                Vector2 c = new Vector2(e.Surface[t + 2].x, e.Surface[t + 2].z);
                Vector2 lo = Vector2.Min(a, Vector2.Min(b, c)) - min, hi = Vector2.Max(a, Vector2.Max(b, c)) - min;
                for (int iz = Mathf.Max(0, (int)(lo.y / step.y)); iz <= Mathf.Min(nz - 1, (int)(hi.y / step.y)); iz++)
                {
                    for (int ix = Mathf.Max(0, (int)(lo.x / step.x)); ix <= Mathf.Min(nx - 1, (int)(hi.x / step.x)); ix++)
                    {
                        Vector2 p = min + new Vector2((ix + 0.5f) * step.x, (iz + 0.5f) * step.y);
                        if (PointInTri2D(p, a, b, c)) cells[iz * nx + ix] = true;
                    }
                }
            }
            e.Cells = cells;
            e.CellsX = nx;
            e.CellsZ = nz;
            e.CellMin = min;
            e.CellInvStep = new Vector2(1f / step.x, 1f / step.y);
        }
        private static bool PointInTri2D(Vector2 p, Vector2 a, Vector2 b, Vector2 c)
        {
            float d1 = (p.x - b.x) * (a.y - b.y) - (a.x - b.x) * (p.y - b.y);
            float d2 = (p.x - c.x) * (b.y - c.y) - (b.x - c.x) * (p.y - c.y);
            float d3 = (p.x - a.x) * (c.y - a.y) - (c.x - a.x) * (p.y - a.y);
            return !((d1 < 0f || d2 < 0f || d3 < 0f) && (d1 > 0f || d2 > 0f || d3 > 0f));
        }
        private static bool Alive(Entry e) =>
            (object)e.VanillaRenderer != null && (UnityEngine.Object)e.VanillaRenderer != null && e.VanillaRenderer.gameObject.activeInHierarchy;
        internal float SurfaceY(int index) => index >= 0 && index < _entries.Count ? _entries[index].Sheet.Point.y : float.MaxValue;
        internal bool SameSheet(int a, int b) =>
            a < _entries.Count && b < _entries.Count && _entries[a].Sheet.Matches(_entries[b].Sheet);
        internal bool IsBuried(int index) => index >= 0 && index < _entries.Count && _entries[index].Buried;
        internal bool TryHit(Vector3 origin, Vector3 dir, ref float distance, out int index)
        {
            index = -1;
            if (!NuclearOceanPlugin.IsReservoirVisualEnabled) return false;
            for (int i = 0; i < _entries.Count; i++)
            {
                Entry e = _entries[i];
                if (!Alive(e)) continue;
                float facing = Vector3.Dot(dir, e.Sheet.Normal);
                if (facing >= -1e-4f) continue;
                float t = -e.Sheet.Above(origin) / facing;
                if (t <= 0f || t >= distance) continue;
                Vector3 p = e.WorldToLocal.MultiplyPoint3x4(origin + dir * t);
                int ix = Mathf.FloorToInt((p.x - e.CellMin.x) * e.CellInvStep.x);
                int iz = Mathf.FloorToInt((p.z - e.CellMin.y) * e.CellInvStep.y);
                if (ix < 0 || iz < 0 || ix >= e.CellsX || iz >= e.CellsZ || !e.Cells[iz * e.CellsX + ix]) continue;
                distance = t;
                index = i;
            }
            return index >= 0;
        }
        private bool _loggedEdge;
        private void LogEdge(Material lake)
        {
            if (_loggedEdge || !NuclearOceanPlugin.IsDebugLogging) return;
            _loggedEdge = true;
            var log = new System.Text.StringBuilder($"[EdgeFade] '{lake.name}' shader='{lake.shader.name}'");
            Shader shader = lake.shader;
            for (int i = 0; i < shader.GetPropertyCount(); i++)
            {
                string name = shader.GetPropertyName(i);
                ShaderPropertyType type = shader.GetPropertyType(i);
                if (type == ShaderPropertyType.Float || type == ShaderPropertyType.Range) log.Append($"\n  {name}={lake.GetFloat(name):R}");
                else if (type == ShaderPropertyType.Color || type == ShaderPropertyType.Vector) log.Append($"\n  {name}={lake.GetVector(name):F4}");
            }
            Material overlay = _mirrors[0].Material;
            if ((object)overlay != null)
            {
                log.Append($"\n  overlay shader='{overlay.shader.name}' hasFadeParams={overlay.HasProperty(PropSoftParams)} fadeParams={overlay.GetVector(PropSoftParams):F4}");
                log.Append($" keywordOn={overlay.IsKeywordEnabled("_SOFTPARTICLES_ON")} keywords=[{string.Join(" ", overlay.shaderKeywords)}]");
            }
            Camera cam = Camera.main;
            if (cam != null) log.Append($" cameraDepthMode={cam.depthTextureMode}");
            NuclearOceanPlugin.Log?.LogInfo(log.ToString());
        }
        private void FadeShallowEdges(Material lake)
        {
            if (!lake.HasProperty(PropEdgeStrength)) return;
            float strength = lake.GetFloat(PropEdgeStrength);
            foreach (Mirror m in _mirrors)
            {
                if ((object)m.Material == null) continue;
                m.Material.SetFloat(PropSoftEnabled, 1f);
                m.Material.SetVector(PropSoftParams, new Vector4(0f, strength, 0f, 0f));
                m.Material.EnableKeyword("_SOFTPARTICLES_ON");
            }
        }
        internal void SetBlockCountFromRescan(int blockCount)
        {
            _lastWaterBlockCount = blockCount;
        }
        internal void RenderReflections(Camera cam, IReadOnlyList<int> targets)
        {
            foreach (Mirror m in _mirrors) m.HasFrame = false;
            for (int i = 0; i < _mirrors.Length; i++) _mirrors[i].Target = targets[i];
            if (FrameDropProbe.OneMirror)
            {
                bool kept = false;
                foreach (Mirror m in _mirrors)
                {
                    if (kept) m.Target = WaterVisibility.None;
                    kept |= m.Target >= 0;
                }
            }
            if (!NuclearOceanPlugin.IsReservoirVisualEnabled || _entries.Count == 0 || (object)cam == null || (UnityEngine.Object)cam == null)
            {
                return;
            }
            Vector3 camPos = cam.transform.position;
            GeometryUtility.CalculateFrustumPlanes(cam, _frustumPlanes);
            foreach (Entry e in _entries)
            {
                e.VisibleThisFrame = false;
                if (!Alive(e)) continue;
                Transform t = e.VanillaRenderer.transform;
                e.Sheet = new WaterSheet(t.TransformPoint(e.LocalAnchor), e.Normal);
                e.WorldToLocal = t.worldToLocalMatrix;
                e.VisibleThisFrame = e.Sheet.Above(camPos) > 0.25f &&
                    GeometryUtility.TestPlanesAABB(_frustumPlanes, e.VanillaRenderer.bounds);
            }
            foreach (Mirror m in _mirrors)
            {
                if (m.Target < 0 || m.Target >= _entries.Count || !_entries[m.Target].VisibleThisFrame) continue;
                WaterSheet sheet = _entries[m.Target].Sheet;
                long pools = PoolsAt(sheet); 
                Renderer[] far = FarScenery(pools, sheet.Point.y);
                SetRenderingOff(far, true);
                bool rendered;
                try
                {
                    rendered = m.Reflection.RenderTimed(cam, sheet, forceObliqueClip: true, area: ScreenArea(cam, sheet), lowestDetail: pools != 0);
                }
                finally
                {
                    SetRenderingOff(far, false);
                }
                if (!rendered) continue;
                RenderTexture rt = m.Reflection.ReflectionTexture;
                if ((object)rt == null || !rt.IsCreated()) continue;
                m.HasFrame = true;
                m.Sheet = sheet;
                NuclearOceanRenderer.SetMatTexture(m.Material, _usesBaseMap, rt);
            }
        }
        private MeshRenderer[] _scenery; 
        private readonly Dictionary<long, Renderer[]> _farScenery = new Dictionary<long, Renderer[]>();
        private long PoolsAt(WaterSheet sheet)
        {
            long pools = 0;
            for (int i = 0; i < _entries.Count && i < 64; i++)
            {
                Entry e = _entries[i];
                if (!e.VisibleThisFrame || !sheet.Matches(e.Sheet)) continue;
                if (!e.IsPool) return 0;
                pools |= 1L << i;
            }
            return pools;
        }
        private Renderer[] FarScenery(long pools, float planeY)
        {
            float radius = NuclearOceanPlugin.PoolSceneryRadiusM;
            if (radius <= 0f || pools == 0) return null;
            if (_farScenery.TryGetValue(pools, out Renderer[] cached)) return cached;
            if (_scenery == null)
            {
                _scenery = System.Array.FindAll(UnityEngine.Object.FindObjectsOfType<MeshRenderer>(),
                    r => (PhysicsLayers.StaticsMask & (1 << r.gameObject.layer)) != 0 && !r.forceRenderingOff);
            }
            var centres = new List<Vector3>();
            for (int i = 0; i < _entries.Count && i < 64; i++)
            {
                if ((pools & (1L << i)) != 0) centres.Add(_entries[i].VanillaRenderer.transform.TransformPoint(_entries[i].LocalCentre));
            }
            var far = new List<Renderer>();
            foreach (MeshRenderer r in _scenery)
            {
                if ((UnityEngine.Object)r == null) continue;
                Bounds bounds = r.bounds;
                if (centres.TrueForAll(c => bounds.SqrDistance(c) > radius * radius)) far.Add(r);
            }
            Renderer[] result = far.ToArray();
            _farScenery[pools] = result;
            if (NuclearOceanPlugin.IsDebugLogging)
            {
                NuclearOceanPlugin.Log?.LogInfo($"[PoolScenery] pools=0x{pools:X} y={planeY:F0} radius={radius:F0} hidden={result.Length} of {_scenery.Length} static renderers");
            }
            return result;
        }
        private static void SetRenderingOff(Renderer[] renderers, bool off)
        {
            if (renderers == null) return;
            foreach (Renderer r in renderers)
            {
                if ((UnityEngine.Object)r != null) r.forceRenderingOff = off;
            }
        }
        private Rect ScreenArea(Camera cam, WaterSheet sheet)
        {
            Matrix4x4 viewProj = cam.projectionMatrix * cam.worldToCameraMatrix;
            float near = cam.nearClipPlane;
            Vector2 min = Vector2.one, max = Vector2.zero;
            foreach (Entry e in _entries)
            {
                if (!e.VisibleThisFrame || !sheet.Matches(e.Sheet)) continue;
                Matrix4x4 l2w = e.VanillaRenderer.transform.localToWorldMatrix;
                Vector3[] corners = e.Surface;
                for (int t = 0; t + 2 < corners.Length; t += 3)
                {
                    Vector4 prev = Clip(corners[t + 2]);
                    for (int k = 0; k < 3; k++)
                    {
                        Vector4 cur = Clip(corners[t + k]);
                        if ((cur.w >= near) != (prev.w >= near)) Include(Vector4.LerpUnclamped(prev, cur, (near - prev.w) / (cur.w - prev.w)));
                        if (cur.w >= near) Include(cur);
                        prev = cur;
                    }
                }
                Vector4 Clip(Vector3 local)
                {
                    Vector3 w = l2w.MultiplyPoint3x4(local);
                    return viewProj * new Vector4(w.x, sheet.HeightAt(w.x, w.z), w.z, 1f);
                }
            }
            return Rect.MinMaxRect(min.x, min.y, max.x, max.y);
            void Include(Vector4 c)
            {
                Vector2 v = new Vector2(c.x / c.w * 0.5f + 0.5f, c.y / c.w * 0.5f + 0.5f);
                min = Vector2.Min(min, v);
                max = Vector2.Max(max, v);
            }
        }
        internal void HideWrappersAndRestoreVanilla()
        {
            foreach (Mirror m in _mirrors)
            {
                MeshRenderer mr = m.Overlay?.Renderer;
                if ((object)mr != null && (UnityEngine.Object)mr != null) mr.enabled = false;
            }
        }
        internal bool UpdateAndPrepare(Camera cam, Vector3 camPos, Color envReflTint, float envReflInt, float stormFactor)
        {
            WaterManager wm = SceneSingleton<WaterManager>.i;
            int blockCount = (object)wm != null && (UnityEngine.Object)wm != null ? WaterManager.GetWaterBlocks().waterBlocks.Length : 0;
            bool needsRescan = blockCount != _lastWaterBlockCount;
            if (needsRescan) _lastWaterBlockCount = blockCount;
            if (_entries.Count == 0) return needsRescan;
            bool showRefl = NuclearOceanPlugin.IsReservoirVisualEnabled && NuclearOceanPlugin.IsReflectionsEnabled;
            if (!showRefl || FrameDropProbe.NoLakeOverlay || (object)cam == null || (UnityEngine.Object)cam == null ||
                cam.cameraType != CameraType.Game || !ReferenceEquals(cam, Camera.main))
            {
                HideWrappersAndRestoreVanilla();
                return needsRescan;
            }
            float reflMaster = Mathf.Max(0f,
                NuclearOceanPlugin.ReflectionIntensityValue * (envReflInt / 0.75f) * (1f - stormFactor * 0.30f));
            foreach (Mirror m in _mirrors)
            {
                m.AltFade = m.HasFrame ? Mathf.Clamp01((m.Sheet.Above(camPos) - 0.25f) / 4.0f) : 0f;
                m.Reflect = false;
                if (m.AltFade <= 0.001f || m.Target < 0 || m.Target >= _entries.Count || !Alive(_entries[m.Target])) continue;
                Entry target = _entries[m.Target];
                Vector3 anchor = target.VanillaRenderer.transform.TransformPoint(target.LocalAnchor);
                m.Reflect = Mathf.Abs(anchor.y - m.Sheet.Point.y) <= 1.0f;
            }
            long overlayStart = System.Diagnostics.Stopwatch.GetTimestamp();
            bool any = false;
            for (int i = 0; i < _mirrors.Length; i++)
            {
                Mirror m = _mirrors[i];
                bool begun = false;
                float basePlaneY = 0f;
                foreach (Entry e in _entries)
                {
                    if (!e.VisibleThisFrame || !Alive(e)) continue;
                    Transform t = e.VanillaRenderer.transform;
                    e.Sheet = new WaterSheet(t.TransformPoint(e.LocalAnchor), e.Normal);
                    int owner = -1;
                    for (int k = 0; k < _mirrors.Length && owner < 0; k++)
                    {
                        if (_mirrors[k].Reflect && _mirrors[k].Sheet.Matches(e.Sheet)) owner = k;
                    }
                    if (Mathf.Max(owner, 0) != i) continue;
                    if (!begun)
                    {
                        begun = any = true;
                        basePlaneY = e.Sheet.Point.y + ReflYOffsetM;
                        m.Overlay.Begin(cam, camPos, basePlaneY, envReflTint, reflMaster, m.AltFade);
                    }
                    WaterSheet raised = new WaterSheet(e.Sheet.Point + Vector3.up * ReflYOffsetM, e.Normal);
                    m.Overlay.Add(e.Surface, t.localToWorldMatrix, raised, basePlaneY, owner >= 0);
                }
                if (begun) m.Overlay.End();
                else m.Overlay.Renderer.enabled = false;
            }
            if (any) NuclearOceanPlanarReflection.CountOverlay(System.Diagnostics.Stopwatch.GetTimestamp() - overlayStart);
            return needsRescan;
        }
        internal static bool ReadMeshData(Mesh srcMesh, out Vector3[] verts, out int[][] subTris)
        {
            verts = null;
            subTris = null;
            int subCount = srcMesh.subMeshCount;
            subTris = new int[subCount][];
            if (srcMesh.isReadable)
            {
                verts = srcMesh.vertices;
                for (int s = 0; s < subCount; s++)
                {
                    subTris[s] = srcMesh.GetTriangles(s);
                }
            }
            else
            {
                if (!TryReadGpuMeshBuffers(srcMesh, out verts, out int[] fullIndices))
                {
                    return false;
                }
                for (int s = 0; s < subCount; s++)
                {
                    SubMeshDescriptor sm = srcMesh.GetSubMesh(s);
                    int[] tris = new int[sm.indexCount];
                    for (int i = 0; i < sm.indexCount; i++) tris[i] = fullIndices[sm.indexStart + i] + sm.baseVertex;
                    subTris[s] = tris;
                }
            }
            return verts != null && verts.Length > 0;
        }
        private static bool TryReadGpuMeshBuffers(Mesh mesh, out Vector3[] verts, out int[] indices)
        {
            verts = null;
            indices = null;
            try
            {
                if (!mesh.HasVertexAttribute(VertexAttribute.Position)) return false;
                if (mesh.GetVertexAttributeStream(VertexAttribute.Position) != 0) return false;
                int posOffset = mesh.GetVertexAttributeOffset(VertexAttribute.Position);
                VertexAttributeFormat fmt = mesh.GetVertexAttributeFormat(VertexAttribute.Position);
                int stride = mesh.GetVertexBufferStride(0);
                if (posOffset < 0 || stride < 6) return false;
                using (GraphicsBuffer vb = mesh.GetVertexBuffer(0))
                using (GraphicsBuffer ib = mesh.GetIndexBuffer())
                {
                    if (vb == null || ib == null || vb.count <= 0 || ib.count < 3) return false;
                    byte[] vBytes = new byte[vb.count * stride];
                    vb.GetData(vBytes);
                    int vCount = vb.count;
                    verts = new Vector3[vCount];
                    if (fmt == VertexAttributeFormat.Float32)
                    {
                        for (int i = 0; i < vCount; i++)
                        {
                            int off = i * stride + posOffset;
                            verts[i] = new Vector3(
                                BitConverter.ToSingle(vBytes, off),
                                BitConverter.ToSingle(vBytes, off + 4),
                                BitConverter.ToSingle(vBytes, off + 8));
                        }
                    }
                    else if (fmt == VertexAttributeFormat.Float16)
                    {
                        for (int i = 0; i < vCount; i++)
                        {
                            int off = i * stride + posOffset;
                            verts[i] = new Vector3(
                                Mathf.HalfToFloat(BitConverter.ToUInt16(vBytes, off)),
                                Mathf.HalfToFloat(BitConverter.ToUInt16(vBytes, off + 2)),
                                Mathf.HalfToFloat(BitConverter.ToUInt16(vBytes, off + 4)));
                        }
                    }
                    else
                    {
                        verts = null;
                        return false;
                    }
                    int idxCount = ib.count;
                    indices = new int[idxCount];
                    if (mesh.indexFormat == IndexFormat.UInt32 || ib.stride == 4)
                    {
                        ib.GetData(indices);
                    }
                    else
                    {
                        ushort[] u16 = new ushort[idxCount];
                        ib.GetData(u16);
                        for (int i = 0; i < idxCount; i++) indices[i] = u16[i];
                    }
                }
                return true;
            }
            catch (Exception ex)
            {
                if (NuclearOceanPlugin.IsDebugLogging)
                {
                    NuclearOceanPlugin.Log?.LogWarning($"[InlandWaterSurface] GPU buffer readback failed on '{mesh.name}': {ex.Message}");
                }
                verts = null;
                indices = null;
                return false;
            }
        }
        public void Dispose()
        {
            Clear();
            DestroySafe(ref _depthMat);
            foreach (Mirror m in _mirrors)
            {
                m.Reflection.Dispose();
                m.Overlay.Dispose();
                DestroySafe(ref m.Material);
            }
        }
        private static void DestroySafe<T>(ref T obj) where T : UnityEngine.Object
        {
            if ((object)obj != null && (UnityEngine.Object)obj != null)
            {
                UnityEngine.Object.Destroy(obj);
                obj = null;
            }
        }
    }
}