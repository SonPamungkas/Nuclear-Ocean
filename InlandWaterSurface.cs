using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace NuclearOcean
{
    
    
    
    
    
    
    
    
    internal sealed class InlandWaterSurface : IDisposable
    {
        private const int MaxReflPlanes = 2;
        private const float TopSurfaceToleranceM = 1.5f;
        private const float MaxReflEdgeM = 250f;
        private const int MaxReflVerts = 65000;
        private const float ReflYOffsetM = 0.04f;
        private const float ReservoirGlobalPlaneY = 269.0f;

        private static readonly int PropBaseMap = Shader.PropertyToID("_BaseMap");
        private static readonly int PropMainTex = Shader.PropertyToID("_MainTex");
        private static readonly int PropSrcBlend = Shader.PropertyToID("_SrcBlend");
        private static readonly int PropDstBlend = Shader.PropertyToID("_DstBlend");
        private static readonly int PropZTest = Shader.PropertyToID("_ZTest");
        private static readonly int PropZWrite = Shader.PropertyToID("_ZWrite");

        private sealed class ReflSlot
        {
            public NuclearOceanPlanarReflection Reflection;
            public Material Material;
            public bool UsesBaseMap;
            public bool HasFrame;
            public float PlaneY;
        }

        private sealed class Entry
        {
            public MeshRenderer VanillaRenderer;
            public GameObject ReflGo;
            public MeshRenderer ReflRenderer;
            public Mesh ReflMesh;
            public Vector3[] ReflLocalVerts;
            public Vector2[] ReflUVs;
            public Color32[] ReflColors;
            public bool Truncated;
            public bool IsReservoir;
            public float MedianLocalY;
            public float LiveSurfaceY;
            public int AssignedReflSlot;
            public bool VisibleThisFrame;
            public float LastDistSq;
        }

        private readonly List<Entry> _entries = new List<Entry>(8);
        private readonly ReflSlot[] _reflSlots = new ReflSlot[MaxReflPlanes];
        private readonly Plane[] _frustumPlanes = new Plane[6];
        private readonly int[] _bandCounts = new int[MaxReflPlanes];
        private readonly float[] _bandSumY = new float[MaxReflPlanes];
        private int _lastWaterBlockCount = -1;
        private float _nextReflFullLogTime;

        internal int EntryCount => _entries.Count;

        internal InlandWaterSurface()
        {
            for (int i = 0; i < MaxReflPlanes; i++)
            {
                bool usesBase;
                Material mat = NuclearOceanRenderer.CreateTransparentUnlitMaterial("NO_InlandReflMat_" + i, 2505, out usesBase);
                if ((object)mat != null)
                {
                    mat.renderQueue = 2505;
                    if (mat.HasProperty(PropSrcBlend)) mat.SetFloat(PropSrcBlend, (float)BlendMode.SrcAlpha);
                    if (mat.HasProperty(PropDstBlend)) mat.SetFloat(PropDstBlend, (float)BlendMode.One);
                    if (mat.HasProperty(PropZTest)) mat.SetInt(PropZTest, (int)CompareFunction.LessEqual);
                    if (mat.HasProperty(PropZWrite)) mat.SetInt(PropZWrite, 0);
                }
                _reflSlots[i] = new ReflSlot
                {
                    Reflection = new NuclearOceanPlanarReflection(),
                    Material = mat,
                    UsesBaseMap = usesBase,
                    HasFrame = false,
                    PlaneY = 0f
                };
            }
        }

        internal void Clear()
        {
            for (int i = 0; i < _entries.Count; i++)
            {
                Entry e = _entries[i];
                DestroySafe(ref e.ReflGo);
                DestroySafe(ref e.ReflMesh);
            }
            _entries.Clear();
            for (int i = 0; i < MaxReflPlanes; i++)
            {
                if (_reflSlots[i] != null) _reflSlots[i].HasFrame = false;
            }
        }

        internal void RegisterFromRescan(
            MeshRenderer mr,
            float seaY,
            Material oceanMatTemplate,
            Texture2D chopNormalTex,
            Texture2D capillaryNormalTex,
            Material foamMat)
        {
            _ = seaY;
            _ = oceanMatTemplate;
            _ = chopNormalTex;
            _ = capillaryNormalTex;
            _ = foamMat;

            if ((object)mr == null || (UnityEngine.Object)mr == null)
            {
                return;
            }

            string goName = mr.gameObject.name;
            if (string.Equals(goName, "reservoir", StringComparison.Ordinal) ||
                string.Equals(goName, "waterblock_river1", StringComparison.Ordinal))
            {
                return;
            }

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

            
            Dictionary<long, int> weldMap = new Dictionary<long, int>(topTris.Count);
            List<Vector3> compactVerts = new List<Vector3>(topTris.Count);
            int[] compactTris = new int[topTris.Count];
            for (int i = 0; i < topTris.Count; i++)
            {
                Vector3 lv = localVerts[topTris[i]];
                long qx = (long)Mathf.RoundToInt(lv.x * 100f);
                long qy = (long)Mathf.RoundToInt(lv.y * 100f);
                long qz = (long)Mathf.RoundToInt(lv.z * 100f);
                long key = (qx * 73856093L) ^ (qy * 19349663L) ^ (qz * 83492791L);
                if (!weldMap.TryGetValue(key, out int newIdx))
                {
                    newIdx = compactVerts.Count;
                    weldMap[key] = newIdx;
                    compactVerts.Add(lv);
                }
                compactTris[i] = newIdx;
            }

            
            float[] sortedYs = new float[compactVerts.Count];
            for (int i = 0; i < compactVerts.Count; i++) sortedYs[i] = compactVerts[i].y;
            Array.Sort(sortedYs);
            float medianLocalY = sortedYs[sortedYs.Length / 2];
            for (int i = 0; i < compactVerts.Count; i++)
            {
                Vector3 lv = compactVerts[i];
                lv.y = medianLocalY;
                compactVerts[i] = lv;
            }
            float medianWorldY = l2w.MultiplyPoint3x4(new Vector3(0f, medianLocalY, 0f)).y;

            
            
            int preVerts = compactVerts.Count;
            int preTris = compactTris.Length / 3;
            Vector3[] compactVertsArr = compactVerts.ToArray();
            float preMaxEdge = ComputeMaxEdgeMeters(compactVertsArr, compactTris, l2w);
            bool isReservoir = string.Equals(goName, "reservoir1_visible", StringComparison.Ordinal);
            Vector3[] reflLocalVerts;
            int[] reflTris;
            bool truncated;
            int passesRun;
            string truncReason;
            if (isReservoir)
            {
                BuildUniformXZGrid(compactVertsArr, compactTris, l2w, medianLocalY, 100f,
                    out reflLocalVerts, out reflTris, out truncated, out passesRun, out truncReason);
            }
            else
            {
                SubdivideForReflection(compactVertsArr, compactTris, l2w, MaxReflEdgeM, MaxReflVerts,
                    out reflLocalVerts, out reflTris, out truncated, out passesRun, out truncReason);
            }
            float postMaxEdge = ComputeMaxEdgeMeters(reflLocalVerts, reflTris, l2w);

            int rvCount = reflLocalVerts.Length;
            Vector2[] reflUVs = new Vector2[rvCount];
            Color32[] reflColors = new Color32[rvCount];
            Color32 clear = new Color32(255, 255, 255, 0);
            float minWY = float.MaxValue, maxWY = float.MinValue;
            for (int i = 0; i < rvCount; i++)
            {
                Vector3 wp = l2w.MultiplyPoint3x4(reflLocalVerts[i]);
                float y = wp.y + ReflYOffsetM;
                reflColors[i] = clear;
                if (y < minWY) minWY = y;
                if (y > maxWY) maxWY = y;
            }

            Mesh reflMesh = new Mesh
            {
                name = "NO_InlandReflMesh_" + origMesh.name,
                indexFormat = rvCount > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16,
                hideFlags = HideFlags.HideAndDontSave
            };
            reflMesh.MarkDynamic();
            reflMesh.vertices = reflLocalVerts;
            reflMesh.uv = reflUVs;
            reflMesh.colors32 = reflColors;
            reflMesh.triangles = reflTris;
            reflMesh.RecalculateBounds();

            GameObject reflGo = new GameObject("NO_InlandRefl_" + goName)
            {
                layer = PhysicsLayers.Water,
                hideFlags = HideFlags.HideAndDontSave
            };
            reflGo.transform.SetParent(mr.transform, false);
            reflGo.transform.localPosition = new Vector3(0f, ReflYOffsetM / Mathf.Max(0.01f, mr.transform.lossyScale.y), 0f);
            reflGo.transform.localRotation = Quaternion.identity;
            reflGo.transform.localScale = Vector3.one;
            MeshFilter reflMf = reflGo.AddComponent<MeshFilter>();
            MeshRenderer reflRend = reflGo.AddComponent<MeshRenderer>();
            reflRend.shadowCastingMode = ShadowCastingMode.Off;
            reflRend.receiveShadows = false;
            reflMf.sharedMesh = reflMesh;
            if ((object)_reflSlots[0].Material != null) reflRend.sharedMaterial = _reflSlots[0].Material;
            reflRend.enabled = false;

            _entries.Add(new Entry
            {
                VanillaRenderer = mr,
                ReflGo = reflGo,
                ReflRenderer = reflRend,
                ReflMesh = reflMesh,
                ReflLocalVerts = reflLocalVerts,
                ReflUVs = reflUVs,
                ReflColors = reflColors,
                Truncated = truncated,
                IsReservoir = isReservoir,
                MedianLocalY = medianLocalY,
                LiveSurfaceY = isReservoir ? (ReservoirGlobalPlaneY + Datum.originPosition.y) : medianWorldY,
                AssignedReflSlot = -1
            });

            if (NuclearOceanPlugin.IsDebugLogging)
            {
                NuclearOceanPlugin.Log?.LogInfo(
                    $"[InlandWaterSurface] Overlay '{goName}' rv={rvCount} tris={reflTris.Length / 3} truncated={truncated} wY={minWY:F1}..{maxWY:F1} (spread={maxWY - minWY:F2}m)");
            }
        }

        internal void SetBlockCountFromRescan(int blockCount)
        {
            _lastWaterBlockCount = blockCount;
        }

        internal void RenderReflections(Camera cam, float seaY)
        {
            _ = seaY;
            for (int i = 0; i < MaxReflPlanes; i++)
            {
                if (_reflSlots[i] != null) _reflSlots[i].HasFrame = false;
            }

            if (!NuclearOceanPlugin.IsReservoirVisualEnabled || _entries.Count == 0 || (object)cam == null || (UnityEngine.Object)cam == null)
            {
                return;
            }

            Vector3 camPos = cam.transform.position;
            GeometryUtility.CalculateFrustumPlanes(cam, _frustumPlanes);
            for (int s = 0; s < MaxReflPlanes; s++)
            {
                _bandCounts[s] = 0;
                _bandSumY[s] = 0f;
            }

            int validCount = 0;
            float bestDist0 = float.MaxValue;
            float seedY0 = 0f;
            for (int i = 0; i < _entries.Count; i++)
            {
                Entry e = _entries[i];
                e.AssignedReflSlot = -1;
                e.VisibleThisFrame = false;
                if ((object)e.VanillaRenderer == null || (UnityEngine.Object)e.VanillaRenderer == null || !e.VanillaRenderer.gameObject.activeInHierarchy)
                {
                    continue;
                }

                Bounds wb = e.VanillaRenderer.bounds;
                if (!GeometryUtility.TestPlanesAABB(_frustumPlanes, wb))
                {
                    continue;
                }

                e.VisibleThisFrame = true;
                e.LastDistSq = wb.SqrDistance(camPos);
                float liveY = e.IsReservoir
                    ? (ReservoirGlobalPlaneY + Datum.originPosition.y)
                    : e.VanillaRenderer.transform.TransformPoint(new Vector3(0f, e.MedianLocalY, 0f)).y;
                e.LiveSurfaceY = liveY;

                if (camPos.y <= liveY + 0.25f) continue;

                validCount++;
                if (e.LastDistSq < bestDist0)
                {
                    bestDist0 = e.LastDistSq;
                    seedY0 = liveY;
                }
            }

            if (validCount == 0) return;

            bool hasSeed1 = false;
            float seedY1 = 0f;
            float bestDist1 = float.MaxValue;
            for (int i = 0; i < _entries.Count; i++)
            {
                Entry e = _entries[i];
                if (!e.VisibleThisFrame || camPos.y <= e.LiveSurfaceY + 0.25f) continue;
                if (Mathf.Abs(e.LiveSurfaceY - seedY0) <= 8f)
                {
                    e.AssignedReflSlot = 0;
                    _bandSumY[0] += e.LiveSurfaceY;
                    _bandCounts[0]++;
                }
                else if (e.LastDistSq < bestDist1)
                {
                    bestDist1 = e.LastDistSq;
                    seedY1 = e.LiveSurfaceY;
                    hasSeed1 = true;
                }
            }

            if (hasSeed1 && MaxReflPlanes > 1)
            {
                for (int i = 0; i < _entries.Count; i++)
                {
                    Entry e = _entries[i];
                    if (!e.VisibleThisFrame || e.AssignedReflSlot >= 0 || camPos.y <= e.LiveSurfaceY + 0.25f) continue;
                    if (Mathf.Abs(e.LiveSurfaceY - seedY1) <= 8f)
                    {
                        e.AssignedReflSlot = 1;
                        _bandSumY[1] += e.LiveSurfaceY;
                        _bandCounts[1]++;
                    }
                }
            }

            for (int s = 0; s < MaxReflPlanes; s++)
            {
                if (_bandCounts[s] <= 0 || _reflSlots[s].Reflection == null || _reflSlots[s].Material == null) continue;
                float planeY = _bandSumY[s] / _bandCounts[s];
                if (_reflSlots[s].Reflection.Render(cam, planeY, forceObliqueClip: true))
                {
                    _reflSlots[s].HasFrame = true;
                    _reflSlots[s].PlaneY = planeY;
                    NuclearOceanRenderer.SetMatTexture(_reflSlots[s].Material, _reflSlots[s].UsesBaseMap, _reflSlots[s].Reflection.ReflectionTexture);
                }
            }
        }

        internal void HideWrappersAndRestoreVanilla()
        {
            for (int i = 0; i < _entries.Count; i++)
            {
                Entry e = _entries[i];
                if ((object)e.ReflRenderer != null) e.ReflRenderer.enabled = false;
            }
        }

        internal bool UpdateAndPrepare(
            Camera cam,
            Vector3 camPos,
            float seaY,
            Vector3 datumOrigin,
            bool wantWaves,
            bool wantRefl,
            NuclearOceanPlanarReflection oceanPlanarRefl,
            Material oceanReflMat,
            bool hasOceanReflFrame,
            Color envReflTint,
            float envReflInt,
            Color envFoamColor,
            float stormFactor,
            float normalStrength,
            float foamMaster,
            float foamTex0WorldM,
            float foamScrollUvPerSec,
            float simTime)
        {
            _ = seaY;
            _ = oceanPlanarRefl;
            _ = oceanReflMat;
            _ = hasOceanReflFrame;
            _ = envFoamColor;
            _ = normalStrength;
            _ = foamMaster;
            _ = foamTex0WorldM;
            _ = foamScrollUvPerSec;
            _ = simTime;

            WaterManager wm = SceneSingleton<WaterManager>.i;
            int blockCount = (object)wm != null && (UnityEngine.Object)wm != null ? WaterManager.GetWaterBlocks().waterBlocks.Length : 0;
            bool needsRescan = blockCount != _lastWaterBlockCount;
            if (needsRescan) _lastWaterBlockCount = blockCount;

            if (_entries.Count == 0) return needsRescan;

            bool showRefl = wantWaves && wantRefl && NuclearOceanPlugin.IsReservoirVisualEnabled;
            if (!showRefl)
            {
                HideWrappersAndRestoreVanilla();
                return needsRescan;
            }

            float reflMaster = Mathf.Clamp(
                NuclearOceanPlugin.ReflectionIntensityValue * (envReflInt / 0.75f) * (1f - stormFactor * 0.30f),
                0.30f, 0.45f);
            float reflDistort = (NuclearOceanPlugin.ReflectionDistortionValue / 2.5f) * 0.038f;
            float reflDistortU = reflDistort * 0.75f;
            float reflDistortV = reflDistort * 1.50f;
            float hqRadius = Mathf.Clamp(NuclearOceanPlugin.OceanDetailValue, 1, 5) * 0.10f * Mathf.Clamp(PlayerSettings.graphics.ShadowDistance, 500f, 15000f);
            float fresnelPower = NuclearOceanPlugin.FresnelPowerValue;
            float minFresnel = NuclearOceanPlugin.MinFresnelValue;
            bool fastFresnelSq = Mathf.Abs(fresnelPower - 2f) < 0.01f;

            bool fogOn = RenderSettings.fog;
            FogMode fogMode = RenderSettings.fogMode;
            float fogDensity = RenderSettings.fogDensity;
            float fogStart = RenderSettings.fogStartDistance;
            float fogInvSpan = 1f / Mathf.Max(RenderSettings.fogEndDistance - fogStart, 1f);

            byte reflR = (byte)Mathf.Clamp(Mathf.RoundToInt(envReflTint.r * 255f), 0, 255);
            byte reflG = (byte)Mathf.Clamp(Mathf.RoundToInt(envReflTint.g * 255f), 0, 255);
            byte reflB = (byte)Mathf.Clamp(Mathf.RoundToInt(envReflTint.b * 255f), 0, 255);

            Matrix4x4 rvp = cam.projectionMatrix * cam.worldToCameraMatrix;
            float r00 = rvp.m00, r01 = rvp.m01, r02 = rvp.m02, r03 = rvp.m03;
            float r10 = rvp.m10, r11 = rvp.m11, r12 = rvp.m12, r13 = rvp.m13;
            float r30 = rvp.m30, r31 = rvp.m31, r32 = rvp.m32, r33 = rvp.m33;
            float camX = camPos.x, camY = camPos.y, camZ = camPos.z;

            for (int i = 0; i < _entries.Count; i++)
            {
                Entry e = _entries[i];
                if ((object)e.VanillaRenderer == null || (UnityEngine.Object)e.VanillaRenderer == null || !e.VanillaRenderer.gameObject.activeInHierarchy)
                {
                    if ((object)e.ReflRenderer != null) e.ReflRenderer.enabled = false;
                    continue;
                }

                e.LiveSurfaceY = e.IsReservoir
                    ? (ReservoirGlobalPlaneY + datumOrigin.y)
                    : e.VanillaRenderer.transform.TransformPoint(new Vector3(0f, e.MedianLocalY, 0f)).y;

                bool hasRefl = false;
                Material targetReflMat = null;
                ReflSlot slot = null;
                if (e.VisibleThisFrame && e.AssignedReflSlot >= 0 && e.AssignedReflSlot < MaxReflPlanes)
                {
                    slot = _reflSlots[e.AssignedReflSlot];
                    
                    if (slot.HasFrame && slot.Reflection != null && slot.Reflection.HasValidFrame && slot.Material != null &&
                        Mathf.Abs(slot.PlaneY - e.LiveSurfaceY) <= 1.0f)
                    {
                        hasRefl = true;
                        targetReflMat = slot.Material;
                    }
                }

                float altFade = Mathf.Clamp01((camY - (e.LiveSurfaceY + 0.25f)) / 4.0f);
                if (!hasRefl || altFade <= 0.001f)
                {
                    e.ReflRenderer.enabled = false;
                    continue;
                }

                e.ReflRenderer.enabled = true;
                if (!ReferenceEquals(e.ReflRenderer.sharedMaterial, targetReflMat))
                {
                    e.ReflRenderer.sharedMaterial = targetReflMat;
                }

                Matrix4x4 l2w = e.VanillaRenderer.transform.localToWorldMatrix;
                int rvCount = e.ReflLocalVerts.Length;
                float minWY = float.MaxValue, maxWY = float.MinValue;
                float maxDu = 0f, maxDv = 0f;
                for (int v = 0; v < rvCount; v++)
                {
                    Vector3 wp = l2w.MultiplyPoint3x4(e.ReflLocalVerts[v]);
                    float wy = wp.y + ReflYOffsetM;
                    if (wy < minWY) minWY = wy;
                    if (wy > maxWY) maxWY = wy;

                    float rw = r30 * wp.x + r31 * wp.y + r32 * wp.z + r33;
                    if (rw <= 0.05f)
                    {
                        e.ReflUVs[v] = Vector2.zero;
                        e.ReflColors[v] = new Color32(reflR, reflG, reflB, 0);
                        continue;
                    }

                    float rx0 = wp.x - camX, ry0 = wp.y - camY, rz0 = wp.z - camZ;
                    float dist3D = Mathf.Sqrt(rx0 * rx0 + ry0 * ry0 + rz0 * rz0);

                    float fogVis = 1f;
                    if (fogOn)
                    {
                        if (fogMode == FogMode.Linear) fogVis = 1f - (dist3D - fogStart) * fogInvSpan;
                        else if (fogMode == FogMode.Exponential) fogVis = Mathf.Exp(-fogDensity * dist3D);
                        else { float fd = fogDensity * dist3D; fogVis = Mathf.Exp(-(fd * fd)); }
                        if (fogVis < 0f) fogVis = 0f; else if (fogVis > 1f) fogVis = 1f;
                    }

                    float invW = 0.5f / rw;
                    float ru = (r00 * wp.x + r01 * wp.y + r02 * wp.z + r03) * invW + 0.5f;
                    float rv = (r10 * wp.x + r11 * wp.y + r12 * wp.z + r13) * invW + 0.5f;

                    float distCalm = 1f - dist3D * (1f / 2600f);
                    if (reflDistort > 0.00001f && distCalm > 0f)
                    {
                        WaveField.Fft.SampleVisual(wp.x - datumOrigin.x, wp.z - datumOrigin.z, dist3D, hqRadius,
                            out _, out _, out _, out float sx, out float sz, out _);
                        float du = Mathf.Clamp(sx * reflDistortU * distCalm, -0.0025f, 0.0025f);
                        float dv = Mathf.Clamp(sz * reflDistortV * distCalm, -0.0045f, 0.0045f);
                        ru += du;
                        rv += dv;
                        float adu = Mathf.Abs(du);
                        float adv = Mathf.Abs(dv);
                        if (adu > maxDu) maxDu = adu;
                        if (adv > maxDv) maxDv = adv;
                    }

                    if (ru < 0.002f) ru = 0.002f; else if (ru > 0.998f) ru = 0.998f;
                    if (rv < 0.002f) rv = 0.002f; else if (rv > 0.998f) rv = 0.998f;
                    e.ReflUVs[v] = new Vector2(ru, rv);

                    float ndotv = dist3D > 1e-4f ? Mathf.Clamp01((camY - wp.y) / dist3D) : 1f;
                    float oneMinus = 1f - ndotv;
                    float fresPow = fastFresnelSq ? (oneMinus * oneMinus) : Mathf.Pow(oneMinus, fresnelPower);
                    float fresnel = Mathf.Clamp01(minFresnel + (1f - minFresnel) * fresPow);

                    float alpha = Mathf.Clamp01(fresnel * reflMaster * fogVis * altFade);
                    e.ReflColors[v] = new Color32(reflR, reflG, reflB, (byte)(alpha * 255f + 0.5f));
                }

                e.ReflMesh.SetUVs(0, e.ReflUVs, 0, rvCount, NuclearOceanRenderer.FastMeshUpdateFlags);
                e.ReflMesh.SetColors(e.ReflColors, 0, rvCount, NuclearOceanRenderer.FastMeshUpdateFlags);

                if (NuclearOceanPlugin.IsDebugLogging &&
                    Time.unscaledTime >= _nextReflFullLogTime &&
                    string.Equals(e.VanillaRenderer.gameObject.name, "reservoir1_visible", StringComparison.Ordinal))
                {
                    _nextReflFullLogTime = Time.unscaledTime + 2.0f;
                    byte minA = 255, maxA = 0;
                    float minU = float.MaxValue, maxU = float.MinValue, minV = float.MaxValue, maxV = float.MinValue;
                    for (int v = 0; v < rvCount; v++)
                    {
                        byte a = e.ReflColors[v].a;
                        if (a < minA) minA = a;
                        if (a > maxA) maxA = a;
                        float u = e.ReflUVs[v].x, vv = e.ReflUVs[v].y;
                        if (u < minU) minU = u; if (u > maxU) maxU = u;
                        if (vv < minV) minV = vv; if (vv > maxV) maxV = vv;
                    }
                    int matQ = targetReflMat.renderQueue;
                    string srcB = targetReflMat.HasProperty(PropSrcBlend) ? targetReflMat.GetFloat(PropSrcBlend).ToString("F0") : "n/a";
                    string dstB = targetReflMat.HasProperty(PropDstBlend) ? targetReflMat.GetFloat(PropDstBlend).ToString("F0") : "n/a";
                    bool hasLit = Shader.Find("Universal Render Pipeline/Lit") != null;
                    bool hasParticlesLit = Shader.Find("Universal Render Pipeline/Particles/Lit") != null;
                    NuclearOceanPlugin.Log?.LogInfo(
                        $"[InlandReflFull] en={e.ReflRenderer.enabled} isVis={e.ReflRenderer.isVisible} rv={rvCount} truncated={e.Truncated} " +
                        $"alpha={minA}..{maxA} U={minU:F3}..{maxU:F3} V={minV:F3}..{maxV:F3} wY={minWY:F2}..{maxWY:F2} spread={maxWY - minWY:F3}m " +
                        $"slot={e.AssignedReflSlot} planeY={slot.PlaneY:F1} camY={camY:F1} datumY={datumOrigin.y:F1} reflMaster={reflMaster:F2} " +
                        $"matQ={matQ} srcB={srcB} dstB={dstB} maxDu={maxDu:F5} maxDv={maxDv:F5} hasLit={hasLit} hasParticlesLit={hasParticlesLit}");
                }
            }

            return needsRescan;
        }

        private static float ComputeMaxEdgeMeters(Vector3[] localVerts, int[] tris, Matrix4x4 l2w)
        {
            float maxSq = 0f;
            for (int t = 0; t + 2 < tris.Length; t += 3)
            {
                Vector3 wa = l2w.MultiplyPoint3x4(localVerts[tris[t]]);
                Vector3 wb = l2w.MultiplyPoint3x4(localVerts[tris[t + 1]]);
                Vector3 wc = l2w.MultiplyPoint3x4(localVerts[tris[t + 2]]);
                float e0 = (wb - wa).sqrMagnitude;
                float e1 = (wc - wb).sqrMagnitude;
                float e2 = (wa - wc).sqrMagnitude;
                float m = Mathf.Max(e0, Mathf.Max(e1, e2));
                if (m > maxSq) maxSq = m;
            }
            return Mathf.Sqrt(maxSq);
        }

        private static void BuildUniformXZGrid(
            Vector3[] srcLocalVerts,
            int[] srcTris,
            Matrix4x4 l2w,
            float flatLocalY,
            float cellMeters,
            out Vector3[] outLocalVerts,
            out int[] outTris,
            out bool truncated,
            out int passesRun,
            out string truncReason)
        {
            truncated = false;
            passesRun = 1;
            truncReason = "uniform_grid";

            float minX = float.MaxValue, maxX = float.MinValue;
            float minZ = float.MaxValue, maxZ = float.MinValue;
            for (int i = 0; i < srcLocalVerts.Length; i++)
            {
                Vector3 v = srcLocalVerts[i];
                if (v.x < minX) minX = v.x;
                if (v.x > maxX) maxX = v.x;
                if (v.z < minZ) minZ = v.z;
                if (v.z > maxZ) maxZ = v.z;
            }

            float scaleX = Mathf.Max(0.01f, new Vector3(l2w.m00, l2w.m10, l2w.m20).magnitude);
            float scaleZ = Mathf.Max(0.01f, new Vector3(l2w.m02, l2w.m12, l2w.m22).magnitude);
            float stepX = cellMeters / scaleX;
            float stepZ = cellMeters / scaleZ;

            int nx = Mathf.Clamp(Mathf.CeilToInt((maxX - minX) / stepX), 1, 512);
            int nz = Mathf.Clamp(Mathf.CeilToInt((maxZ - minZ) / stepZ), 1, 512);
            stepX = (maxX - minX) / nx;
            stepZ = (maxZ - minZ) / nz;

            
            int triCount = srcTris.Length / 3;
            float[] tMinX = new float[triCount], tMaxX = new float[triCount];
            float[] tMinZ = new float[triCount], tMaxZ = new float[triCount];
            Vector2[] ta = new Vector2[triCount], tb = new Vector2[triCount], tc = new Vector2[triCount];
            for (int t = 0; t < triCount; t++)
            {
                Vector3 va = srcLocalVerts[srcTris[t * 3]];
                Vector3 vb = srcLocalVerts[srcTris[t * 3 + 1]];
                Vector3 vc = srcLocalVerts[srcTris[t * 3 + 2]];
                ta[t] = new Vector2(va.x, va.z);
                tb[t] = new Vector2(vb.x, vb.z);
                tc[t] = new Vector2(vc.x, vc.z);
                tMinX[t] = Mathf.Min(va.x, Mathf.Min(vb.x, vc.x));
                tMaxX[t] = Mathf.Max(va.x, Mathf.Max(vb.x, vc.x));
                tMinZ[t] = Mathf.Min(va.z, Mathf.Min(vb.z, vc.z));
                tMaxZ[t] = Mathf.Max(va.z, Mathf.Max(vb.z, vc.z));
            }

            Dictionary<long, int> vertMap = new Dictionary<long, int>(4096);
            List<Vector3> verts = new List<Vector3>(4096);
            List<int> tris = new List<int>(8192);
            int stride = nx + 1;

            int GetGridVert(int ix, int iz)
            {
                long key = ((long)iz * stride) + ix;
                if (vertMap.TryGetValue(key, out int idx)) return idx;
                idx = verts.Count;
                vertMap[key] = idx;
                verts.Add(new Vector3(minX + ix * stepX, flatLocalY, minZ + iz * stepZ));
                return idx;
            }

            bool[] keep = new bool[nx * nz];
            for (int iz = 0; iz < nz; iz++)
            {
                float z0 = minZ + iz * stepZ;
                float z1 = z0 + stepZ;
                float cz = z0 + 0.5f * stepZ;
                for (int ix = 0; ix < nx; ix++)
                {
                    float x0 = minX + ix * stepX;
                    float x1 = x0 + stepX;
                    float cx = x0 + 0.5f * stepX;
                    bool inside = false;
                    for (int t = 0; t < triCount; t++)
                    {
                        if (x1 < tMinX[t] || x0 > tMaxX[t] || z1 < tMinZ[t] || z0 > tMaxZ[t]) continue;
                        if (PointInTri2D(cx, cz, ta[t], tb[t], tc[t]) ||
                            PointInTri2D(x0, z0, ta[t], tb[t], tc[t]) ||
                            PointInTri2D(x1, z0, ta[t], tb[t], tc[t]) ||
                            PointInTri2D(x0, z1, ta[t], tb[t], tc[t]) ||
                            PointInTri2D(x1, z1, ta[t], tb[t], tc[t]))
                        {
                            inside = true;
                            break;
                        }
                    }
                    if (inside) keep[iz * nx + ix] = true;
                }
            }

            
            for (int iz = 0; iz < nz; iz++)
            {
                for (int ix = 0; ix < nx; ix++)
                {
                    bool emit = keep[iz * nx + ix];
                    if (!emit)
                    {
                        int yMin = iz > 0 ? iz - 1 : 0;
                        int yMax = iz + 1 < nz ? iz + 1 : nz - 1;
                        int xMin = ix > 0 ? ix - 1 : 0;
                        int xMax = ix + 1 < nx ? ix + 1 : nx - 1;
                        for (int dy = yMin; dy <= yMax && !emit; dy++)
                        {
                            for (int dx = xMin; dx <= xMax; dx++)
                            {
                                if (keep[dy * nx + dx])
                                {
                                    emit = true;
                                    break;
                                }
                            }
                        }
                    }
                    if (!emit) continue;

                    int v00 = GetGridVert(ix, iz);
                    int v10 = GetGridVert(ix + 1, iz);
                    int v01 = GetGridVert(ix, iz + 1);
                    int v11 = GetGridVert(ix + 1, iz + 1);
                    tris.Add(v00); tris.Add(v01); tris.Add(v10);
                    tris.Add(v10); tris.Add(v01); tris.Add(v11);
                }
            }

            outLocalVerts = verts.ToArray();
            outTris = tris.ToArray();
        }

        private static bool PointInTri2D(float px, float pz, Vector2 a, Vector2 b, Vector2 c)
        {
            float d1 = (px - b.x) * (a.y - b.y) - (a.x - b.x) * (pz - b.y);
            float d2 = (px - c.x) * (b.y - c.y) - (b.x - c.x) * (pz - c.y);
            float d3 = (px - a.x) * (c.y - a.y) - (c.x - a.x) * (pz - a.y);
            bool hasNeg = (d1 < 0f) || (d2 < 0f) || (d3 < 0f);
            bool hasPos = (d1 > 0f) || (d2 > 0f) || (d3 > 0f);
            return !(hasNeg && hasPos);
        }

        private static void SubdivideForReflection(
            Vector3[] srcLocalVerts,
            int[] srcTris,
            Matrix4x4 l2w,
            float maxEdgeMeters,
            int maxVerts,
            out Vector3[] outLocalVerts,
            out int[] outTris,
            out bool truncated,
            out int passesRun,
            out string truncReason)
        {
            List<Vector3> verts = new List<Vector3>(srcLocalVerts);
            List<int> tris = new List<int>(srcTris);
            float maxEdgeSq = maxEdgeMeters * maxEdgeMeters;
            Dictionary<long, int> midCache = new Dictionary<long, int>(1024);
            truncated = false;
            passesRun = 0;
            truncReason = "none";

            for (int pass = 0; pass < 16 && verts.Count < maxVerts; pass++)
            {
                passesRun = pass + 1;
                midCache.Clear();
                List<int> nextTris = new List<int>(tris.Count);
                bool anySplit = false;

                for (int t = 0; t + 2 < tris.Count; t += 3)
                {
                    int a = tris[t], b = tris[t + 1], c = tris[t + 2];
                    Vector3 wa = l2w.MultiplyPoint3x4(verts[a]);
                    Vector3 wb = l2w.MultiplyPoint3x4(verts[b]);
                    Vector3 wc = l2w.MultiplyPoint3x4(verts[c]);
                    float e0 = (wb - wa).sqrMagnitude;
                    float e1 = (wc - wb).sqrMagnitude;
                    float e2 = (wa - wc).sqrMagnitude;
                    float maxE = Mathf.Max(e0, Mathf.Max(e1, e2));
                    if (maxE > maxEdgeSq)
                    {
                        if (verts.Count < maxVerts)
                        {
                            anySplit = true;
                            if (e0 >= e1 && e0 >= e2)
                            {
                                int m = GetMid(a, b, verts, midCache);
                                nextTris.Add(a); nextTris.Add(m); nextTris.Add(c);
                                nextTris.Add(m); nextTris.Add(b); nextTris.Add(c);
                            }
                            else if (e1 >= e2)
                            {
                                int m = GetMid(b, c, verts, midCache);
                                nextTris.Add(a); nextTris.Add(b); nextTris.Add(m);
                                nextTris.Add(a); nextTris.Add(m); nextTris.Add(c);
                            }
                            else
                            {
                                int m = GetMid(c, a, verts, midCache);
                                nextTris.Add(a); nextTris.Add(b); nextTris.Add(m);
                                nextTris.Add(m); nextTris.Add(b); nextTris.Add(c);
                            }
                            continue;
                        }
                        if (!truncated)
                        {
                            truncReason = $"hitMaxVerts({maxVerts})_pass{passesRun}_tri{t / 3}";
                        }
                        truncated = true;
                    }
                    nextTris.Add(a); nextTris.Add(b); nextTris.Add(c);
                }

                tris = nextTris;
                if (!anySplit) break;
            }

            if (!truncated && verts.Count >= maxVerts)
            {
                truncReason = $"reachedMaxVerts({maxVerts})_atPass{passesRun}";
            }

            outLocalVerts = verts.ToArray();
            outTris = tris.ToArray();
        }

        private static int GetMid(int a, int b, List<Vector3> verts, Dictionary<long, int> cache)
        {
            long lo = a < b ? a : b;
            long hi = a < b ? b : a;
            long key = (lo << 32) | (uint)hi;
            if (cache.TryGetValue(key, out int idx)) return idx;
            idx = verts.Count;
            verts.Add((verts[a] + verts[b]) * 0.5f);
            cache[key] = idx;
            return idx;
        }

        private static bool ReadMeshData(Mesh srcMesh, out Vector3[] verts, out int[][] subTris)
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
            for (int i = 0; i < MaxReflPlanes; i++)
            {
                if (_reflSlots[i] != null)
                {
                    _reflSlots[i].Reflection?.Dispose();
                    _reflSlots[i].Reflection = null;
                    DestroySafe(ref _reflSlots[i].Material);
                }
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
