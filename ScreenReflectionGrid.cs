using System;
using UnityEngine;
using UnityEngine.Rendering;
namespace NuclearOcean
{
    internal abstract class ReflectionOverlay : IDisposable
    {
        protected const float BoundsExtentM = 100000f;
        private GameObject _go;
        protected Mesh MeshData;
        internal MeshRenderer Renderer { get; private set; }
        protected ReflectionOverlay(string name, Material mat)
        {
            MeshData = new Mesh { name = name + "Mesh", hideFlags = HideFlags.HideAndDontSave };
            MeshData.MarkDynamic();
            _go = new GameObject(name) { layer = PhysicsLayers.Water, hideFlags = HideFlags.HideAndDontSave };
            _go.AddComponent<MeshFilter>().sharedMesh = MeshData;
            Renderer = _go.AddComponent<MeshRenderer>();
            Renderer.shadowCastingMode = ShadowCastingMode.Off;
            Renderer.receiveShadows = false;
            if ((object)mat != null) Renderer.sharedMaterial = mat;
            Renderer.enabled = false;
        }
        protected void Place(Vector3 camPos, float planeY) => _go.transform.position = new Vector3(camPos.x, planeY, camPos.z);
        public void Dispose()
        {
            if ((object)_go != null && (UnityEngine.Object)_go != null) UnityEngine.Object.Destroy(_go);
            if ((object)MeshData != null && (UnityEngine.Object)MeshData != null) UnityEngine.Object.Destroy(MeshData);
            _go = null;
            MeshData = null;
            Renderer = null;
        }
    }
    internal readonly struct ReflectionShading
    {
        private readonly float _reflMaster, _altFade;
        private readonly float _fresnelPower, _minFresnel, _fogDensity, _fogStart, _fogInvSpan;
        private readonly bool _fastFresnelSq, _fogOn;
        private readonly FogMode _fogMode;
        private readonly byte _r, _g, _b;
        internal ReflectionShading(Color envReflTint, float reflMaster, float altFade)
        {
            _reflMaster = reflMaster;
            _altFade = altFade;
            _fresnelPower = NuclearOceanPlugin.FresnelPowerValue;
            _minFresnel = NuclearOceanPlugin.MinFresnelValue;
            _fastFresnelSq = Mathf.Abs(_fresnelPower - 2f) < 0.01f;
            _fogOn = RenderSettings.fog;
            _fogMode = RenderSettings.fogMode;
            _fogDensity = RenderSettings.fogDensity;
            _fogStart = RenderSettings.fogStartDistance;
            _fogInvSpan = 1f / Mathf.Max(RenderSettings.fogEndDistance - _fogStart, 1f);
            _r = (byte)Mathf.Clamp(Mathf.RoundToInt(envReflTint.r * 255f), 0, 255);
            _g = (byte)Mathf.Clamp(Mathf.RoundToInt(envReflTint.g * 255f), 0, 255);
            _b = (byte)Mathf.Clamp(Mathf.RoundToInt(envReflTint.b * 255f), 0, 255);
        }
        internal Color32 Hidden => new Color32(_r, _g, _b, 0);
        internal Color32 Shade(float lx, float lz, float drop)
        {
            float dist3D = Mathf.Sqrt(lx * lx + drop * drop + lz * lz);
            float fogVis = 1f;
            if (_fogOn)
            {
                if (_fogMode == FogMode.Linear) fogVis = 1f - (dist3D - _fogStart) * _fogInvSpan;
                else if (_fogMode == FogMode.Exponential) fogVis = Mathf.Exp(-_fogDensity * dist3D);
                else { float fd = _fogDensity * dist3D; fogVis = Mathf.Exp(-(fd * fd)); }
                if (fogVis < 0f) fogVis = 0f; else if (fogVis > 1f) fogVis = 1f;
            }
            float ndotv = dist3D > 1e-4f ? Mathf.Clamp01(drop / dist3D) : 1f;
            float oneMinus = 1f - ndotv;
            float fresPow = _fastFresnelSq ? (oneMinus * oneMinus) : Mathf.Pow(oneMinus, _fresnelPower);
            float fresnel = Mathf.Clamp01(_minFresnel + (1f - _minFresnel) * fresPow);
            byte alpha = (byte)(Mathf.Clamp01(fresnel * _reflMaster * fogVis * _altFade) * 255f + 0.5f);
            return new Color32(_r, _g, _b, alpha);
        }
    }
    internal sealed class ScreenReflectionGrid : ReflectionOverlay
    {
        internal const int Cells = 96;
        private const int Side = Cells + 1;
        private const float MaxDepthM = 25000f;
        private readonly Vector3[] _verts = new Vector3[Side * Side];
        private readonly Vector2[] _uvs = new Vector2[Side * Side];
        private readonly Color32[] _colors = new Color32[Side * Side];
        private readonly Vector3[] _corners = new Vector3[4];
        internal ScreenReflectionGrid(string name, Material mat) : base(name, mat)
        {
            int[] tris = new int[Cells * Cells * 6];
            int ti = 0;
            for (int z = 0; z < Cells; z++)
            {
                for (int x = 0; x < Cells; x++)
                {
                    int v00 = z * Side + x;
                    int v10 = v00 + 1;
                    int v01 = v00 + Side;
                    int v11 = v01 + 1;
                    tris[ti++] = v00;
                    tris[ti++] = v01;
                    tris[ti++] = v10;
                    tris[ti++] = v10;
                    tris[ti++] = v01;
                    tris[ti++] = v11;
                }
            }
            MeshData.vertices = _verts;
            MeshData.uv = _uvs;
            MeshData.colors32 = _colors;
            MeshData.triangles = tris;
            MeshData.bounds = new Bounds(Vector3.zero, new Vector3(BoundsExtentM, 100f, BoundsExtentM));
        }
        internal void Project(Camera cam, Vector3 camPos, float planeY, Color envReflTint, float reflMaster, float altFade)
        {
            float height = camPos.y - planeY;
            Place(camPos, planeY);
            ReflectionShading shading = new ReflectionShading(envReflTint, reflMaster, altFade);
            cam.CalculateFrustumCorners(new Rect(0f, 0f, 1f, 1f), 1f, Camera.MonoOrStereoscopicEye.Mono, _corners);
            Transform camT = cam.transform;
            for (int i = 0; i < 4; i++) _corners[i] = camT.TransformDirection(_corners[i]);
            float limitY = -height / MaxDepthM;
            for (int x = 0; x < Side; x++)
            {
                float u = x / (float)Cells;
                Vector3 bottom = Vector3.LerpUnclamped(_corners[0], _corners[3], u);
                Vector3 rise = Vector3.LerpUnclamped(_corners[1], _corners[2], u) - bottom;
                float topY = bottom.y + rise.y;
                bool bottomHits = bottom.y <= limitY;
                bool topHits = topY <= limitY;
                bool hit = bottomHits || topHits;
                float v0 = 0f, v1 = 1f;
                if (bottomHits != topHits)
                {
                    float edge = Mathf.Clamp01((limitY - bottom.y) / rise.y);
                    if (bottomHits) v1 = edge; else v0 = edge;
                }
                else if (!hit)
                {
                    v0 = v1 = bottom.y < topY ? 0f : 1f;
                }
                for (int z = 0; z < Side; z++)
                {
                    int idx = z * Side + x;
                    float v = v0 + (v1 - v0) * (z / (float)Cells);
                    Vector3 dir = bottom + rise * v;
                    float t = height / -Mathf.Min(dir.y, limitY);
                    float lx = dir.x * t, lz = dir.z * t;
                    _verts[idx] = new Vector3(lx, 0f, lz);
                    _colors[idx] = hit ? shading.Shade(lx, lz, height) : shading.Hidden;
                    _uvs[idx] = new Vector2(u, v);
                }
            }
            MeshData.SetVertices(_verts, 0, _verts.Length, NuclearOceanRenderer.FastMeshUpdateFlags);
            MeshData.SetUVs(0, _uvs, 0, _uvs.Length, NuclearOceanRenderer.FastMeshUpdateFlags);
            MeshData.SetColors(_colors, 0, _colors.Length, NuclearOceanRenderer.FastMeshUpdateFlags);
            Renderer.enabled = true;
        }
    }
}