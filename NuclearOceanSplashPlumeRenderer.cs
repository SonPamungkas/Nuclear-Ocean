using System;
using UnityEngine;
using UnityEngine.Rendering;
namespace NuclearOcean
{
    internal sealed class NuclearOceanSplashPlumeRenderer : IDisposable
    {
        private const int MaxPlumes = 20;
        private sealed class PlumeSlot
        {
            public GameObject Root;
            public MeshFilter SpikeMf;
            public MeshRenderer SpikeMr;
            public Mesh SpikeMesh;
            public Vector2[] SpikeUVs;
            public Color32[] SpikeColors;
            public MeshFilter JetMf;
            public MeshRenderer JetMr;
            public Mesh JetMesh;
            public Color32[] JetColors;
            public MeshFilter CloudMf;
            public MeshRenderer CloudMr;
            public Mesh CloudMesh;
            public Color32[] CloudColors;
            public bool Active;
        }
        private readonly PlumeSlot[] _slots = new PlumeSlot[MaxPlumes];
        private Material _spike1Mat;
        private Material _spike2Mat;
        private Material _spike1OldMat;
        private Material _spike2OldMat;
        private Material _hdSplashMat;
        private Material _jetMat;
        private Material _splashCoreMat;
        private Material _cloudMat;
        private GameObject _underwaterGo;
        private MeshFilter _underwaterMf;
        private MeshRenderer _underwaterMr;
        private Mesh _underwaterMesh;
        private Material _underwaterCausticsMat;
        private bool _underwaterActive;
        internal NuclearOceanSplashPlumeRenderer(Transform parent)
        {
            _spike1Mat = CreateBillboardMat("SP_WaterSpike1Mat", NuclearOceanAssetLoader.WaterSpike1, 3010);
            _spike2Mat = CreateBillboardMat("SP_WaterSpike2Mat", NuclearOceanAssetLoader.WaterSpike2, 3010);
            _spike1OldMat = CreateBillboardMat("SP_WaterSpike1OldMat", NuclearOceanAssetLoader.WaterSpike1Old, 3010);
            _spike2OldMat = CreateBillboardMat("SP_WaterSpike2OldMat", NuclearOceanAssetLoader.WaterSpike2Old, 3010);
            _hdSplashMat = CreateBillboardMat("SP_HdSplash9x9Mat", NuclearOceanAssetLoader.HdSplash1_9x9, 3011);
            _jetMat = CreateBillboardMat("SP_ImpactJetWaterMat", NuclearOceanAssetLoader.ImpactJetWater, 3012);
            _splashCoreMat = CreateBillboardMat("SP_ImpactWaterSplashMat", NuclearOceanAssetLoader.ImpactWaterSplash, 3013);
            _cloudMat = CreateBillboardMat("SP_ImpactWaterCloudMat", NuclearOceanAssetLoader.ImpactWaterCloud, 3014);
            for (int i = 0; i < MaxPlumes; i++)
            {
                _slots[i] = CreatePlumeSlot(parent, i);
            }
        }
        private static Material CreateBillboardMat(string matName, Texture2D tex, int queue)
        {
            Shader sdr = Shader.Find("Universal Render Pipeline/Particles/Unlit")
                ?? Shader.Find("Universal Render Pipeline/Unlit")
                ?? Shader.Find("Sprites/Default");
            if (sdr == null) return null;
            Material mat = new Material(sdr)
            {
                name = matName,
                hideFlags = HideFlags.HideAndDontSave
            };
            if (mat.HasProperty("_Surface")) mat.SetFloat("_Surface", 1f);
            if (mat.HasProperty("_Blend")) mat.SetFloat("_Blend", 0f);
            if (mat.HasProperty("_SrcBlend")) mat.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
            if (mat.HasProperty("_DstBlend")) mat.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
            if (mat.HasProperty("_ZWrite")) mat.SetInt("_ZWrite", 0);
            if (mat.HasProperty("_Cull")) mat.SetInt("_Cull", (int)CullMode.Off);
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", Color.white);
            if (mat.HasProperty("_Color")) mat.SetColor("_Color", Color.white);
            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.DisableKeyword("_ALPHAPREMULTIPLY_ON");
            mat.renderQueue = queue;
            if ((object)tex != null)
            {
                if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", tex);
                else if (mat.HasProperty("_MainTex")) mat.SetTexture("_MainTex", tex);
            }
            return mat;
        }
        private PlumeSlot CreatePlumeSlot(Transform parent, int index)
        {
            GameObject root = new GameObject("SP_SplashPlume_" + index);
            root.layer = PhysicsLayers.Water;
            root.transform.SetParent(parent, worldPositionStays: false);
            PlumeSlot slot = new PlumeSlot { Root = root };
            CreateQuadChild(root.transform, "Spike", _hdSplashMat, out slot.SpikeMf, out slot.SpikeMr, out slot.SpikeMesh, out slot.SpikeUVs, out slot.SpikeColors);
            CreateQuadChild(root.transform, "Jet", _jetMat, out slot.JetMf, out slot.JetMr, out slot.JetMesh, out _, out slot.JetColors);
            CreateQuadChild(root.transform, "Cloud", _cloudMat, out slot.CloudMf, out slot.CloudMr, out slot.CloudMesh, out _, out slot.CloudColors);
            SetSlotActive(slot, false);
            return slot;
        }
        private static void CreateQuadChild(
            Transform parent, string name, Material mat,
            out MeshFilter mf, out MeshRenderer mr, out Mesh mesh,
            out Vector2[] uvs, out Color32[] colors)
        {
            GameObject go = new GameObject(name);
            go.layer = PhysicsLayers.Water;
            go.transform.SetParent(parent, worldPositionStays: false);
            mf = go.AddComponent<MeshFilter>();
            mr = go.AddComponent<MeshRenderer>();
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;
            if (mat != null) mr.sharedMaterial = mat;
            mesh = new Mesh { name = "SP_PlumeQuad_" + name };
            mesh.MarkDynamic();
            mesh.vertices = new[]
            {
                new Vector3(-0.5f, 0f, 0f),
                new Vector3( 0.5f, 0f, 0f),
                new Vector3( 0.5f, 1f, 0f),
                new Vector3(-0.5f, 1f, 0f)
            };
            uvs = new[]
            {
                new Vector2(0f, 0f),
                new Vector2(1f, 0f),
                new Vector2(1f, 1f),
                new Vector2(0f, 1f)
            };
            colors = new[]
            {
                new Color32(255, 255, 255, 255),
                new Color32(255, 255, 255, 255),
                new Color32(255, 255, 255, 255),
                new Color32(255, 255, 255, 255)
            };
            mesh.uv = uvs;
            mesh.colors32 = colors;
            mesh.triangles = new[] { 0, 2, 1, 0, 3, 2 };
            mesh.bounds = new Bounds(new Vector3(0f, 0.5f, 0f), new Vector3(4f, 4f, 4f));
            mf.sharedMesh = mesh;
        }
        private void CreateUnderwaterCausticsLayer(Transform parent)
        {
            _underwaterGo = new GameObject("SP_UnderwaterCaustics");
            _underwaterGo.layer = PhysicsLayers.Water;
            _underwaterGo.transform.SetParent(parent, worldPositionStays: false);
            _underwaterMf = _underwaterGo.AddComponent<MeshFilter>();
            _underwaterMr = _underwaterGo.AddComponent<MeshRenderer>();
            _underwaterMr.shadowCastingMode = ShadowCastingMode.Off;
            _underwaterMr.receiveShadows = false;
            Texture2D causticTex = NuclearOceanAssetLoader.Caustics ?? NuclearOceanAssetLoader.CausticFrame001 ?? NuclearOceanAssetLoader.CameraRippleTexture;
            _underwaterCausticsMat = CreateBillboardMat("SP_UnderwaterCausticsMat", causticTex, 2997);
            if (_underwaterCausticsMat != null)
            {
                if (_underwaterCausticsMat.HasProperty("_BaseColor"))
                    _underwaterCausticsMat.SetColor("_BaseColor", new Color(0.28f, 0.68f, 0.85f, 0.42f));
                else if (_underwaterCausticsMat.HasProperty("_Color"))
                    _underwaterCausticsMat.SetColor("_Color", new Color(0.28f, 0.68f, 0.85f, 0.42f));
                _underwaterMr.sharedMaterial = _underwaterCausticsMat;
            }
            _underwaterMesh = new Mesh { name = "SP_UnderwaterCausticsQuad" };
            const float half = 450f;
            _underwaterMesh.vertices = new[]
            {
                new Vector3(-half, -0.05f, -half),
                new Vector3( half, -0.05f, -half),
                new Vector3( half, -0.05f,  half),
                new Vector3(-half, -0.05f,  half)
            };
            _underwaterMesh.uv = new[]
            {
                new Vector2(0f, 0f),
                new Vector2(18f, 0f),
                new Vector2(18f, 18f),
                new Vector2(0f, 18f)
            };
            _underwaterMesh.triangles = new[] { 0, 1, 2, 0, 2, 3 };
            _underwaterMesh.bounds = new Bounds(Vector3.zero, new Vector3(2000f, 100f, 2000f));
            _underwaterMf.sharedMesh = _underwaterMesh;
            _underwaterMr.enabled = false;
            _underwaterActive = false;
        }
        internal void Update(
            Camera cam,
            Vector3 originWorld,
            Vector3 datumOrigin,
            float seaY,
            Color envFoamColor,
            NuclearOceanOverlaySystem.ExplosionRing[] expStamps,
            int expCount,
            NuclearOceanOverlaySystem.SplashRing[] splashStamps,
            int splashCount,
            bool enabled)
        {
            if (!enabled || NuclearOceanPlugin.FoamIntensityValue <= 0.01f)
            {
                HideAll();
                return;
            }
            Vector3 camPos = cam.transform.position;
            float camAlt = camPos.y - seaY;
            byte fR = (byte)Mathf.Clamp(Mathf.RoundToInt(envFoamColor.r * 255f), 0, 255);
            byte fG = (byte)Mathf.Clamp(Mathf.RoundToInt(envFoamColor.g * 255f), 0, 255);
            byte fB = (byte)Mathf.Clamp(Mathf.RoundToInt(envFoamColor.b * 255f), 0, 255);
            float foamMaster = NuclearOceanPlugin.FoamIntensityNorm;
            int used = 0;
            for (int i = 0; i < expCount && used < MaxPlumes; i++)
            {
                ref NuclearOceanOverlaySystem.ExplosionRing er = ref expStamps[i];
                if (er.NormAge >= 0.85f || er.PeakHeight < 0.25f) continue;
                float life = Mathf.Clamp01(er.NormAge / 0.85f);
                float colH = Mathf.Clamp(er.MaxRadius * 0.42f + er.PeakHeight * 12f, 14f, 185f);
                float colW = colH * 0.52f;
                int variant = Mathf.Abs(Mathf.RoundToInt(er.GlobalX * 7f + er.GlobalZ * 13f)) % 5;
                StampPlume(
                    _slots[used++],
                    er.GlobalX, er.GlobalZ,
                    camPos, originWorld, datumOrigin,
                    colW, colH, life,
                    Mathf.Clamp01(er.PeakFoam * foamMaster),
                    variant, isExplosion: true,
                    fR, fG, fB);
            }
            for (int i = 0; i < splashCount && used < MaxPlumes; i++)
            {
                ref NuclearOceanOverlaySystem.SplashRing sp = ref splashStamps[i];
                if (sp.NormAge >= 0.82f || sp.MaxRadius < 2f) continue;
                float life = Mathf.Clamp01(sp.NormAge / 0.82f);
                float colH = Mathf.Clamp(sp.MaxRadius * 0.55f + sp.PeakHeight * 14f, 6f, 62f);
                float colW = colH * 0.48f;
                int variant = Mathf.Abs(Mathf.RoundToInt(sp.GlobalX * 11f + sp.GlobalZ * 5f)) % 5;
                StampPlume(
                    _slots[used++],
                    sp.GlobalX, sp.GlobalZ,
                    camPos, originWorld, datumOrigin,
                    colW, colH, life,
                    Mathf.Clamp01(sp.PeakFoam * foamMaster),
                    variant, isExplosion: false,
                    fR, fG, fB);
            }
            for (int i = used; i < MaxPlumes; i++)
            {
                if (_slots[i].Active) SetSlotActive(_slots[i], false);
            }
        }
        private void UpdateUnderwaterCaustics(Vector3 camPos, Vector3 originWorld, float camAlt)
        {
            bool submerged = camAlt < 0.10f && (object)_underwaterMr != null;
            if (_underwaterActive != submerged)
            {
                _underwaterActive = submerged;
                if ((object)_underwaterMr != null) _underwaterMr.enabled = submerged;
            }
            if (submerged && (object)_underwaterCausticsMat != null)
            {
                _underwaterGo.transform.localPosition = new Vector3(camPos.x - originWorld.x, 0f, camPos.z - originWorld.z);
                float t = WaveField.SimTime;
                Vector2 off = new Vector2(t * 0.14f, t * 0.11f);
                if (_underwaterCausticsMat.HasProperty("_BaseMap")) _underwaterCausticsMat.SetTextureOffset("_BaseMap", off);
                else if (_underwaterCausticsMat.HasProperty("_MainTex")) _underwaterCausticsMat.SetTextureOffset("_MainTex", off);
            }
        }
        private void StampPlume(
            PlumeSlot slot,
            float gx, float gz,
            Vector3 camPos, Vector3 originWorld, Vector3 datumOrigin,
            float width, float height, float life01, float strength,
            int variant, bool isExplosion,
            byte fR, byte fG, byte fB)
        {
            float wx = gx + datumOrigin.x;
            float wz = gz + datumOrigin.z;
            float waveH = WaveField.SampleHeight(gx, gz);
            float toCamX = camPos.x - wx;
            float toCamZ = camPos.z - wz;
            float yaw = Mathf.Atan2(toCamX, toCamZ) * Mathf.Rad2Deg;
            Transform rt = slot.Root.transform;
            rt.localPosition = new Vector3(wx - originWorld.x, waveH - 0.35f, wz - originWorld.z);
            rt.localRotation = Quaternion.Euler(0f, yaw, 0f);
            Material spikeMat;
            int cols, rows;
            switch (variant)
            {
                case 0: spikeMat = _hdSplashMat ?? _spike1Mat; cols = 9; rows = 9; break;
                case 1: spikeMat = _spike1Mat ?? _hdSplashMat; cols = 8; rows = 8; break;
                case 2: spikeMat = _spike2Mat ?? _spike1Mat; cols = 16; rows = 8; break;
                case 3: spikeMat = _spike1OldMat ?? _spike1Mat; cols = 8; rows = 8; break;
                default: spikeMat = _spike2OldMat ?? _spike2Mat ?? _spike1Mat; cols = 16; rows = 8; break;
            }
            if (spikeMat != null && !ReferenceEquals(slot.SpikeMr.sharedMaterial, spikeMat))
            {
                slot.SpikeMr.sharedMaterial = spikeMat;
            }
            int totalFrames = cols * rows;
            int frame = Mathf.Clamp(Mathf.FloorToInt(life01 * (totalFrames - 1)), 0, totalFrames - 1);
            int col = frame % cols;
            int row = frame / cols;
            float u0 = (float)col / cols;
            float u1 = (float)(col + 1) / cols;
            float v1 = 1f - (float)row / rows;
            float v0 = 1f - (float)(row + 1) / rows;
            slot.SpikeUVs[0] = new Vector2(u0, v0);
            slot.SpikeUVs[1] = new Vector2(u1, v0);
            slot.SpikeUVs[2] = new Vector2(u1, v1);
            slot.SpikeUVs[3] = new Vector2(u0, v1);
            slot.SpikeMesh.uv = slot.SpikeUVs;
            float rise = Mathf.Sin(Mathf.Clamp01(life01 * 1.45f) * Mathf.PI * 0.5f);
            float fade = Mathf.Clamp01((1f - life01) * 2.2f) * strength;
            slot.SpikeMf.transform.localScale = new Vector3(width * (0.75f + 0.45f * life01), height * (0.35f + 0.65f * rise), 1f);
            SetQuadAlpha(slot.SpikeMesh, slot.SpikeColors, fR, fG, fB, Mathf.Clamp01(fade * 0.92f));
            Material jetMat = isExplosion ? (_jetMat ?? _splashCoreMat) : (_splashCoreMat ?? _jetMat);
            if (jetMat != null && !ReferenceEquals(slot.JetMr.sharedMaterial, jetMat))
            {
                slot.JetMr.sharedMaterial = jetMat;
            }
            float jetLife = Mathf.Clamp01(life01 / 0.55f);
            float jetAlpha = (1f - jetLife) * Mathf.Sin(Mathf.Clamp01(jetLife * 4f) * Mathf.PI * 0.5f) * strength * 0.85f;
            slot.JetMf.transform.localScale = new Vector3(width * (0.42f + 0.35f * jetLife), height * (0.45f + 0.50f * Mathf.Sin(jetLife * Mathf.PI)), 1f);
            SetQuadAlpha(slot.JetMesh, slot.JetColors, fR, fG, fB, Mathf.Clamp01(jetAlpha));
            float cloudAlpha = Mathf.Sin(Mathf.Clamp01(life01) * Mathf.PI) * (1f - life01 * 0.45f) * strength * 0.55f;
            slot.CloudMf.transform.localScale = new Vector3(width * (0.95f + 1.15f * life01), height * (0.28f + 0.34f * life01), 1f);
            SetQuadAlpha(slot.CloudMesh, slot.CloudColors, fR, fG, fB, Mathf.Clamp01(cloudAlpha));
            if (!slot.Active) SetSlotActive(slot, true);
        }
        private static void SetQuadAlpha(Mesh mesh, Color32[] cols, byte r, byte g, byte b, float alpha)
        {
            byte a = (byte)Mathf.Clamp(Mathf.RoundToInt(alpha * 255f), 0, 255);
            Color32 c = new Color32(r, g, b, a);
            cols[0] = c; cols[1] = c; cols[2] = c; cols[3] = c;
            mesh.colors32 = cols;
        }
        internal void HideAll()
        {
            for (int i = 0; i < MaxPlumes; i++)
            {
                if (_slots[i] != null && _slots[i].Active) SetSlotActive(_slots[i], false);
            }
            if (_underwaterActive)
            {
                _underwaterActive = false;
                if ((object)_underwaterMr != null) _underwaterMr.enabled = false;
            }
        }
        private static void SetSlotActive(PlumeSlot slot, bool active)
        {
            slot.Active = active;
            if ((object)slot.SpikeMr != null) slot.SpikeMr.enabled = active;
            if ((object)slot.JetMr != null) slot.JetMr.enabled = active;
            if ((object)slot.CloudMr != null) slot.CloudMr.enabled = active;
        }
        public void Dispose()
        {
            for (int i = 0; i < MaxPlumes; i++)
            {
                PlumeSlot s = _slots[i];
                if (s == null) continue;
                if ((object)s.SpikeMesh != null) UnityEngine.Object.Destroy(s.SpikeMesh);
                if ((object)s.JetMesh != null) UnityEngine.Object.Destroy(s.JetMesh);
                if ((object)s.CloudMesh != null) UnityEngine.Object.Destroy(s.CloudMesh);
                if ((object)s.Root != null) UnityEngine.Object.Destroy(s.Root);
                _slots[i] = null;
            }
            if ((object)_underwaterMesh != null) UnityEngine.Object.Destroy(_underwaterMesh);
            if ((object)_underwaterGo != null) UnityEngine.Object.Destroy(_underwaterGo);
            DestroyMat(ref _spike1Mat);
            DestroyMat(ref _spike2Mat);
            DestroyMat(ref _spike1OldMat);
            DestroyMat(ref _spike2OldMat);
            DestroyMat(ref _hdSplashMat);
            DestroyMat(ref _jetMat);
            DestroyMat(ref _splashCoreMat);
            DestroyMat(ref _cloudMat);
            DestroyMat(ref _underwaterCausticsMat);
        }
        private static void DestroyMat(ref Material m)
        {
            if ((object)m != null)
            {
                UnityEngine.Object.Destroy(m);
                m = null;
            }
        }
    }
}