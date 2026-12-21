using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace NuclearOcean
{
    
    
    
    
    
    
    
    
    
    internal sealed class OceanVisSurface : IDisposable
    {
        private const int GridCells = 96;
        private const float GridForwardMaxM = 25000f;
        private const float GridHalfWidthM = 15000f;
        private const float SnapStepM = 5f;

        private static readonly int PropSrcBlend = Shader.PropertyToID("_SrcBlend");
        private static readonly int PropDstBlend = Shader.PropertyToID("_DstBlend");
        private static readonly int PropZTest = Shader.PropertyToID("_ZTest");
        private static readonly int PropZWrite = Shader.PropertyToID("_ZWrite");

        private NuclearOceanPlanarReflection _reflection;
        private Material _reflMat;
        private bool _usesBaseMap;
        private bool _hasFrame;
        private float _lastPlaneY;
        private float _nextDiagLogTime;
        private float _minCellM;
        private float _maxCellM;
        private Matrix4x4 _lastLateUpdateVP = Matrix4x4.identity;

        private GameObject _reflGo;
        private MeshRenderer _reflRenderer;
        private Mesh _reflMesh;
        private Vector3[] _localVerts;
        private Vector2[] _uvs;
        private Color32[] _colors;

        internal static bool ShouldBeActive =>
            !NuclearOceanPlugin.IsPhysicsEnabled && NuclearOceanPlugin.IsVisualEnabled;

        internal OceanVisSurface()
        {
            _reflection = new NuclearOceanPlanarReflection();
            _reflMat = NuclearOceanRenderer.CreateTransparentUnlitMaterial("NO_OceanVisReflMat", 2505, out _usesBaseMap);
            if ((object)_reflMat != null)
            {
                _reflMat.renderQueue = 2505;
                if (_reflMat.HasProperty(PropSrcBlend)) _reflMat.SetFloat(PropSrcBlend, (float)BlendMode.SrcAlpha);
                if (_reflMat.HasProperty(PropDstBlend)) _reflMat.SetFloat(PropDstBlend, (float)BlendMode.One);
                if (_reflMat.HasProperty(PropZTest)) _reflMat.SetInt(PropZTest, (int)CompareFunction.LessEqual);
                if (_reflMat.HasProperty(PropZWrite)) _reflMat.SetInt(PropZWrite, 0);
            }

            BuildGridMesh();

            _reflGo = new GameObject("NO_OceanVisRefl")
            {
                layer = PhysicsLayers.Water,
                hideFlags = HideFlags.HideAndDontSave
            };
            MeshFilter mf = _reflGo.AddComponent<MeshFilter>();
            _reflRenderer = _reflGo.AddComponent<MeshRenderer>();
            _reflRenderer.shadowCastingMode = ShadowCastingMode.Off;
            _reflRenderer.receiveShadows = false;
            mf.sharedMesh = _reflMesh;
            if ((object)_reflMat != null) _reflRenderer.sharedMaterial = _reflMat;
            _reflRenderer.enabled = false;
        }

        private void BuildGridMesh()
        {
            int side = GridCells + 1;
            int vCount = side * side;
            _localVerts = new Vector3[vCount];
            _uvs = new Vector2[vCount];
            _colors = new Color32[vCount];
            Color32 clear = new Color32(255, 255, 255, 0);

            
            
            float[] axisX = new float[side];
            float[] axisZ = new float[side];
            for (int i = 0; i < side; i++)
            {
                float tx = (i / (float)GridCells) * 2f - 1f; 
                float sx = tx < 0f ? -1f : 1f;
                axisX[i] = sx * Mathf.Pow(Mathf.Abs(tx), 2.5f) * GridHalfWidthM;

                float tz = i / (float)GridCells; 
                axisZ[i] = 0.5f + Mathf.Pow(tz, 3.2f) * GridForwardMaxM;
            }
            _minCellM = float.MaxValue;
            _maxCellM = 0f;
            for (int i = 0; i < GridCells; i++)
            {
                float dz = Mathf.Abs(axisZ[i + 1] - axisZ[i]);
                if (dz < _minCellM) _minCellM = dz;
                if (dz > _maxCellM) _maxCellM = dz;
            }

            for (int z = 0; z < side; z++)
            {
                float lz = axisZ[z];
                for (int x = 0; x < side; x++)
                {
                    int idx = z * side + x;
                    _localVerts[idx] = new Vector3(axisX[x], 0f, lz);
                    _colors[idx] = clear;
                }
            }

            int[] tris = new int[GridCells * GridCells * 6];
            int ti = 0;
            for (int z = 0; z < GridCells; z++)
            {
                for (int x = 0; x < GridCells; x++)
                {
                    int v00 = z * side + x;
                    int v10 = v00 + 1;
                    int v01 = v00 + side;
                    int v11 = v01 + 1;
                    tris[ti++] = v00;
                    tris[ti++] = v01;
                    tris[ti++] = v10;
                    tris[ti++] = v10;
                    tris[ti++] = v01;
                    tris[ti++] = v11;
                }
            }

            _reflMesh = new Mesh
            {
                name = "NO_OceanVisReflMesh",
                hideFlags = HideFlags.HideAndDontSave
            };
            _reflMesh.MarkDynamic();
            _reflMesh.vertices = _localVerts;
            _reflMesh.uv = _uvs;
            _reflMesh.colors32 = _colors;
            _reflMesh.triangles = tris;
            _reflMesh.bounds = new Bounds(new Vector3(0f, 0f, GridForwardMaxM * 0.5f), new Vector3(GridHalfWidthM * 2f + 1000f, 100f, GridForwardMaxM + 1000f));
        }

        internal void Hide()
        {
            _hasFrame = false;
            if ((object)_reflRenderer != null) _reflRenderer.enabled = false;
        }

        internal void RenderReflections(Camera cam, float seaY)
        {
            _ = seaY;
            _hasFrame = false;
            if (!ShouldBeActive || !NuclearOceanPlugin.IsReflectionsEnabled ||
                (object)cam == null || (UnityEngine.Object)cam == null ||
                cam.cameraType != CameraType.Game || !ReferenceEquals(cam, Camera.main) ||
                _reflection == null || (object)_reflMat == null || (UnityEngine.Object)_reflMat == null)
            {
                if ((object)_reflRenderer != null) _reflRenderer.enabled = false;
                return;
            }

            float planeY = Datum.originPosition.y;
            if (cam.transform.position.y <= planeY + 0.25f)
            {
                if ((object)_reflRenderer != null) _reflRenderer.enabled = false;
                return;
            }

            if (_reflection.Render(cam, planeY, forceObliqueClip: true))
            {
                RenderTexture rt = _reflection.ReflectionTexture;
                if ((object)rt != null && rt.IsCreated())
                {
                    _hasFrame = true;
                    _lastPlaneY = planeY;
                    _lastLateUpdateVP = _reflection.LastReflVP;
                    NuclearOceanRenderer.SetMatTexture(_reflMat, _usesBaseMap, rt);
                }
            }
        }

        internal void UpdateAndPrepare(Camera cam, Vector3 camPos, Color envReflTint, float envReflInt, float stormFactor)
        {
            if (!ShouldBeActive || !NuclearOceanPlugin.IsReflectionsEnabled ||
                (object)cam == null || (UnityEngine.Object)cam == null ||
                cam.cameraType != CameraType.Game || !ReferenceEquals(cam, Camera.main) ||
                !_hasFrame || _reflection == null || !_reflection.HasValidFrame ||
                (object)_reflMat == null || (UnityEngine.Object)_reflMat == null ||
                (object)_reflRenderer == null || (UnityEngine.Object)_reflRenderer == null ||
                (object)_reflMesh == null || (UnityEngine.Object)_reflMesh == null ||
                (object)_reflGo == null || (UnityEngine.Object)_reflGo == null)
            {
                if ((object)_reflRenderer != null && (UnityEngine.Object)_reflRenderer != null) _reflRenderer.enabled = false;
                return;
            }

            RenderTexture boundRt = _reflection.ReflectionTexture;
            if ((object)boundRt == null || !boundRt.IsCreated())
            {
                _reflRenderer.enabled = false;
                return;
            }

            float livePlaneY = Datum.originPosition.y;
            
            if (Mathf.Abs(_lastPlaneY - livePlaneY) > 1.0f)
            {
                _reflRenderer.enabled = false;
                return;
            }

            float altFade = Mathf.Clamp01((camPos.y - (livePlaneY + 0.25f)) / 4.0f);
            if (altFade <= 0.001f)
            {
                _reflRenderer.enabled = false;
                return;
            }

            float snappedX = Mathf.Round(camPos.x / SnapStepM) * SnapStepM;
            float snappedZ = Mathf.Round(camPos.z / SnapStepM) * SnapStepM;
            float originY = livePlaneY;
            Vector3 fwdXZ = new Vector3(cam.transform.forward.x, 0f, cam.transform.forward.z);
            float yawRad = fwdXZ.sqrMagnitude > 1e-6f ? Mathf.Atan2(fwdXZ.x, fwdXZ.z) : 0f;
            float cosY = Mathf.Cos(yawRad);
            float sinY = Mathf.Sin(yawRad);
            Quaternion yawRot = Quaternion.Euler(0f, yawRad * Mathf.Rad2Deg, 0f);
            _reflGo.transform.SetPositionAndRotation(new Vector3(snappedX, originY, snappedZ), yawRot);

            float reflMaster = Mathf.Max(0f,
                NuclearOceanPlugin.ReflectionIntensityValue * (envReflInt / 0.75f) * (1f - stormFactor * 0.30f));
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

            int vCount = _localVerts.Length;
            bool doDiag = NuclearOceanPlugin.IsDebugLogging && Time.unscaledTime >= _nextDiagLogTime;
            float minU = float.MaxValue, maxU = float.MinValue, minV = float.MaxValue, maxV = float.MinValue;
            float minRw = float.MaxValue, maxRw = float.MinValue;
            int clippedCount = 0;
            byte minA = 255, maxA = 0;
            for (int v = 0; v < vCount; v++)
            {
                float lx = _localVerts[v].x;
                float lz = _localVerts[v].z;
                float wx = snappedX + lx * cosY + lz * sinY;
                float wy = originY;
                float wz = snappedZ - lx * sinY + lz * cosY;

                float rw = r30 * wx + r31 * wy + r32 * wz + r33;
                if (doDiag)
                {
                    if (rw < minRw) minRw = rw;
                    if (rw > maxRw) maxRw = rw;
                }
                if (rw <= 0.05f)
                {
                    if (doDiag) { clippedCount++; minA = 0; }
                    _uvs[v] = Vector2.zero;
                    _colors[v] = new Color32(reflR, reflG, reflB, 0);
                    continue;
                }

                float rwFade = Mathf.Clamp01((rw - 0.5f) / 2.0f);

                float dx = wx - camX, dy = wy - camY, dz = wz - camZ;
                float dist3D = Mathf.Sqrt(dx * dx + dy * dy + dz * dz);

                float fogVis = 1f;
                if (fogOn)
                {
                    if (fogMode == FogMode.Linear) fogVis = 1f - (dist3D - fogStart) * fogInvSpan;
                    else if (fogMode == FogMode.Exponential) fogVis = Mathf.Exp(-fogDensity * dist3D);
                    else { float fd = fogDensity * dist3D; fogVis = Mathf.Exp(-(fd * fd)); }
                    if (fogVis < 0f) fogVis = 0f; else if (fogVis > 1f) fogVis = 1f;
                }

                float invW = 0.5f / rw;
                float ru = (r00 * wx + r01 * wy + r02 * wz + r03) * invW + 0.5f;
                float rv = (r10 * wx + r11 * wy + r12 * wz + r13) * invW + 0.5f;
                if (ru < 0.002f) ru = 0.002f; else if (ru > 0.998f) ru = 0.998f;
                if (rv < 0.002f) rv = 0.002f; else if (rv > 0.998f) rv = 0.998f;
                _uvs[v] = new Vector2(ru, rv);

                float ndotv = dist3D > 1e-4f ? Mathf.Clamp01((camY - wy) / dist3D) : 1f;
                float oneMinus = 1f - ndotv;
                float fresPow = fastFresnelSq ? (oneMinus * oneMinus) : Mathf.Pow(oneMinus, fresnelPower);
                float fresnel = Mathf.Clamp01(minFresnel + (1f - minFresnel) * fresPow);

                float alpha = Mathf.Clamp01(fresnel * reflMaster * fogVis * altFade * rwFade);
                byte ab = (byte)(alpha * 255f + 0.5f);
                _colors[v] = new Color32(reflR, reflG, reflB, ab);

                if (doDiag)
                {
                    if (ru < minU) minU = ru; if (ru > maxU) maxU = ru;
                    if (rv < minV) minV = rv; if (rv > maxV) maxV = rv;
                    if (ab < minA) minA = ab; if (ab > maxA) maxA = ab;
                }
            }

            _reflMesh.SetUVs(0, _uvs, 0, vCount, NuclearOceanRenderer.FastMeshUpdateFlags);
            _reflMesh.SetColors(_colors, 0, vCount, NuclearOceanRenderer.FastMeshUpdateFlags);
            _reflRenderer.enabled = true;

            if (doDiag)
            {
                _nextDiagLogTime = Time.unscaledTime + 2.0f;
                float deltaMat = 0f;
                for (int i = 0; i < 16; i++)
                {
                    float d = Mathf.Abs(_lastLateUpdateVP[i] - rvp[i]);
                    if (d > deltaMat) deltaMat = d;
                }
                RenderTexture rt = _reflection.ReflectionTexture;
                LevelInfo lvl = NetworkSceneSingleton<LevelInfo>.i;
                bool useVolClouds = (object)lvl != null && (UnityEngine.Object)lvl != null && lvl.useVolumetricClouds;
                Bounds wb = _reflRenderer.bounds;
                Vector3 euler = cam.transform.eulerAngles;
                string shName = _reflMat != null && _reflMat.shader != null ? _reflMat.shader.name : "null";
                string srcB = _reflMat != null && _reflMat.HasProperty(PropSrcBlend) ? _reflMat.GetFloat(PropSrcBlend).ToString("F0") : "n/a";
                string dstB = _reflMat != null && _reflMat.HasProperty(PropDstBlend) ? _reflMat.GetFloat(PropDstBlend).ToString("F0") : "n/a";
                string zTest = _reflMat != null && _reflMat.HasProperty(PropZTest) ? _reflMat.GetInt(PropZTest).ToString() : "n/a";
                string zWrite = _reflMat != null && _reflMat.HasProperty(PropZWrite) ? _reflMat.GetInt(PropZWrite).ToString() : "n/a";
                NuclearOceanPlugin.Log?.LogInfo(
                    $"[OceanVisDiag] grid={GridCells}x{GridCells} verts={vCount} tris={GridCells * GridCells * 2} span={GridHalfWidthM * 2f:F0}x{GridForwardMaxM:F0}m " +
                    $"cell={_minCellM:F2}..{_maxCellM:F2}m wY={originY:F2}..{originY:F2}(spread=0.000m) bounds=({wb.min.x:F0},{wb.min.y:F1},{wb.min.z:F0})..({wb.max.x:F0},{wb.max.y:F1},{wb.max.z:F0}) " +
                    $"pos={_reflGo.transform.position} rot={_reflGo.transform.eulerAngles} scale={_reflGo.transform.lossyScale}\n" +
                    $"  heights: datumY={Datum.originPosition.y:F2} localSeaY={Datum.LocalSeaY:F2} lastPlaneY={_lastPlaneY:F2} livePlaneY={livePlaneY:F2} " +
                    $"camPos=({camX:F1},{camY:F1},{camZ:F1}) camEuler=({euler.x:F1},{euler.y:F1},{euler.z:F1})\n" +
                    $"  rt: {(rt != null ? $"{rt.width}x{rt.height} {rt.format} {rt.wrapMode}" : "null")} " +
                    $"cam: {cam.pixelWidth}x{cam.pixelHeight} near={cam.nearClipPlane:F2} far={cam.farClipPlane:F0} fov={cam.fieldOfView:F1} " +
                    $"forceOblique=True volClouds={useVolClouds} uvMode=CPU_PerVertex shader='{shName}' q={(_reflMat != null ? _reflMat.renderQueue : -1)} " +
                    $"srcB={srcB} dstB={dstB} zTest={zTest} zWrite={zWrite}\n" +
                    $"  verts: U={minU:F3}..{maxU:F3} V={minV:F3}..{maxV:F3} rw={minRw:F2}..{maxRw:F2} clipped={clippedCount}/{vCount} " +
                    $"maxDu=0.00000 maxDv=0.00000 alpha={minA}..{maxA} deltaMatrix={deltaMat:F5}");
            }
        }

        public void Dispose()
        {
            _hasFrame = false;
            if ((object)_reflMat != null && (UnityEngine.Object)_reflMat != null)
            {
                NuclearOceanRenderer.SetMatTexture(_reflMat, _usesBaseMap, null);
            }
            _reflection?.Dispose();
            _reflection = null;
            if ((object)_reflGo != null && (UnityEngine.Object)_reflGo != null)
            {
                UnityEngine.Object.Destroy(_reflGo);
                _reflGo = null;
            }
            if ((object)_reflMesh != null && (UnityEngine.Object)_reflMesh != null)
            {
                UnityEngine.Object.Destroy(_reflMesh);
                _reflMesh = null;
            }
            if ((object)_reflMat != null && (UnityEngine.Object)_reflMat != null)
            {
                UnityEngine.Object.Destroy(_reflMat);
                _reflMat = null;
            }
            _reflRenderer = null;
        }
    }
}
