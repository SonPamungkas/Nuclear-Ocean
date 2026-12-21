using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Rendering;
using NuclearOcean.NuclearOceanFoam;

namespace NuclearOcean
{
    
    
    
    
    
    
    
    
    
    
    
    
    [DefaultExecutionOrder(32000)]
    internal sealed class NuclearOceanRenderer : MonoBehaviour
    {
        private const int MaxShipStamps = 12;
        private const int MaxWakeStamps = 512;
        private const int MaxDownwashStamps = 16;
        private const int MaxRingStamps = 24;
        private const int MaxOverlayRTWidth = 1280;
        private const int MaxOverlayRTHeight = 720;
        private const int MaxOverlayBatchQuads = 540;
        private const int OverlayModGridRes = 16;
        private const int GridParallelStripRows = 16;

        private static readonly int PropBaseMap = Shader.PropertyToID("_BaseMap");
        private static readonly int PropMainTex = Shader.PropertyToID("_MainTex");
        private static readonly int PropBaseColor = Shader.PropertyToID("_BaseColor");
        private static readonly int PropColor = Shader.PropertyToID("_Color");
        private static readonly int PropSmoothness = Shader.PropertyToID("_Smoothness");
        private static readonly int PropMetallic = Shader.PropertyToID("_Metallic");

        
        private static readonly HarmonyLib.AccessTools.FieldRef<Dam, Renderer> DamFloodRendererRef =
            HarmonyLib.AccessTools.FieldRefAccess<Dam, Renderer>("floodRenderer");

        internal const MeshUpdateFlags FastMeshUpdateFlags =
            MeshUpdateFlags.DontValidateIndices
            | MeshUpdateFlags.DontResetBoneBounds
            | MeshUpdateFlags.DontNotifyMeshUsers
            | MeshUpdateFlags.DontRecalculateBounds;

        private struct GridFrameParams
        {
            public Matrix4x4 MainVP;
            public Matrix4x4 ReflVP;
            public Vector3 CamPos;
            public Vector3 OriginWorld;
            public Vector3 DatumOrigin;
            public Color EnvFoamColor;
            public float SeaY;
            public float CamAlt;
            public float NormalStrength;
            public float FoamMaster;
            public float ReflMaster;
            public float ReflDistort;
            public float FresnelPower;
            public float MinFresnel;
            public float InvGrid1;
            public float InvGrid2;
            public float InvFoamTile;
            public float BubbleScrollU;
            public float BubbleScrollV;
            public float WindDirX;
            public float WindDirZ;
            public float SeaState;
            public float SimTime;
            public float RoughRelax;
            public float HighQualityRadius;
            public bool FogEnabled;
            public FogMode FogMode;
            public float FogDensity;
            public float FogStart;
            public float FogInvSpan;
            public bool WantWaves;
            public bool ShowFoam;
            public bool HasRefl;
            public bool HasOverlayFoam;
            public bool FastFresnelSq;
            public byte ReflR, ReflG, ReflB;
            public byte FoamR, FoamG, FoamB;
            public float ShipsMinGX, ShipsMaxGX, ShipsMinGZ, ShipsMaxGZ;
            public float TracksMinGX, TracksMaxGX, TracksMinGZ, TracksMaxGZ;
            public bool HasAnyShip;
            public bool HasAnyTrack;
        }

        private GridFrameParams _gridParams;
        private Action<int> _gridStripAction;

        
        private const float RotCos37 = 0.7986355f;
        private const float RotSin37 = 0.6018150f;

        private static readonly Dictionary<Transform, NuclearOceanRenderer> Instances = new Dictionary<Transform, NuclearOceanRenderer>();

        private Transform _waterPlane;
        private GameObject _levelOcean;
        private Material _vanillaWaterMat;
        private Camera _mainCamera;
        private bool _wantWaves;
        private bool _wantRefl;
        private bool _hasReflFrame;
        private bool _isInsideRender;
        private readonly List<MeshRenderer> _suppressedRenderers = new List<MeshRenderer>(16);

        
        private Texture2D _chopNormalTex;
        private Texture2D _capillaryNormalTex;
        private readonly List<Renderer> _inlandFloodRenderers = new List<Renderer>(4);
        private InlandWaterSurface _inlandWater;
        private OceanVisSurface _oceanVisSurface;
        private float _lastOceanSmoothness = -1f;
        private float _lastOceanMetallic = -1f;
        private Color _lastOceanBaseColor = new Color(-1f, -1f, -1f, -1f);
        private int _lastOceanEnvOff = -1;
        private readonly CetoProjection _cetoProjection = new CetoProjection();

        
        private MeshFilter _oceanMeshFilter;
        private MeshRenderer _oceanMeshRenderer;
        private Mesh _oceanMesh;
        private Material _oceanMat;

        
        private GameObject _reflGo;
        private MeshFilter _reflMeshFilter;
        private MeshRenderer _reflMeshRenderer;
        private Mesh _reflMesh;
        private Material _reflMat;
        private bool _reflUsesBaseMap;
        private NuclearOceanPlanarReflection _planarReflection;

        
        
        private GameObject _foamGo;
        private MeshFilter _foamMeshFilter;
        private MeshRenderer _foamMeshRenderer;
        private Mesh _foamMesh;
        private Material _foamMat;
        private bool _foamUsesBaseMap;

        
        
        
        
        
        private GameObject _overlayFoamGo;
        private MeshFilter _overlayFoamMeshFilter;
        private MeshRenderer _overlayFoamMeshRenderer;
        private Mesh _overlayFoamMesh;
        private Material _overlayFoamMat;
        private bool _overlayFoamUsesBaseMap;
        private RenderTexture _overlayFoamHDR;
        private RenderTexture _overlayFoamRT;
        private CommandBuffer _overlayCmd;
        private Material _overlayMaskAddMat;
        private bool _overlayMaskAddUsesBaseMap;
        private Material _overlayMultiplyMat;
        private bool _overlayMultiplyUsesBaseMap;
        private Material _overlayBowMat;
        private bool _overlayBowUsesBaseMap;
        private Mesh _overlayBatchMesh;
        private Vector3[] _ovVerts;
        private Vector2[] _ovUVs;
        private Color32[] _ovColors;
        private Mesh _overlayModMesh;
        private Vector3[] _ovModVerts;
        private Vector2[] _ovModUVs;
        private Matrix4x4 _ovViewMatrix;
        private Matrix4x4 _ovGpuProjMatrix;
        private NuclearOceanSplashPlumeRenderer _splashPlumes;
        private float _lastFoamTranslatorTime = -1f;

        private int _builtQuality = -1;
        private int _builtScreenW = -1;
        private int _builtScreenH = -1;
        private int _gridCols;
        private int _gridRows;
        private float[] _axisU;
        private float[] _axisBorderSignX;
        private float[] _axisBorderSqX;
        private float[] _axisV;
        private float[] _axisBorderSignY;
        private float[] _axisBorderSqY;
        private bool _oceanActive;
        private bool _reflActive;
        private bool _foamActive;
        private bool _overlayFoamActive;
        private bool _vanillaHidden;
        private bool _needsRescanVanilla = true;
        private float _followupRescanTime = -1f;

        
        private Vector3[] _verts;
        private Vector3[] _normals;
        private Vector2[] _oceanUVs;
        private Color32[] _oceanColors;
        private Vector2[] _reflUVs;
        private Color32[] _reflColors;
        private Vector2[] _foamUVs;
        private Color32[] _foamColors;
        private Vector2[] _overlayFoamUVs;
        private Color32[] _overlayFoamColors;

        private readonly ShipHullState.ShipWaveStamp[] _shipStamps = new ShipHullState.ShipWaveStamp[MaxShipStamps];
        private readonly NuclearOceanOverlaySystem.WakeTrailNode[] _wakeStamps = new NuclearOceanOverlaySystem.WakeTrailNode[MaxWakeStamps];
        private readonly NuclearOceanOverlaySystem.DownwashStamp[] _dwStamps = new NuclearOceanOverlaySystem.DownwashStamp[MaxDownwashStamps];
        private readonly NuclearOceanOverlaySystem.ExplosionRing[] _expStamps = new NuclearOceanOverlaySystem.ExplosionRing[MaxRingStamps];
        private readonly NuclearOceanOverlaySystem.SplashRing[] _splashStamps = new NuclearOceanOverlaySystem.SplashRing[MaxRingStamps];
        private int _shipStampCount;

        internal static void NotifyMapLoaded()
        {
            ShallowDepthField.NotifyMapLoaded();
            foreach (NuclearOceanRenderer inst in Instances.Values)
            {
                if ((object)inst != null && (UnityEngine.Object)inst != null)
                {
                    inst._needsRescanVanilla = true;
                    
                    inst._followupRescanTime = Time.time + 1.5f;
                }
            }
        }

        internal static void NotifyDamFloodStarted()
        {
            foreach (NuclearOceanRenderer inst in Instances.Values)
            {
                if ((object)inst != null && (UnityEngine.Object)inst != null)
                {
                    inst._needsRescanVanilla = true;
                    inst._followupRescanTime = Time.time + 0.5f;
                }
            }
        }

        internal static void DestroyAll()
        {
            foreach (NuclearOceanRenderer inst in Instances.Values)
            {
                if ((object)inst != null && (UnityEngine.Object)inst != null)
                {
                    Destroy(inst.gameObject);
                }
            }
            Instances.Clear();
        }

        internal static void OnUpdateWaterPlane(Transform waterPlane, GameObject levelOcean, Material waterMaterial, Camera mainCamera)
        {
            if ((object)waterPlane == null || (UnityEngine.Object)waterPlane == null)
            {
                return;
            }

            bool modEnabled = NuclearOceanPlugin.IsEnabled;
            bool wantWaves = modEnabled && NuclearOceanPlugin.IsVisualWavesEnabled;
            bool wantRefl = modEnabled && NuclearOceanPlugin.IsReflectionsEnabled;

            if (!Instances.TryGetValue(waterPlane, out NuclearOceanRenderer renderer) ||
                (object)renderer == null || (UnityEngine.Object)renderer == null)
            {
                if (!wantWaves && !wantRefl)
                {
                    return;
                }

                
                
                GameObject go = new GameObject("NuclearOceanOceanRoot");
                go.layer = PhysicsLayers.Water;
                go.transform.SetParent(waterPlane, worldPositionStays: false);

                renderer = go.AddComponent<NuclearOceanRenderer>();
                renderer.Initialize(waterPlane, levelOcean, waterMaterial);
                Instances[waterPlane] = renderer;
            }

            renderer.Tick(levelOcean, waterMaterial, mainCamera, wantWaves, wantRefl);
        }

        private void Initialize(Transform waterPlane, GameObject levelOcean, Material waterMaterial)
        {
            NuclearOceanAssetLoader.Initialize();

            _waterPlane = waterPlane;
            _levelOcean = levelOcean;
            _vanillaWaterMat = waterMaterial;
            _needsRescanVanilla = true;

            int fftSize = WaveField.FftGridSize;
            _chopNormalTex = new Texture2D(fftSize, fftSize, TextureFormat.RGBA32, mipChain: true, linear: true)
            {
                name = "SP_FftChopNormal",
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Trilinear,
                anisoLevel = 8,
                hideFlags = HideFlags.HideAndDontSave
            };
            _capillaryNormalTex = new Texture2D(fftSize, fftSize, TextureFormat.RGBA32, mipChain: true, linear: true)
            {
                name = "SP_FftCapillaryNormal",
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Trilinear,
                anisoLevel = 8,
                hideFlags = HideFlags.HideAndDontSave
            };

            
            _oceanMeshFilter = gameObject.AddComponent<MeshFilter>();
            _oceanMeshRenderer = gameObject.AddComponent<MeshRenderer>();
            _oceanMeshRenderer.shadowCastingMode = ShadowCastingMode.Off;
            _oceanMeshRenderer.receiveShadows = true;
            _oceanMat = CreateOceanLitMaterial();
            _oceanMeshRenderer.sharedMaterial = _oceanMat != null ? _oceanMat : waterMaterial;

            
            _reflGo = CreateChildLayer("NuclearOceanPlanarReflection", out _reflMeshFilter, out _reflMeshRenderer);
            _reflMat = CreateTransparentUnlitMaterial("SP_PlanarReflectionMat", 2015, out _reflUsesBaseMap);
            if (_reflMat != null) _reflMeshRenderer.sharedMaterial = _reflMat;
            _planarReflection = new NuclearOceanPlanarReflection();

            
            _foamGo = CreateChildLayer("NuclearOceanWaterFoam", out _foamMeshFilter, out _foamMeshRenderer);
            _foamMat = CreateTransparentUnlitMaterial("SP_WaterFoamTileMat", 2020, out _foamUsesBaseMap);
            if (_foamMat != null)
            {
                Texture2D tex = NuclearOceanAssetLoader.SeamlessWaterFoamTile ?? NuclearOceanAssetLoader.WaterFoam;
                SetMatTexture(_foamMat, _foamUsesBaseMap, tex);
                _foamMeshRenderer.sharedMaterial = _foamMat;
            }

            _inlandWater = new InlandWaterSurface();
            _oceanVisSurface = new OceanVisSurface();

            
            _overlayFoamGo = CreateChildLayer("NuclearOceanOverlayFoam", out _overlayFoamMeshFilter, out _overlayFoamMeshRenderer);
            _overlayFoamMat = CreatePremultipliedUnlitMaterial("SP_CetoOverlayFoamMat", 2025, out _overlayFoamUsesBaseMap);
            if (_overlayFoamMat != null)
            {
                _overlayFoamMeshRenderer.sharedMaterial = _overlayFoamMat;
            }

            InitializeOverlayPipeline();

            _splashPlumes = new NuclearOceanSplashPlumeRenderer(transform);

            SyncLocalTransform();
            BuildProjectedGridMeshes(NuclearOceanPlugin.OceanDetailValue, Mathf.Max(Screen.width, 1280), Mathf.Max(Screen.height, 720));
            SetLayerActive(false, false, false, false);

            
            
            RenderPipelineManager.beginCameraRendering += OnBeginCameraRendering;
        }

        private GameObject CreateChildLayer(string childName, out MeshFilter mf, out MeshRenderer mr)
        {
            GameObject child = new GameObject(childName);
            child.layer = PhysicsLayers.Water;
            child.transform.SetParent(transform, worldPositionStays: false);
            child.transform.localPosition = Vector3.zero;
            child.transform.localRotation = Quaternion.identity;
            child.transform.localScale = Vector3.one;
            mf = child.AddComponent<MeshFilter>();
            mr = child.AddComponent<MeshRenderer>();
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;
            return child;
        }

        private static Material CreatePremultipliedUnlitMaterial(string matName, int renderQueue, out bool usesBaseMap)
        {
            
            
            Material mat = CreateTransparentUnlitMaterial(matName, renderQueue, out usesBaseMap);
            if (mat != null)
            {
                if (mat.HasProperty("_SrcBlend")) mat.SetInt("_SrcBlend", (int)BlendMode.One);
                if (mat.HasProperty("_DstBlend")) mat.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
                if (mat.HasProperty("_SrcBlendAlpha")) mat.SetInt("_SrcBlendAlpha", (int)BlendMode.One);
                if (mat.HasProperty("_DstBlendAlpha")) mat.SetInt("_DstBlendAlpha", (int)BlendMode.OneMinusSrcAlpha);
                mat.DisableKeyword("_ALPHAPREMULTIPLY_ON");
            }
            return mat;
        }

        private void InitializeOverlayPipeline()
        {
            _overlayCmd = new CommandBuffer { name = "SP_OverlayFoamMap" };

            
            _overlayMaskAddMat = CreateOverlayPassMaterial(
                "SP_OverlayMaskAddMat",
                BlendMode.SrcAlpha, BlendMode.One,
                BlendMode.One, BlendMode.One,
                out _overlayMaskAddUsesBaseMap);

            
            _overlayMultiplyMat = CreateOverlayPassMaterial(
                "SP_OverlayMultiplyMat",
                BlendMode.DstColor, BlendMode.Zero,
                BlendMode.DstAlpha, BlendMode.Zero,
                out _overlayMultiplyUsesBaseMap);
            if (_overlayMultiplyMat != null && (object)NuclearOceanAssetLoader.WakeLacyModulator != null)
            {
                SetMatTexture(_overlayMultiplyMat, _overlayMultiplyUsesBaseMap, NuclearOceanAssetLoader.WakeLacyModulator);
            }

            
            _overlayBowMat = CreateOverlayPassMaterial(
                "SP_OverlayBowMat",
                BlendMode.SrcAlpha, BlendMode.OneMinusSrcAlpha,
                BlendMode.One, BlendMode.OneMinusSrcAlpha,
                out _overlayBowUsesBaseMap);

            
            int maxVerts = MaxOverlayBatchQuads * 4;
            int maxIndices = MaxOverlayBatchQuads * 6;
            _ovVerts = new Vector3[maxVerts];
            _ovUVs = new Vector2[maxVerts];
            _ovColors = new Color32[maxVerts];
            int[] ovTris = new int[maxIndices];
            for (int q = 0; q < MaxOverlayBatchQuads; q++)
            {
                int v = q * 4;
                int t = q * 6;
                ovTris[t] = v;
                ovTris[t + 1] = v + 1;
                ovTris[t + 2] = v + 2;
                ovTris[t + 3] = v;
                ovTris[t + 4] = v + 2;
                ovTris[t + 5] = v + 3;
            }
            _overlayBatchMesh = new Mesh
            {
                name = "SP_OverlayBatchMesh",
                hideFlags = HideFlags.HideAndDontSave
            };
            _overlayBatchMesh.MarkDynamic();
            _overlayBatchMesh.SetVertices(_ovVerts);
            _overlayBatchMesh.SetUVs(0, _ovUVs);
            _overlayBatchMesh.SetColors(_ovColors);
            _overlayBatchMesh.SetTriangles(ovTris, 0, calculateBounds: false);
            _overlayBatchMesh.bounds = new Bounds(Vector3.zero, new Vector3(200000f, 10000f, 200000f));

            
            int modVertCount = (OverlayModGridRes + 1) * (OverlayModGridRes + 1);
            _ovModVerts = new Vector3[modVertCount];
            _ovModUVs = new Vector2[modVertCount];
            Color32[] modColors = new Color32[modVertCount];
            for (int i = 0; i < modVertCount; i++) modColors[i] = new Color32(255, 255, 255, 255);
            int[] modTris = BuildGridTriangles(OverlayModGridRes, OverlayModGridRes);
            _overlayModMesh = new Mesh
            {
                name = "SP_OverlayModPlaneMesh",
                hideFlags = HideFlags.HideAndDontSave
            };
            _overlayModMesh.MarkDynamic();
            _overlayModMesh.SetVertices(_ovModVerts);
            _overlayModMesh.SetUVs(0, _ovModUVs);
            _overlayModMesh.SetColors(modColors);
            _overlayModMesh.SetTriangles(modTris, 0, calculateBounds: false);
            _overlayModMesh.bounds = new Bounds(Vector3.zero, new Vector3(200000f, 10000f, 200000f));
        }

        private static Material CreateOverlayPassMaterial(
            string matName,
            BlendMode srcRgb, BlendMode dstRgb,
            BlendMode srcAlpha, BlendMode dstAlpha,
            out bool usesBaseMap)
        {
            Shader sdr = Shader.Find("Universal Render Pipeline/Particles/Unlit")
                ?? Shader.Find("Universal Render Pipeline/Unlit");
            usesBaseMap = false;
            if (sdr == null) return null;

            Material mat = new Material(sdr)
            {
                name = matName,
                hideFlags = HideFlags.HideAndDontSave
            };

            usesBaseMap = mat.HasProperty("_BaseMap");
            if (mat.HasProperty("_Surface")) mat.SetFloat("_Surface", 1f);
            if (mat.HasProperty("_Blend")) mat.SetFloat("_Blend", 0f);
            if (mat.HasProperty("_SrcBlend")) mat.SetInt("_SrcBlend", (int)srcRgb);
            if (mat.HasProperty("_DstBlend")) mat.SetInt("_DstBlend", (int)dstRgb);
            if (mat.HasProperty("_SrcBlendAlpha")) mat.SetInt("_SrcBlendAlpha", (int)srcAlpha);
            if (mat.HasProperty("_DstBlendAlpha")) mat.SetInt("_DstBlendAlpha", (int)dstAlpha);
            if (mat.HasProperty("_ZWrite")) mat.SetInt("_ZWrite", 0);
            if (mat.HasProperty("_ZTest")) mat.SetInt("_ZTest", (int)CompareFunction.Always);
            if (mat.HasProperty("_Cull")) mat.SetInt("_Cull", (int)CullMode.Off);
            if (mat.HasProperty("_ColorMode")) mat.SetFloat("_ColorMode", 0f);
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", Color.white);
            if (mat.HasProperty("_Color")) mat.SetColor("_Color", Color.white);

            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.DisableKeyword("_ALPHAPREMULTIPLY_ON");
            mat.DisableKeyword("_ALPHATEST_ON");
            return mat;
        }

        private Material CreateOceanLitMaterial()
        {
            Shader sdr = Shader.Find("Universal Render Pipeline/Particles/Lit")
                ?? Shader.Find("Universal Render Pipeline/Lit")
                ?? Shader.Find("Universal Render Pipeline/Simple Lit")
                ?? Shader.Find("Standard");
            if (sdr == null) return null;

            Material mat = new Material(sdr)
            {
                name = "SP_OceanSurfaceLitMat",
                hideFlags = HideFlags.HideAndDontSave
            };

            if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", NuclearOceanAssetLoader.DeepOceanAlbedo);
            else if (mat.HasProperty("_MainTex")) mat.SetTexture("_MainTex", NuclearOceanAssetLoader.DeepOceanAlbedo);

            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", new Color(0.92f, 0.98f, 1.0f, 1f));
            else if (mat.HasProperty("_Color")) mat.SetColor("_Color", new Color(0.92f, 0.98f, 1.0f, 1f));

            if (mat.HasProperty("_BumpMap"))
            {
                mat.SetTexture("_BumpMap", _chopNormalTex);
                mat.EnableKeyword("_NORMALMAP");
            }
            if (mat.HasProperty("_BumpScale")) mat.SetFloat("_BumpScale", 1.05f);

            if (mat.HasProperty("_DetailNormalMap"))
            {
                mat.SetTexture("_DetailNormalMap", _capillaryNormalTex);
                mat.SetTextureScale("_DetailNormalMap", new Vector2(6.94f, 6.94f));
                if (mat.HasProperty("_DetailAlbedoMap")) mat.SetTextureScale("_DetailAlbedoMap", new Vector2(6.94f, 6.94f));
                if (mat.HasProperty("_DetailNormalMapScale")) mat.SetFloat("_DetailNormalMapScale", 0.88f);
                mat.EnableKeyword("_DETAIL_MULX2");
            }

            if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", 0.84f);
            if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", 0.04f);
            if (mat.HasProperty("_Surface")) mat.SetFloat("_Surface", 1f);
            if (mat.HasProperty("_Blend")) mat.SetFloat("_Blend", 0f);
            if (mat.HasProperty("_SrcBlend")) mat.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
            if (mat.HasProperty("_DstBlend")) mat.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
            if (mat.HasProperty("_ZWrite")) mat.SetInt("_ZWrite", 1);
            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            
            mat.renderQueue = 2010;
            return mat;
        }

        internal static Material CreateTransparentUnlitMaterial(string matName, int renderQueue, out bool usesBaseMap)
        {
            Shader sdr = Shader.Find("Universal Render Pipeline/Particles/Unlit")
                ?? Shader.Find("Universal Render Pipeline/Unlit")
                ?? Shader.Find("Sprites/Default");
            usesBaseMap = false;
            if (sdr == null) return null;

            Material mat = new Material(sdr)
            {
                name = matName,
                hideFlags = HideFlags.HideAndDontSave
            };

            usesBaseMap = mat.HasProperty("_BaseMap");
            if (mat.HasProperty("_Surface")) mat.SetFloat("_Surface", 1f);
            if (mat.HasProperty("_Blend")) mat.SetFloat("_Blend", 0f);
            if (mat.HasProperty("_SrcBlend")) mat.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
            if (mat.HasProperty("_DstBlend")) mat.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
            if (mat.HasProperty("_ZWrite")) mat.SetInt("_ZWrite", 0);
            if (mat.HasProperty("_ZTest")) mat.SetInt("_ZTest", (int)CompareFunction.LessEqual);
            if (mat.HasProperty("_Cull")) mat.SetInt("_Cull", (int)CullMode.Back);
            if (mat.HasProperty("_ColorMode")) mat.SetFloat("_ColorMode", 0f);
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", Color.white);
            if (mat.HasProperty("_Color")) mat.SetColor("_Color", Color.white);

            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.DisableKeyword("_ALPHAPREMULTIPLY_ON");
            mat.renderQueue = renderQueue;
            return mat;
        }

        internal static void SetMatTexture(Material mat, bool usesBaseMap, Texture tex)
        {
            if (mat == null || tex == null) return;
            mat.SetTexture(usesBaseMap ? PropBaseMap : PropMainTex, tex);
        }

        
        
        
        
        
        
        
        
        internal static bool IsLakeMaterial(Material mat)
        {
            if ((object)mat == null || (UnityEngine.Object)mat == null) return false;
            string mn = mat.name;
            if (mn == "Water_lake" || mn.StartsWith("Water_lake ", StringComparison.Ordinal)) return true;
            Shader sdr = mat.shader;
            return (object)sdr != null && (UnityEngine.Object)sdr != null && sdr.name == "Shader Graphs/Lake";
        }

        private static bool IsFloodMaterial(Material mat)
        {
            if ((object)mat == null || (UnityEngine.Object)mat == null) return false;
            string mn = mat.name;
            if (mn == "FloodWater" || mn.StartsWith("FloodWater ", StringComparison.Ordinal)) return true;
            Shader sdr = mat.shader;
            return (object)sdr != null && (UnityEngine.Object)sdr != null && sdr.name == "Shader Graphs/FloodWater5";
        }

        private static bool IsWaterBlockOrDamHierarchy(Renderer r)
        {
            return (object)r.GetComponent<WaterBlock>() != null
                || (object)r.GetComponentInParent<WaterBlock>() != null
                || (object)r.GetComponentInParent<Dam>() != null;
        }

        private void RescanVanillaWaterRenderers()
        {
            _needsRescanVanilla = false;
            _suppressedRenderers.Clear();
            _inlandWater?.Clear();
            _inlandFloodRenderers.Clear();
            List<MeshRenderer> vanillaSurfRenderers = new List<MeshRenderer>(16);

            AddChildMeshRenderers(_waterPlane);
            if ((object)_levelOcean != null && (UnityEngine.Object)_levelOcean != null)
            {
                AddChildMeshRenderers(_levelOcean.transform);
            }

            float seaY = Datum.LocalSeaY;
            MeshRenderer[] allMeshRenderers = FindObjectsOfType<MeshRenderer>(includeInactive: true);
            for (int i = 0; i < allMeshRenderers.Length; i++)
            {
                MeshRenderer mr = allMeshRenderers[i];
                if ((object)mr == null || (UnityEngine.Object)mr == null) continue;
                if (mr.transform == transform || mr.transform.IsChildOf(transform)) continue;
                if (mr.gameObject.name.StartsWith("NuclearOceanInlandWrapper_", StringComparison.Ordinal)) continue;

                bool hasLakeMat = false;
                bool hasFloodMat = false;
                bool matchMat = false;
                bool isSurfMesh = false;
                bool isOceanMat = false;
                Material[] mats = mr.sharedMaterials;
                if (mats != null)
                {
                    for (int m = 0; m < mats.Length; m++)
                    {
                        Material mat = mats[m];
                        if ((object)mat == null || (UnityEngine.Object)mat == null) continue;

                        if (IsLakeMaterial(mat))
                        {
                            hasLakeMat = true;
                        }
                        if (IsFloodMaterial(mat))
                        {
                            hasFloodMat = true;
                        }
                        if ((object)_vanillaWaterMat != null && ReferenceEquals(mat, _vanillaWaterMat))
                        {
                            matchMat = true;
                            isOceanMat = true;
                        }

                        string mn = mat.name;
                        if (mn == "Surf" || mn.StartsWith("Surf ", StringComparison.Ordinal))
                        {
                            matchMat = true;
                            isSurfMesh = true;
                        }
                        else if (mn == "WaterMat" || mn == "OceanUnderlay" ||
                                 mn.StartsWith("WaterMat ", StringComparison.Ordinal) ||
                                 mn.StartsWith("OceanUnderlay ", StringComparison.Ordinal))
                        {
                            matchMat = true;
                            isOceanMat = true;
                        }

                        Shader sdr = mat.shader;
                        if ((object)sdr != null && (UnityEngine.Object)sdr != null)
                        {
                            string sn = sdr.name;
                            if (sn == "Shader Graphs/surf")
                            {
                                matchMat = true;
                                isSurfMesh = true;
                            }
                            else if (sn == "Shader Graphs/WaterSurface")
                            {
                                matchMat = true;
                                isOceanMat = true;
                            }
                        }
                    }
                }

                if (hasLakeMat)
                {
                    if (mr.bounds.size.sqrMagnitude > 0.01f && mr.bounds.max.y <= seaY + 3.5f)
                    {
                        if (!_suppressedRenderers.Contains(mr))
                        {
                            _suppressedRenderers.Add(mr);
                        }
                    }
                    else
                    {
                        _inlandWater?.RegisterFromRescan(mr, seaY, _oceanMat, _chopNormalTex, _capillaryNormalTex, _foamMat);
                    }
                    continue;
                }

                if (hasFloodMat)
                {
                    if (!_inlandFloodRenderers.Contains(mr))
                    {
                        _inlandFloodRenderers.Add(mr);
                    }
                    continue;
                }

                if (IsWaterBlockOrDamHierarchy(mr))
                {
                    continue;
                }

                
                if (isOceanMat && !isSurfMesh && mr.bounds.size.sqrMagnitude > 0.01f && Mathf.Abs(mr.bounds.center.y - seaY) >= 25f)
                {
                    matchMat = false;
                }

                string gn = mr.gameObject.name;
                bool matchGo = gn == "oceanPlane" || gn == "oceanUnderlay";

                if ((matchMat || matchGo) && !_suppressedRenderers.Contains(mr))
                {
                    _suppressedRenderers.Add(mr);
                }
                if (isSurfMesh && !vanillaSurfRenderers.Contains(mr))
                {
                    vanillaSurfRenderers.Add(mr);
                }
            }

            Dam[] dams = FindObjectsOfType<Dam>(includeInactive: true);
            for (int i = 0; i < dams.Length; i++)
            {
                Dam d = dams[i];
                if ((object)d == null || (UnityEngine.Object)d == null) continue;
                Renderer fr = DamFloodRendererRef(d);
                if ((object)fr != null && (UnityEngine.Object)fr != null)
                {
                    _suppressedRenderers.RemoveAll(mr => ReferenceEquals(mr, fr));
                    if (!_inlandFloodRenderers.Contains(fr))
                    {
                        _inlandFloodRenderers.Add(fr);
                    }
                }
            }

            WaterManager wm = SceneSingleton<WaterManager>.i;
            int blockCount = (object)wm != null && (UnityEngine.Object)wm != null ? WaterManager.GetWaterBlocks().waterBlocks.Length : 0;
            _inlandWater?.SetBlockCountFromRescan(blockCount);

            if (NuclearOceanPlugin.IsDebugLogging)
            {
                NuclearOceanPlugin.Log?.LogInfo(
                    $"[NuclearOceanRenderer] Suppressed {_suppressedRenderers.Count} vanilla Nuclear Option ocean & beach Surf MeshRenderers ({vanillaSurfRenderers.Count} Surf beaches); wrapped {_inlandWater?.EntryCount ?? 0} elevated inland water surfaces & preserved {_inlandFloodRenderers.Count} dam flood renderers.");
            }
        }

        private void AddChildMeshRenderers(Transform root)
        {
            if ((object)root == null || (UnityEngine.Object)root == null) return;
            MeshRenderer[] mrs = root.GetComponentsInChildren<MeshRenderer>(includeInactive: true);
            for (int i = 0; i < mrs.Length; i++)
            {
                MeshRenderer mr = mrs[i];
                if ((object)mr == null || (UnityEngine.Object)mr == null) continue;
                if (mr.transform == transform || mr.transform.IsChildOf(transform)) continue;
                if (!_suppressedRenderers.Contains(mr))
                {
                    _suppressedRenderers.Add(mr);
                }
            }
        }

        private void SetVanillaWaterHidden(bool hide)
        {
            if (OceanVisSurface.ShouldBeActive) hide = false;
            if (_followupRescanTime > 0f && Time.time >= _followupRescanTime)
            {
                _followupRescanTime = -1f;
                _needsRescanVanilla = true;
            }

            if (_vanillaHidden == hide && !_needsRescanVanilla)
            {
                
                if (hide)
                {
                    for (int i = 0; i < _suppressedRenderers.Count; i++)
                    {
                        MeshRenderer mr = _suppressedRenderers[i];
                        if ((object)mr != null && (UnityEngine.Object)mr != null && mr.enabled)
                        {
                            mr.enabled = false;
                        }
                    }
                }
                return;
            }

            if (_needsRescanVanilla)
            {
                RescanVanillaWaterRenderers();
            }

            _vanillaHidden = hide;
            for (int i = 0; i < _suppressedRenderers.Count; i++)
            {
                MeshRenderer mr = _suppressedRenderers[i];
                if ((object)mr != null && (UnityEngine.Object)mr != null)
                {
                    mr.enabled = !hide;
                }
            }
        }

        private void SetLayerActive(bool ocean, bool refl, bool foam, bool overlayFoam)
        {
            _oceanActive = ocean;
            _reflActive = refl;
            _foamActive = foam;
            _overlayFoamActive = overlayFoam;
            if ((object)_oceanMeshRenderer != null) _oceanMeshRenderer.enabled = ocean;
            if ((object)_reflMeshRenderer != null) _reflMeshRenderer.enabled = refl;
            if ((object)_foamMeshRenderer != null) _foamMeshRenderer.enabled = foam;
            if ((object)_overlayFoamMeshRenderer != null) _overlayFoamMeshRenderer.enabled = overlayFoam;
        }

        private void SyncLocalTransform()
        {
            
            Vector3 ps = _waterPlane.lossyScale;
            float ix = Mathf.Abs(ps.x) > 1e-5f ? 1f / ps.x : 1f;
            float iy = Mathf.Abs(ps.y) > 1e-5f ? 1f / ps.y : 1f;
            float iz = Mathf.Abs(ps.z) > 1e-5f ? 1f / ps.z : 1f;
            transform.localPosition = Vector3.zero;
            transform.localRotation = Quaternion.Inverse(_waterPlane.rotation);
            transform.localScale = new Vector3(ix, iy, iz);
        }

        
        
        
        
        private void BuildProjectedGridMeshes(int quality, int screenW, int screenH)
        {
            _builtQuality = quality;
            _builtScreenW = screenW;
            _builtScreenH = screenH;

            int effW = Mathf.Max(screenW, 65);
            int effH = Mathf.Max(screenH, 49);

            
            float resFrac = Mathf.Clamp(quality, 1, 4) * 0.25f;
            _gridCols = Mathf.Clamp(Mathf.RoundToInt(effW * resFrac), 65, effW);
            _gridRows = Mathf.Clamp(Mathf.RoundToInt(effH * resFrac), 49, effH);

            CetoProjection.BuildGridAxisSamples(_gridCols, out _axisU, out _axisBorderSignX, out _axisBorderSqX);
            CetoProjection.BuildGridAxisSamples(_gridRows, out _axisV, out _axisBorderSignY, out _axisBorderSqY);

            int vertCount = _gridCols * _gridRows;
            _verts = new Vector3[vertCount];
            _normals = new Vector3[vertCount];
            _oceanUVs = new Vector2[vertCount];
            _oceanColors = new Color32[vertCount];
            _reflUVs = new Vector2[vertCount];
            _reflColors = new Color32[vertCount];
            _foamUVs = new Vector2[vertCount];
            _foamColors = new Color32[vertCount];
            _overlayFoamUVs = new Vector2[vertCount];
            _overlayFoamColors = new Color32[vertCount];

            int[] tris = BuildGridTriangles(_gridCols - 1, _gridRows - 1);
            Bounds hugeBounds = new Bounds(Vector3.zero, new Vector3(200000f, 10000f, 200000f));

            _oceanMesh = RecreateDynamicMesh(_oceanMesh, "SP_OceanMesh", vertCount, tris, hugeBounds);
            _reflMesh = RecreateDynamicMesh(_reflMesh, "SP_ReflMesh", vertCount, tris, hugeBounds);
            _foamMesh = RecreateDynamicMesh(_foamMesh, "SP_FoamMesh", vertCount, tris, hugeBounds);
            _overlayFoamMesh = RecreateDynamicMesh(_overlayFoamMesh, "SP_OverlayFoamMesh", vertCount, tris, hugeBounds);

            _oceanMeshFilter.sharedMesh = _oceanMesh;
            _reflMeshFilter.sharedMesh = _reflMesh;
            _foamMeshFilter.sharedMesh = _foamMesh;
            _overlayFoamMeshFilter.sharedMesh = _overlayFoamMesh;
        }

        private static Mesh RecreateDynamicMesh(Mesh oldMesh, string name, int vertCount, int[] tris, Bounds bounds)
        {
            if ((object)oldMesh != null && (UnityEngine.Object)oldMesh != null) Destroy(oldMesh);
            Mesh m = new Mesh { name = name };
            if (vertCount > 65000) m.indexFormat = IndexFormat.UInt32;
            m.MarkDynamic();
            m.vertices = new Vector3[vertCount];
            m.triangles = tris;
            m.bounds = bounds;
            return m;
        }

        private static int[] BuildGridTriangles(int cellsX, int cellsZ)
        {
            int cols = cellsX + 1;
            int[] tris = new int[cellsX * cellsZ * 6];
            int t = 0;
            for (int z = 0; z < cellsZ; z++)
            {
                for (int x = 0; x < cellsX; x++)
                {
                    int i00 = z * cols + x;
                    int i10 = i00 + 1;
                    int i01 = i00 + cols;
                    int i11 = i01 + 1;

                    tris[t++] = i00;
                    tris[t++] = i01;
                    tris[t++] = i10;

                    tris[t++] = i10;
                    tris[t++] = i01;
                    tris[t++] = i11;
                }
            }
            return tris;
        }

        private void Tick(GameObject levelOcean, Material waterMaterial, Camera mainCamera, bool wantWaves, bool wantRefl)
        {
            if ((object)levelOcean != null) _levelOcean = levelOcean;
            if ((object)waterMaterial != null) _vanillaWaterMat = waterMaterial;
            if ((object)mainCamera != null && (UnityEngine.Object)mainCamera != null) _mainCamera = mainCamera;
            _wantWaves = wantWaves;
            _wantRefl = wantRefl;

            if (!wantWaves && !wantRefl)
            {
                _hasReflFrame = false;
                _inlandWater?.HideWrappersAndRestoreVanilla();
                _oceanVisSurface?.Hide();
                SetVanillaWaterHidden(false);
                SetLayerActive(false, false, false, false);
                _splashPlumes?.HideAll();
                NuclearOceanFoamTranslator.Reset();
                return;
            }

            if (OceanVisSurface.ShouldBeActive)
            {
                _hasReflFrame = false;
                SetVanillaWaterHidden(false);
                SetLayerActive(false, false, false, false);
                _splashPlumes?.HideAll();
                NuclearOceanFoamTranslator.Reset();
                return;
            }

            _oceanVisSurface?.Hide();
            SetVanillaWaterHidden(!OceanVisSurface.ShouldBeActive && NuclearOceanPlugin.IsSuppressVanillaOcean && wantWaves);
        }

        
        
        
        
        
        private void LateUpdate()
        {
            _hasReflFrame = false;
            Camera cam = ((object)_mainCamera != null && (UnityEngine.Object)_mainCamera != null) ? _mainCamera : Camera.main;
            if ((object)cam == null || (UnityEngine.Object)cam == null) return;

            float seaY = Datum.LocalSeaY;
            if (OceanVisSurface.ShouldBeActive)
            {
                _oceanVisSurface?.RenderReflections(cam, seaY);
                if (_wantWaves && _inlandWater != null)
                {
                    _inlandWater.RenderReflections(cam, seaY);
                }
                return;
            }

            if (!_wantRefl || _planarReflection == null || _reflMat == null) return;
            if (cam.transform.position.y > seaY + 0.2f)
            {
                _hasReflFrame = _planarReflection.Render(cam, seaY);
                if (_hasReflFrame)
                {
                    SetMatTexture(_reflMat, _reflUsesBaseMap, _planarReflection.ReflectionTexture);
                }
            }

            if (_wantWaves && _inlandWater != null)
            {
                _inlandWater.RenderReflections(cam, seaY);
            }
        }

        
        
        
        
        private void OnBeginCameraRendering(ScriptableRenderContext ctx, Camera cam)
        {
            if (_isInsideRender || (!_wantWaves && !_wantRefl)) return;
            if ((object)cam == null || (UnityEngine.Object)cam == null) return;
            if ((object)_waterPlane == null || (UnityEngine.Object)_waterPlane == null) return;

            bool isMain = ((object)_mainCamera != null && ReferenceEquals(cam, _mainCamera))
                || (cam.cameraType == CameraType.Game && cam.CompareTag("MainCamera"));
            if (!isMain) return;

            _isInsideRender = true;
            try
            {
                RenderForCamera(cam);
            }
            catch (Exception ex)
            {
                NuclearOceanPlugin.Log?.LogError($"[NuclearOceanRenderer.OnBeginCameraRendering] {ex}");
            }
            finally
            {
                _isInsideRender = false;
            }
        }

        private void RenderForCamera(Camera mainCamera)
        {
            bool wantWaves = _wantWaves;
            bool wantRefl = _wantRefl;

            int camW = Mathf.Max(mainCamera.pixelWidth, 640);
            int camH = Mathf.Max(mainCamera.pixelHeight, 360);
            int detail = NuclearOceanPlugin.OceanDetailValue;
            if (_builtQuality != detail ||
                _builtScreenW != camW || _builtScreenH != camH)
            {
                BuildProjectedGridMeshes(detail, camW, camH);
            }

            SyncLocalTransform();
            SetVanillaWaterHidden(!OceanVisSurface.ShouldBeActive && NuclearOceanPlugin.IsSuppressVanillaOcean && wantWaves);

            float seaY = Datum.LocalSeaY;
            Vector3 datumOrigin = Datum.originPosition;
            Vector3 camPos = mainCamera.transform.position;
            float shadowDistForShallow = Mathf.Clamp(PlayerSettings.graphics.ShadowDistance, 500f, 15000f);
            ShallowDepthField.EnsureSynced(camPos, datumOrigin, seaY, shadowDistForShallow);

            WaveField.EnsureUpdatedForVisualFrame();
            float camAlt = camPos.y - seaY;

            
            float sunElevDeg = ComputeSunElevationDeg();
            NuclearOceanAssetLoader.SampleOceanLighting(sunElevDeg, out Color envReflTint, out float envReflInt, out Color envFoamColor);

            
            
            float stormFactor = 0f;
            LevelInfo lvl = NetworkSceneSingleton<LevelInfo>.i;
            if ((object)lvl != null && (UnityEngine.Object)lvl != null)
            {
                stormFactor = Mathf.Clamp01((lvl.conditions - 0.50f) * 2.0f);
            }
            if (wantWaves && (object)_oceanMat != null)
            {
                float smoothness = Mathf.Clamp01(1f - NuclearOceanPlugin.SpecularRoughnessValue * 0.8f) * (1f - stormFactor * 0.78f);
                if (Mathf.Abs(smoothness - _lastOceanSmoothness) > 0.002f)
                {
                    _lastOceanSmoothness = smoothness;
                    _oceanMat.SetFloat(PropSmoothness, smoothness);
                }
                float metallic = Mathf.Clamp(NuclearOceanPlugin.SpecularIntensityValue * 0.4f, 0f, 0.4f) * (1f - stormFactor * 0.80f);
                if (Mathf.Abs(metallic - _lastOceanMetallic) > 0.002f)
                {
                    _lastOceanMetallic = metallic;
                    _oceanMat.SetFloat(PropMetallic, metallic);
                }
                Color baseCol = Color.Lerp(new Color(0.92f, 0.98f, 1.0f, 1f), RenderSettings.fogColor * 0.25f, stormFactor * 0.88f);
                baseCol.a = 1f;
                if (Mathf.Abs(baseCol.r - _lastOceanBaseColor.r) > 0.003f ||
                    Mathf.Abs(baseCol.g - _lastOceanBaseColor.g) > 0.003f ||
                    Mathf.Abs(baseCol.b - _lastOceanBaseColor.b) > 0.003f)
                {
                    _lastOceanBaseColor = baseCol;
                    _oceanMat.SetColor(_oceanMat.HasProperty(PropBaseColor) ? PropBaseColor : PropColor, baseCol);
                }
                int envOff = stormFactor > 0.30f ? 1 : 0;
                if (envOff != _lastOceanEnvOff)
                {
                    _lastOceanEnvOff = envOff;
                    if (envOff == 1) _oceanMat.EnableKeyword("_ENVIRONMENTREFLECTIONS_OFF");
                    else _oceanMat.DisableKeyword("_ENVIRONMENTREFLECTIONS_OFF");
                }
            }

            if (OceanVisSurface.ShouldBeActive)
            {
                _oceanVisSurface?.UpdateAndPrepare(mainCamera, camPos, envReflTint, envReflInt, stormFactor);
                if (wantWaves && _inlandWater != null)
                {
                    float inlandFoamMaster = NuclearOceanPlugin.FoamIntensityValue > 0.01f ? NuclearOceanPlugin.FoamIntensityNorm : 0f;
                    float inlandFoamTileM = Mathf.Max(NuclearOceanPlugin.FoamTex0ScaleValue * 67.2f, 2.0f);
                    float inlandFoamScroll = NuclearOceanPlugin.FoamTex0ScrollSpeedValue * 67.2f / inlandFoamTileM;
                    if (_inlandWater.UpdateAndPrepare(
                        mainCamera, camPos, seaY, datumOrigin,
                        wantWaves, wantRefl,
                        _planarReflection, _reflMat, false,
                        envReflTint, envReflInt, envFoamColor,
                        stormFactor, 1f / Mathf.Clamp(NuclearOceanPlugin.WaveSmoothingValue, 1f, 6f), inlandFoamMaster,
                        inlandFoamTileM, inlandFoamScroll, WaveField.SimTime))
                    {
                        _needsRescanVanilla = true;
                    }
                }
                SetLayerActive(false, false, false, false);
                return;
            }

            
            float normalStrength = 1f / Mathf.Clamp(NuclearOceanPlugin.WaveSmoothingValue, 1f, 6f);
            if (wantWaves)
            {
                WaveField.UploadFftNormalMaps(_chopNormalTex, _capillaryNormalTex, normalStrength);
            }

            
            bool hasRefl = wantRefl && _hasReflFrame && camAlt > 0.2f && _planarReflection != null && _planarReflection.HasValidFrame && _reflMat != null;

            if (wantWaves && _inlandWater != null)
            {
                float inlandFoamMaster = NuclearOceanPlugin.FoamIntensityValue > 0.01f ? NuclearOceanPlugin.FoamIntensityNorm : 0f;
                float inlandFoamTileM = Mathf.Max(NuclearOceanPlugin.FoamTex0ScaleValue * 67.2f, 2.0f);
                float inlandFoamScroll = NuclearOceanPlugin.FoamTex0ScrollSpeedValue * 67.2f / inlandFoamTileM;
                if (_inlandWater.UpdateAndPrepare(
                    mainCamera, camPos, seaY, datumOrigin,
                    wantWaves, wantRefl,
                    _planarReflection, _reflMat, hasRefl,
                    envReflTint, envReflInt, envFoamColor,
                    stormFactor, normalStrength, inlandFoamMaster,
                    inlandFoamTileM, inlandFoamScroll, WaveField.SimTime))
                {
                    _needsRescanVanilla = true;
                }
            }

            _shipStampCount = ShipHullState.CollectWaveStamps(camPos, datumOrigin, _shipStamps);
            ShipHullState.BuildVisibleWakeTracks(WaveField.SimTime, camPos, datumOrigin);

            
            
            bool showFoam = wantWaves && NuclearOceanPlugin.FoamIntensityValue > 0.01f;
            float simNow = WaveField.SimTime;
            float foamDt = _lastFoamTranslatorTime < 0f ? 0f : Mathf.Clamp(simNow - _lastFoamTranslatorTime, 0f, 0.1f);
            _lastFoamTranslatorTime = simNow;
            NuclearOceanFoamTranslator.BeginVisualFrame(simNow);
            bool wakeTrailsOn = showFoam && (NuclearOceanPlugin.SternFoamAlphaValue > 0.01f || NuclearOceanPlugin.HullFoamAlphaValue > 0.01f);
            bool shipSprayOn = showFoam && NuclearOceanPlugin.OverlayFoamMaxAlphaValue > 0.01f;
            for (int i = 0; i < _shipStampCount; i++)
            {
                ref ShipHullState.ShipWaveStamp st = ref _shipStamps[i];
                if ((object)st.ShipRef == null || (UnityEngine.Object)st.ShipRef == null) continue;
                ShipHullState hullSt = ShipHullState.GetOrCreate(st.ShipRef);
                NuclearOceanFoamTranslator.FeedShip(
                    st.ShipRef.GetInstanceID(),
                    st.ShipRef.transform,
                    datumOrigin,
                    seaY,
                    st.HullCenterLocalX,
                    st.HullCenterLocalZ,
                    st.HalfLength,
                    st.HalfBeam,
                    st.DisplacementScale,
                    st.ForwardSpeed,
                    envFoamColor,
                    foamDt,
                    wakeTrailsOn,
                    shipSprayOn,
                    hullSt.BowLocalOffsets,
                    hullSt.BowCount,
                    hullSt.SternLocalOffsets,
                    hullSt.SternCount);
            }
            NuclearOceanFoamTranslator.EndVisualFrame(foamDt);

            
            int activeExp = NuclearOceanOverlaySystem.ActiveExplosionCount > 0 ? NuclearOceanOverlaySystem.CopyActiveExplosions(_expStamps) : 0;
            int activeSplash = NuclearOceanOverlaySystem.ActiveSplashCount > 0 ? NuclearOceanOverlaySystem.CopyActiveSplashes(_splashStamps) : 0;
            bool hasOverlayFoam = showFoam && RenderGpuOverlayFoamMap(mainCamera, camPos, seaY, datumOrigin, activeExp, activeSplash);

            bool gridVisible = UpdateUnifiedProjectedGrid(
                mainCamera, camPos, seaY, datumOrigin,
                wantWaves, hasRefl, hasOverlayFoam,
                envReflTint, envReflInt, envFoamColor);

            SetLayerActive(wantWaves && gridVisible, hasRefl && gridVisible, showFoam && gridVisible, hasOverlayFoam && gridVisible);

            
            _splashPlumes?.Update(
                mainCamera, _waterPlane.position, datumOrigin, seaY, envFoamColor,
                _expStamps, activeExp, _splashStamps, activeSplash, wantWaves);
        }

        private static float ComputeSunElevationDeg()
        {
            LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
            if ((object)level != null && (UnityEngine.Object)level != null &&
                (object)level.sun != null && (UnityEngine.Object)level.sun != null)
            {
                
                float sinElev = Mathf.Clamp(-level.sun.transform.forward.y, -1f, 1f);
                return Mathf.Asin(sinElev) * Mathf.Rad2Deg;
            }
            return 25f;
        }

        private bool UpdateUnifiedProjectedGrid(
            Camera cam,
            Vector3 camPos,
            float seaY,
            Vector3 datumOrigin,
            bool wantWaves,
            bool hasRefl,
            bool hasOverlayFoam,
            Color envReflTint,
            float envReflInt,
            Color envFoamColor)
        {
            
            
            if (!_cetoProjection.UpdateProjection(cam, seaY, WaveField.MaxDisplacementY))
            {
                return false;
            }

            Matrix4x4 mainVP = cam.projectionMatrix * cam.worldToCameraMatrix;
            Matrix4x4 reflVP = hasRefl ? _planarReflection.LastReflVP : mainVP;

            float normalStrength = 1f / Mathf.Clamp(NuclearOceanPlugin.WaveSmoothingValue, 1f, 6f);
            float foamMaster = NuclearOceanPlugin.FoamIntensityNorm;
            bool showFoam = wantWaves && foamMaster > 0.01f;
            float reflMaster = NuclearOceanPlugin.ReflectionIntensityValue * (envReflInt / 0.75f);
            float reflDistort = (NuclearOceanPlugin.ReflectionDistortionValue / 2.5f) * 0.0042f;
            float fresnelPower = NuclearOceanPlugin.FresnelPowerValue;

            float foamTex0Scale = Mathf.Max(NuclearOceanPlugin.FoamTex0ScaleValue, 0.05f);
            float foamTex0WorldM = foamTex0Scale * NuclearOceanOceanFoamConstants.NuclearOceanMetersPerUnit;
            float foamScrollUvPerSec = NuclearOceanPlugin.FoamTex0ScrollSpeedValue / foamTex0Scale;
            float simTime = WaveField.SimTime;

            
            float sMinX = float.MaxValue, sMaxX = float.MinValue, sMinZ = float.MaxValue, sMaxZ = float.MinValue;
            for (int i = 0; i < _shipStampCount; i++)
            {
                ref ShipHullState.ShipWaveStamp st = ref _shipStamps[i];
                float r = Mathf.Sqrt(st.MaxRadiusSq);
                if (st.GlobalX - r < sMinX) sMinX = st.GlobalX - r;
                if (st.GlobalX + r > sMaxX) sMaxX = st.GlobalX + r;
                if (st.GlobalZ - r < sMinZ) sMinZ = st.GlobalZ - r;
                if (st.GlobalZ + r > sMaxZ) sMaxZ = st.GlobalZ + r;
            }
            float tMinX = float.MaxValue, tMaxX = float.MinValue, tMinZ = float.MaxValue, tMaxZ = float.MinValue;
            int visTracks = ShipHullState.VisibleTrackCount;
            for (int i = 0; i < visTracks; i++)
            {
                ref ShipHullState.VisibleWakeTrack tr = ref ShipHullState.VisibleTracks[i];
                if (tr.MinGX < tMinX) tMinX = tr.MinGX;
                if (tr.MaxGX > tMaxX) tMaxX = tr.MaxGX;
                if (tr.MinGZ < tMinZ) tMinZ = tr.MinGZ;
                if (tr.MaxGZ > tMaxZ) tMaxZ = tr.MaxGZ;
            }

            _gridParams = new GridFrameParams
            {
                MainVP = mainVP,
                ReflVP = reflVP,
                CamPos = camPos,
                OriginWorld = _waterPlane.position,
                DatumOrigin = datumOrigin,
                EnvFoamColor = envFoamColor,
                SeaY = seaY,
                CamAlt = Mathf.Max(camPos.y - seaY, 0.25f),
                NormalStrength = normalStrength,
                FoamMaster = foamMaster,
                ReflMaster = reflMaster * (1f - (NetworkSceneSingleton<LevelInfo>.i != null ? Mathf.Clamp01((NetworkSceneSingleton<LevelInfo>.i.conditions - 0.50f) * 2.0f) * 0.72f : 0f)),
                ReflDistort = reflDistort,
                FresnelPower = fresnelPower,
                MinFresnel = NuclearOceanPlugin.MinFresnelValue,
                InvGrid1 = 1f / Mathf.Max(WaveField.ActiveGridSize1, 1f),
                InvGrid2 = 1f / Mathf.Max(WaveField.ActiveGridSize2, 1f),
                InvFoamTile = 1f / foamTex0WorldM,
                BubbleScrollU = simTime * foamScrollUvPerSec * WaveField.WindDirectionXZ.x,
                BubbleScrollV = simTime * foamScrollUvPerSec * WaveField.WindDirectionXZ.y,
                WindDirX = WaveField.WindDirectionXZ.x,
                WindDirZ = WaveField.WindDirectionXZ.y,
                SeaState = WaveField.CurrentSeaState,
                SimTime = simTime,
                RoughRelax = Mathf.Clamp01((WaveField.CurrentSeaState - 4.5f) / 4.5f),
                HighQualityRadius = Mathf.Clamp(NuclearOceanPlugin.OceanDetailValue, 1, 5) * 0.10f * Mathf.Clamp(PlayerSettings.graphics.ShadowDistance, 500f, 15000f),
                FogEnabled = RenderSettings.fog,
                FogMode = RenderSettings.fogMode,
                FogDensity = RenderSettings.fogDensity,
                FogStart = RenderSettings.fogStartDistance,
                FogInvSpan = 1f / Mathf.Max(RenderSettings.fogEndDistance - RenderSettings.fogStartDistance, 1f),
                WantWaves = wantWaves,
                ShowFoam = showFoam,
                HasRefl = hasRefl,
                HasOverlayFoam = hasOverlayFoam,
                FastFresnelSq = Mathf.Abs(fresnelPower - 2f) < 0.01f,
                ReflR = (byte)Mathf.Clamp(Mathf.RoundToInt(envReflTint.r * 255f), 0, 255),
                ReflG = (byte)Mathf.Clamp(Mathf.RoundToInt(envReflTint.g * 255f), 0, 255),
                ReflB = (byte)Mathf.Clamp(Mathf.RoundToInt(envReflTint.b * 255f), 0, 255),
                FoamR = (byte)Mathf.Clamp(Mathf.RoundToInt(envFoamColor.r * 255f), 0, 255),
                FoamG = (byte)Mathf.Clamp(Mathf.RoundToInt(envFoamColor.g * 255f), 0, 255),
                FoamB = (byte)Mathf.Clamp(Mathf.RoundToInt(envFoamColor.b * 255f), 0, 255),
                ShipsMinGX = sMinX, ShipsMaxGX = sMaxX, ShipsMinGZ = sMinZ, ShipsMaxGZ = sMaxZ,
                TracksMinGX = tMinX, TracksMaxGX = tMaxX, TracksMinGZ = tMinZ, TracksMaxGZ = tMaxZ,
                HasAnyShip = _shipStampCount > 0,
                HasAnyTrack = visTracks > 0
            };

            if (_gridStripAction == null)
            {
                _gridStripAction = EvaluateGridRowStrip;
            }

            int stripCount = (_gridRows + GridParallelStripRows - 1) / GridParallelStripRows;
            if (stripCount > 1 && Environment.ProcessorCount > 1)
            {
                Parallel.For(0, stripCount, _gridStripAction);
            }
            else
            {
                for (int s = 0; s < stripCount; s++)
                {
                    EvaluateGridRowStrip(s);
                }
            }

            
            int vertCount = _verts.Length;
            if (wantWaves)
            {
                _oceanMesh.SetVertices(_verts, 0, vertCount, FastMeshUpdateFlags);
                _oceanMesh.SetNormals(_normals, 0, vertCount, FastMeshUpdateFlags);
                _oceanMesh.SetUVs(0, _oceanUVs, 0, vertCount, FastMeshUpdateFlags);
                _oceanMesh.SetColors(_oceanColors, 0, vertCount, FastMeshUpdateFlags);

                if (showFoam)
                {
                    _foamMesh.SetVertices(_verts, 0, vertCount, FastMeshUpdateFlags);
                    _foamMesh.SetUVs(0, _foamUVs, 0, vertCount, FastMeshUpdateFlags);
                    _foamMesh.SetColors(_foamColors, 0, vertCount, FastMeshUpdateFlags);
                }

                if (hasOverlayFoam)
                {
                    _overlayFoamMesh.SetVertices(_verts, 0, vertCount, FastMeshUpdateFlags);
                    _overlayFoamMesh.SetUVs(0, _overlayFoamUVs, 0, vertCount, FastMeshUpdateFlags);
                    _overlayFoamMesh.SetColors(_overlayFoamColors, 0, vertCount, FastMeshUpdateFlags);
                }
            }

            if (hasRefl)
            {
                _reflMesh.SetVertices(_verts, 0, vertCount, FastMeshUpdateFlags);
                _reflMesh.SetUVs(0, _reflUVs, 0, vertCount, FastMeshUpdateFlags);
                _reflMesh.SetColors(_reflColors, 0, vertCount, FastMeshUpdateFlags);
            }

            return true;
        }

        private void EvaluateGridRowStrip(int stripIndex)
        {
            GridFrameParams p = _gridParams;
            int rStart = stripIndex * GridParallelStripRows;
            int rEnd = rStart + GridParallelStripRows;
            if (rEnd > _gridRows) rEnd = _gridRows;

            float camX = p.CamPos.x, camY = p.CamPos.y, camZ = p.CamPos.z;
            float origX = p.OriginWorld.x, origY = p.OriginWorld.y, origZ = p.OriginWorld.z;
            float datX = p.DatumOrigin.x, datZ = p.DatumOrigin.z;
            float seaY = p.SeaY;
            float camAltGain = Mathf.Clamp01(p.CamAlt / 30f + 0.40f);
            float reflDistortU = p.ReflDistort * 0.75f;
            float reflDistortV = p.ReflDistort * 1.50f;

            
            Matrix4x4 mvp = p.MainVP;
            float m00 = mvp.m00, m01 = mvp.m01 * seaY + mvp.m03, m02 = mvp.m02;
            float m10 = mvp.m10, m11 = mvp.m11 * seaY + mvp.m13, m12 = mvp.m12;
            float m30 = mvp.m30, m31 = mvp.m31 * seaY + mvp.m33, m32 = mvp.m32;

            Matrix4x4 rvp = p.ReflVP;
            float r00 = rvp.m00, r01 = rvp.m01 * seaY + rvp.m03, r02 = rvp.m02;
            float r10 = rvp.m10, r11 = rvp.m11 * seaY + rvp.m13, r12 = rvp.m12;
            float r30 = rvp.m30, r31 = rvp.m31 * seaY + rvp.m33, r32 = rvp.m32;

            for (int r = rStart; r < rEnd; r++)
            {
                float vClamped = _axisV[r];
                float bSignY = _axisBorderSignY[r];
                float bSqY = _axisBorderSqY[r];
                int rowOff = r * _gridCols;

                for (int c = 0; c < _gridCols; c++)
                {
                    _cetoProjection.EvaluatePoint(
                        _axisU[c], vClamped,
                        _axisBorderSignX[c], _axisBorderSqX[c],
                        bSignY, bSqY,
                        seaY,
                        out float wx, out float wz);

                    float dCamX = wx - camX;
                    float dCamZ = wz - camZ;
                    float distSq = dCamX * dCamX + dCamZ * dCamZ;
                    float dist = Mathf.Sqrt(distSq);

                    
                    float fogVis = 1f;
                    if (p.FogEnabled)
                    {
                        float dist3D = Mathf.Sqrt(distSq + p.CamAlt * p.CamAlt);
                        if (p.FogMode == FogMode.Linear)
                        {
                            fogVis = 1f - (dist3D - p.FogStart) * p.FogInvSpan;
                        }
                        else if (p.FogMode == FogMode.Exponential)
                        {
                            fogVis = Mathf.Exp(-p.FogDensity * dist3D);
                        }
                        else
                        {
                            float fd = p.FogDensity * dist3D;
                            fogVis = Mathf.Exp(-(fd * fd));
                        }
                        if (fogVis < 0f) fogVis = 0f;
                        else if (fogVis > 1f) fogVis = 1f;
                    }

                    
                    float hqRadius = p.HighQualityRadius;
                    float waveInvSpan = 1f / Mathf.Max(hqRadius * 1.5f, 1500f);
                    float waveFade = dist <= hqRadius ? 1f : (1f - (dist - hqRadius) * waveInvSpan);
                    if (waveFade < 0f) waveFade = 0f;
                    else if (waveFade > 1f) waveFade = 1f;

                    float gx = wx - datX;
                    float gz = wz - datZ;

                    float dx = 0f, dy = 0f, dz = 0f;
                    float sx = 0f, sz = 0f;
                    float oceanSx = 0f, oceanSz = 0f;
                    float foam = 0f;
                    float wakeFoam = 0f;
                    float waterOpacity = 1f;

                    if (p.WantWaves && waveFade > 0.001f && fogVis > 0.003f)
                    {
                        WaveField.SampleVisual(gx, gz, dist, hqRadius, out dx, out dy, out dz, out sx, out sz, out foam, out wakeFoam, out waterOpacity);
                        oceanSx = sx * waveFade;
                        oceanSz = sz * waveFade;

                        float dispGX = gx + dx;
                        float dispGZ = gz + dz;
                        bool inShipBounds = p.HasAnyShip && dispGX >= p.ShipsMinGX && dispGX <= p.ShipsMaxGX && dispGZ >= p.ShipsMinGZ && dispGZ <= p.ShipsMaxGZ;
                        bool inTrackBounds = p.HasAnyTrack && dispGX >= p.TracksMinGX && dispGX <= p.TracksMaxGX && dispGZ >= p.TracksMinGZ && dispGZ <= p.TracksMaxGZ;
                        if (inShipBounds || inTrackBounds)
                        {
                            float shipWaveRaise = 0f;
                            float shipWavePeak = 1.10f;
                            float shipSnowGain = 0f;

                            if (inShipBounds)
                            {
                                ApplyShipWaveDeformation(
                                    dispGX, dispGZ, p.NormalStrength, p.RoughRelax, p.WindDirX, p.WindDirZ, p.SeaState,
                                    ref dx, ref dy, ref dz, ref sx, ref sz, ref foam, ref wakeFoam,
                                    out shipWaveRaise, out shipWavePeak, out shipSnowGain);
                            }

                            if (inTrackBounds)
                            {
                                EvaluateContinuousKelvinTracks(
                                    dispGX, dispGZ, p.SimTime, p.NormalStrength,
                                    ref dy, ref sx, ref sz,
                                    ref shipWaveRaise, ref shipWavePeak, ref shipSnowGain);
                            }

                            
                            if (shipWaveRaise > 0.05f && shipSnowGain > 0.01f)
                            {
                                float shipSnow = WaveField.EvaluateDeformedSnowlineFoam(shipWaveRaise, shipWavePeak) * shipSnowGain;
                                if (shipSnow > foam) foam = shipSnow;
                            }
                        }

                        dx *= waveFade;
                        dy *= waveFade;
                        dz *= waveFade;
                        float sFade = waveFade * p.NormalStrength;
                        sx *= sFade;
                        sz *= sFade;
                        foam *= waveFade;
                    }

                    int idx = rowOff + c;
                    float dispWx = wx + dx;
                    float dispWy = seaY + dy;
                    float dispWz = wz + dz;
                    _verts[idx] = new Vector3(dispWx - origX, dispWy - origY, dispWz - origZ);

                    float nx = -sx;
                    float nz = -sz;
                    float invN = 1f / Mathf.Sqrt(nx * nx + 1f + nz * nz);
                    _normals[idx] = new Vector3(nx * invN, invN, nz * invN);

                    float uvGX = gx + dx;
                    float uvGZ = gz + dz;
                    _oceanUVs[idx] = new Vector2(uvGX * p.InvGrid2, uvGZ * p.InvGrid2);
                    _oceanColors[idx] = new Color32(255, 255, 255, (byte)(waterOpacity * 255f + 0.5f));

                    float oceanCore = 0f;
                    if (p.ShowFoam)
                    {
                        
                        float rotX = uvGX * RotCos37 - uvGZ * RotSin37;
                        float rotZ = uvGX * RotSin37 + uvGZ * RotCos37;
                        _foamUVs[idx] = new Vector2(
                            rotX * p.InvFoamTile - p.BubbleScrollV * 0.7f,
                            rotZ * p.InvFoamTile + p.BubbleScrollU * 0.7f);

                        oceanCore = foam * p.FoamMaster * fogVis;
                        if (oceanCore > 1f) oceanCore = 1f;
                        if (oceanCore <= 0.002f)
                        {
                            _foamColors[idx] = new Color32(p.FoamR, p.FoamG, p.FoamB, 0);
                        }
                        else
                        {
                            CetoFoamCopy.ApplyNuclearOceanAbsorption(oceanCore, p.EnvFoamColor, out byte fr, out byte fg, out byte fb, out byte fAlpha);
                            _foamColors[idx] = new Color32(fr, fg, fb, fAlpha);
                        }
                    }

                    if (p.HasOverlayFoam)
                    {
                        
                        
                        float ovW = m30 * dispWx + m32 * dispWz + m31;
                        if (ovW > 0.05f)
                        {
                            float ovInvW = 0.5f / ovW;
                            float ovU = (m00 * dispWx + m02 * dispWz + m01) * ovInvW + 0.5f;
                            float ovV = (m10 * dispWx + m12 * dispWz + m11) * ovInvW + 0.5f;
                            if (ovU <= 0.002f || ovU >= 0.998f || ovV <= 0.002f || ovV >= 0.998f)
                            {
                                _overlayFoamUVs[idx] = Vector2.zero;
                                _overlayFoamColors[idx] = new Color32(0, 0, 0, 0);
                            }
                            else
                            {
                                float edgeU = Mathf.Min(ovU, 1f - ovU) * 50f;
                                float edgeV = Mathf.Min(ovV, 1f - ovV) * 50f;
                                float edgeFade = Mathf.Clamp01(Mathf.Min(edgeU, edgeV));
                                float foamLodFade = dist <= hqRadius ? 1f : (1f - (dist - hqRadius) / Mathf.Max(hqRadius * 0.5f, 500f));
                                if (foamLodFade < 0f) foamLodFade = 0f; else if (foamLodFade > 1f) foamLodFade = 1f;
                                _overlayFoamUVs[idx] = new Vector2(ovU, ovV);
                                byte ovA = (byte)(fogVis * edgeFade * foamLodFade * 255f + 0.5f);
                                _overlayFoamColors[idx] = new Color32(p.FoamR, p.FoamG, p.FoamB, ovA);
                            }
                        }
                        else
                        {
                            _overlayFoamUVs[idx] = Vector2.zero;
                            _overlayFoamColors[idx] = new Color32(0, 0, 0, 0);
                        }
                    }

                    if (p.HasRefl)
                    {
                        float rw = r30 * wx + r32 * wz + r31;
                        float invW = (rw > 1e-4f || rw < -1e-4f) ? (0.5f / rw) : 0f;
                        float baseU = (r00 * wx + r02 * wz + r01) * invW + 0.5f;
                        float baseV = (r10 * wx + r12 * wz + r11) * invW + 0.5f;

                        float distCalm = (1f - dist * (1f / 2600f));
                        if (distCalm < 0f) distCalm = 0f;
                        distCalm *= camAltGain;
                        float du = oceanSx * reflDistortU * distCalm;
                        if (du < -0.0035f) du = -0.0035f; else if (du > 0.0035f) du = 0.0035f;
                        float dv = oceanSz * reflDistortV * distCalm;
                        if (dv < -0.0075f) dv = -0.0075f; else if (dv > 0.0075f) dv = 0.0075f;

                        float ru = baseU + du;
                        float rv = baseV + dv;
                        if (ru < 0.002f) ru = 0.002f; else if (ru > 0.998f) ru = 0.998f;
                        if (rv < 0.002f) rv = 0.002f; else if (rv > 0.998f) rv = 0.998f;
                        _reflUVs[idx] = new Vector2(ru, rv);

                        float fnx = -oceanSx * 0.28f;
                        float fnz = -oceanSz * 0.28f;
                        float fInv = 1f / Mathf.Sqrt(fnx * fnx + 1f + fnz * fnz);
                        fnx *= fInv;
                        float fny = fInv;
                        fnz *= fInv;

                        float vx = camX - dispWx;
                        float vy = camY - dispWy;
                        float vz = camZ - dispWz;
                        float vLen = Mathf.Sqrt(vx * vx + vy * vy + vz * vz);
                        float ndotv = vLen > 1e-4f ? (fnx * vx + fny * vy + fnz * vz) / vLen : 1f;
                        if (ndotv < 0f) ndotv = 0f; else if (ndotv > 1f) ndotv = 1f;
                        float oneMinus = 1f - ndotv;
                        float fresPow = p.FastFresnelSq ? (oneMinus * oneMinus) : Mathf.Pow(oneMinus, p.FresnelPower);
                        float fresnel = p.MinFresnel + (1f - p.MinFresnel) * fresPow;
                        if (fresnel < 0f) fresnel = 0f; else if (fresnel > 1f) fresnel = 1f;

                        float alpha = fresnel * p.ReflMaster * (1f - oceanCore * 0.85f) * fogVis;
                        if (alpha < 0f) alpha = 0f; else if (alpha > 1f) alpha = 1f;
                        _reflColors[idx] = new Color32(p.ReflR, p.ReflG, p.ReflB, (byte)(alpha * 255f + 0.5f));
                    }
                }
            }
        }

        private void ApplyShipWaveDeformation(
            float gx, float gz, float normalStrength, float roughRelax,
            float windDirX, float windDirZ, float seaState,
            ref float dx, ref float dy, ref float dz,
            ref float slopeX, ref float slopeZ,
            ref float foam, ref float wakeFoam,
            out float shipWaveRaise, out float shipWavePeak, out float shipSnowGain)
        {
            shipWaveRaise = 0f;
            shipWavePeak = 1.10f;
            shipSnowGain = 0f;
            for (int i = 0; i < _shipStampCount; i++)
            {
                ref ShipHullState.ShipWaveStamp st = ref _shipStamps[i];
                float rx = gx - st.GlobalX;
                float rz = gz - st.GlobalZ;
                float dSq = rx * rx + rz * rz;
                if (dSq > st.MaxRadiusSq) continue;

                
                float lz = rx * st.FwdX + rz * st.FwdZ;
                float lx = rx * st.RightX + rz * st.RightZ;
                float halfLen = st.HalfLength;
                float beam = st.HalfBeam;

                
                
                if (st.BowCount > 1)
                {
                    float bestBx = st.BowX0;
                    float bestDist = Mathf.Abs(lx - bestBx);
                    float d1 = Mathf.Abs(lx - st.BowX1);
                    if (d1 < bestDist) { bestDist = d1; bestBx = st.BowX1; }
                    if (st.BowCount > 2)
                    {
                        float d2 = Mathf.Abs(lx - st.BowX2);
                        if (d2 < bestDist) { bestBx = st.BowX2; }
                    }
                    lx -= bestBx;
                    beam = st.HalfBeam / (st.BowCount * 1.45f);
                }

                float absX = Mathf.Abs(lx);
                float signX = lx >= 0f ? 1f : -1f;
                float bowZ = halfLen * 1.00f; 
                float distFade = Mathf.Clamp01(1f - Mathf.Sqrt(dSq / st.MaxRadiusSq));
                float hmRaise = 0f;

                
                float zNorm = Mathf.Clamp(lz / Mathf.Max(halfLen, 1f), -1f, 1f);
                float localHullImm = zNorm >= 0f
                    ? Mathf.Lerp(st.MidImmersion, st.BowImmersion, zNorm)
                    : Mathf.Lerp(st.MidImmersion, st.SternImmersion, -zNorm);
                float bowImmScale = Mathf.Clamp(st.BowImmersion, 0f, 1.55f);
                float midImmScale = Mathf.Clamp01(st.MidImmersion);
                float sternImmScale = Mathf.Clamp01(st.SternImmersion);

                
                
                bool isBluffHull = beam >= 14f || (beam / Mathf.Max(halfLen, 1f)) >= 0.17f;
                bool isSlenderSmall = !isBluffHull && halfLen < 36f;
                if (localHullImm > 0.02f && absX < beam * 1.9f && lz > -halfLen * 1.45f && lz < halfLen * 1.35f)
                {
                    float uMask = (lx / (beam * 3.8f)) + 0.5f;
                    float vMask = (lz / (halfLen * 2.8f)) + 0.52f;
                    float texMask = isBluffHull
                        ? NuclearOceanAssetLoader.SampleTankerMask(uMask, vMask)
                        : NuclearOceanAssetLoader.SampleBowWaveMask(uMask, vMask);

                    float hullEnvX = Mathf.Clamp01(1f - (absX / (beam * 1.45f)));
                    float hullEnvZ = Mathf.Clamp01(1f - (Mathf.Abs(lz) / (halfLen * 1.15f)));
                    float hullPartMask = Mathf.Clamp01(Mathf.Max(texMask * 0.85f, hullEnvX * hullEnvX * hullEnvZ)) * Mathf.Clamp01(localHullImm);

                    float dyDamp = 1f - hullPartMask * (0.38f + 0.20f * st.SpeedNorm) * (1f - 0.58f * roughRelax);
                    float chopDamp = 1f - hullPartMask * 0.24f * (1f - 0.52f * roughRelax);
                    dx *= chopDamp;
                    dz *= chopDamp;
                    dy = st.MeanWaveY + (dy - st.MeanWaveY) * dyDamp;
                    slopeX *= dyDamp;
                    slopeZ *= dyDamp;

                    
                    if (st.SpeedNorm > 0.06f && bowImmScale > 0.05f)
                    {
                        float hmVal = isBluffHull
                            ? NuclearOceanAssetLoader.SampleTankerHm(uMask, vMask)
                            : (isSlenderSmall ? NuclearOceanAssetLoader.SampleSubHm(uMask, vMask) : NuclearOceanAssetLoader.SampleBowWaveHm(uMask, vMask));
                        if (hmVal > 0.01f)
                        {
                            hmRaise = hmVal * st.BowCrestAmp * 0.45f * bowImmScale * distFade;
                            dy += hmRaise;
                        }
                    }
                }

                float localH = 0f;
                float dHx = 0f;
                float dHz = 0f;
                float hullReflectFoam = 0f;

                
                
                if (st.BowCrestAmp > 0.01f && lz < bowZ + beam * 0.45f && lz > -halfLen * 1.80f)
                {
                    float behindBow = bowZ - lz;
                    if (bowImmScale > 0.05f && behindBow > -beam * 0.22f && behindBow < beam * 0.95f && absX < beam * 1.15f)
                    {
                        float bx = absX / Mathf.Max(beam * 0.65f, 2.5f);
                        float bz = (behindBow - beam * 0.22f) / Mathf.Max(beam * 0.55f, 2.5f);
                        float bArg = bx * bx + bz * bz;
                        if (bArg < 4f)
                        {
                            float mound = Mathf.Exp(-bArg);
                            float mAmp = st.BowCrestAmp * 0.65f * st.SpeedNorm * bowImmScale * distFade;
                            localH += mAmp * mound;
                            dHx += mAmp * (-2f * bx / Mathf.Max(beam * 0.65f, 2.5f)) * mound * signX;
                            dHz += mAmp * (2f * bz / Mathf.Max(beam * 0.55f, 2.5f)) * mound;
                        }
                    }

                    
                    if (localHullImm > 0.05f && lz < bowZ && lz > -halfLen * 1.75f && absX < beam * 2.4f)
                    {
                        float fwdT = Mathf.Clamp01((bowZ - lz) / Mathf.Max(halfLen * 0.45f, 8f));
                        float sternConverge = 1f - Mathf.Clamp01((-halfLen * 0.78f - lz) / Mathf.Max(halfLen * 0.72f, 12f));
                        float hullContourX = beam * 0.92f * fwdT * sternConverge;
                        float hullBandW = Mathf.Clamp(beam * 0.48f + (1f - sternConverge) * beam * 0.55f, 3.0f, 14f);
                        float uHull = (absX - hullContourX) / hullBandW;
                        if (uHull > -2.2f && uHull < 2.2f)
                        {
                            float tailFade = Mathf.Clamp01((lz + halfLen * 1.75f) / Mathf.Max(halfLen * 0.55f, 10f));
                            float hCrest = Mathf.Exp(-uHull * uHull * 1.25f) * fwdT * tailFade;
                            float hAmp = st.BowCrestAmp * 0.44f * st.SpeedNorm * Mathf.Clamp01(localHullImm) * distFade;
                            localH += hAmp * hCrest;
                            dHx += hAmp * (-2.50f * uHull / hullBandW) * hCrest * signX;
                        }
                    }
                }

                
                if (st.TroughDepth > 0.01f && lz > -halfLen * 1.65f && lz < halfLen * 0.70f)
                {
                    if (midImmScale > 0.05f)
                    {
                        float wFlank = Mathf.Max(beam * 0.75f, 5.5f);
                        float fDist = (absX - beam * 1.15f) / wFlank;
                        float lPos = lz / (halfLen * 0.70f);
                        float arg = fDist * fDist + lPos * lPos * 0.75f;
                        if (arg < 4.5f)
                        {
                            float e = Mathf.Exp(-arg);
                            float tAmp = st.TroughDepth * midImmScale * distFade;
                            localH -= tAmp * e;
                            dHx += tAmp * e * (2f * fDist / wFlank) * signX;
                        }
                    }

                    
                    if (sternImmScale > 0.05f && lz < -halfLen * 0.75f && absX < beam * 1.35f)
                    {
                        float sxArg = absX / Mathf.Max(beam * 0.75f, 3.5f);
                        float szArg = (lz + halfLen * 1.15f) / Mathf.Max(halfLen * 0.45f, 12f);
                        float sArg = sxArg * sxArg + szArg * szArg;
                        if (sArg < 4f)
                        {
                            float se = Mathf.Exp(-sArg);
                            localH -= st.TroughDepth * 0.70f * sternImmScale * se * distFade;
                        }
                    }
                }

                
                
                if (localHullImm > 0.08f && lz > -halfLen * 1.05f && lz < halfLen * 1.05f && absX < beam * 3.6f)
                {
                    float hullLongEnv = Mathf.Clamp01(1f - Mathf.Pow(Mathf.Abs(lz) / (halfLen * 1.05f), 4f));
                    float hullSideBandW = Mathf.Max(beam * 0.65f, 4.5f);
                    float uSide = (absX - beam * 0.98f) / hullSideBandW;

                    if (uSide > -1.2f && uSide < 2.8f)
                    {
                        float sideEnv = Mathf.Exp(-uSide * uSide * 1.15f) * hullLongEnv * Mathf.Clamp01(localHullImm) * distFade;

                        
                        float roughActive = Mathf.Clamp01((seaState - 1.5f) / 5.0f);
                        if (roughActive > 0.02f)
                        {
                            
                            float windDotRight = windDirX * st.RightX + windDirZ * st.RightZ;
                            float windOnSide = -windDotRight * signX;
                            if (windOnSide > 0.05f)
                            {
                                
                                float incidentCrest = Mathf.Clamp((dy - st.MeanWaveY + 0.6f) * 0.55f, 0f, 2.2f);
                                float reflectAmp = incidentCrest * windOnSide * roughActive * 0.68f * sideEnv;
                                localH += reflectAmp;
                                dHx += reflectAmp * (-2.30f * uSide / hullSideBandW) * signX;
                                if (reflectAmp > 0.12f)
                                {
                                    hullReflectFoam = Mathf.Clamp01((reflectAmp - 0.10f) * 1.25f);
                                }
                            }
                            else if (windOnSide < -0.05f && absX > beam * 0.85f)
                            {
                                
                                float leeMask = (-windOnSide) * sideEnv * roughActive * 0.42f;
                                float leeKeep = 1f - leeMask;
                                dy = st.MeanWaveY + (dy - st.MeanWaveY) * leeKeep;
                                slopeX *= leeKeep;
                                slopeZ *= leeKeep;
                            }
                        }

                        
                        float sideDownVel = -st.HeaveVel - st.HullRollRate * lx;
                        if (Mathf.Abs(sideDownVel) > 0.25f)
                        {
                            float dispH = Mathf.Clamp(sideDownVel * 0.16f, -0.85f, 1.15f) * sideEnv;
                            localH += dispH;
                            dHx += dispH * (-2.30f * uSide / hullSideBandW) * signX;
                            if (dispH > 0.18f)
                            {
                                float slamF = Mathf.Clamp01((dispH - 0.15f) * 1.1f);
                                if (slamF > hullReflectFoam) hullReflectFoam = slamF;
                            }
                        }
                    }
                }

                
                if (st.BowPlungeAmp > 0.01f && bowImmScale > 0.10f)
                {
                    float bDz = lz - bowZ * 0.82f;
                    float ringR = beam * 1.35f + 10f;
                    float dBow = Mathf.Sqrt(lx * lx + bDz * bDz);
                    float wRing = 9f + beam * 0.5f;
                    float uR = (dBow - ringR) / wRing;
                    if (uR > -2.5f && uR < 2.5f)
                    {
                        float eP = Mathf.Exp(-uR * uR);
                        float pAmp = st.BowPlungeAmp * Mathf.Clamp01(bowImmScale) * distFade;
                        localH += pAmp * eP;
                        float pFoam = eP * Mathf.Clamp01(pAmp * 0.85f);
                        if (pFoam > foam) foam = pFoam;
                        if (dBow > 0.5f)
                        {
                            float dHdR = pAmp * (-2f * uR / wRing) * eP;
                            dHx += dHdR * (lx / dBow);
                            dHz += dHdR * (bDz / dBow);
                        }
                    }
                }

                if (localH != 0f || dHx != 0f || dHz != 0f)
                {
                    
                    float clampedH = Mathf.Clamp(localH, -2.4f, 3.2f);
                    dy += clampedH;
                    float sx = Mathf.Clamp(dHx, -1.25f, 1.25f) * normalStrength;
                    float sz = Mathf.Clamp(dHz, -1.25f, 1.25f) * normalStrength;
                    slopeX += sx * st.RightX + sz * st.FwdX;
                    slopeZ += sx * st.RightZ + sz * st.FwdZ;

                    float totalRaise = hmRaise + (clampedH > 0f ? clampedH : 0f);
                    if (totalRaise > 0.05f)
                    {
                        
                        shipWaveRaise = Mathf.Min(shipWaveRaise + totalRaise, 3.6f);
                        float pk = Mathf.Max(st.BowCrestAmp * 1.18f, 1.10f);
                        if (pk > shipWavePeak) shipWavePeak = pk;
                        float sg = Mathf.Clamp01(st.SpeedNorm * 1.35f + st.BowPlungeAmp * 0.65f + hullReflectFoam);
                        if (sg > shipSnowGain) shipSnowGain = sg;
                    }
                }
                else if (hmRaise > 0.05f)
                {
                    shipWaveRaise = Mathf.Min(shipWaveRaise + hmRaise, 3.6f);
                    float pk = Mathf.Max(st.BowCrestAmp * 1.18f, 1.10f);
                    if (pk > shipWavePeak) shipWavePeak = pk;
                    float sg = Mathf.Clamp01(st.SpeedNorm * 1.35f);
                    if (sg > shipSnowGain) shipSnowGain = sg;
                }
            }
        }

        
        
        
        
        
        private static void EvaluateContinuousKelvinTracks(
            float gx, float gz, float simTime, float normalStrength,
            ref float dy, ref float slopeX, ref float slopeZ,
            ref float shipWaveRaise, ref float shipWavePeak, ref float shipSnowGain)
        {
            int trackCount = ShipHullState.VisibleTrackCount;
            ShipHullState.VisibleWakeTrack[] tracks = ShipHullState.VisibleTracks;

            for (int tIdx = 0; tIdx < trackCount; tIdx++)
            {
                ref ShipHullState.VisibleWakeTrack tr = ref tracks[tIdx];
                if (gx < tr.MinGX || gx > tr.MaxGX || gz < tr.MinGZ || gz > tr.MaxGZ)
                {
                    continue;
                }

                ShipHullState.TrackPoint[] pts = tr.Points;
                int count = tr.Count;
                if (count < 2) continue;

                
                float bestDistSq = float.MaxValue;
                int bestSeg = -1;
                float bestSegT = 0f;
                float bestPerpX = 0f;
                float bestPerpZ = 0f;

                for (int i = 0; i < count - 1; i++)
                {
                    
                    float ax = pts[i].GlobalX;
                    float az = pts[i].GlobalZ;
                    float abx = pts[i + 1].GlobalX - ax;
                    float abz = pts[i + 1].GlobalZ - az;
                    float abLenSq = abx * abx + abz * abz;
                    if (abLenSq < 1e-4f) continue;

                    float apx = gx - ax;
                    float apz = gz - az;
                    float segT = (apx * abx + apz * abz) / abLenSq;
                    if (segT < 0f) segT = 0f;
                    else if (segT > 1f) segT = 1f;

                    float cx = ax + abx * segT;
                    float cz = az + abz * segT;
                    float px = gx - cx;
                    float pz = gz - cz;
                    float dSq = px * px + pz * pz;
                    if (dSq < bestDistSq)
                    {
                        bestDistSq = dSq;
                        bestSeg = i;
                        bestSegT = segT;
                        bestPerpX = px;
                        bestPerpZ = pz;
                    }
                }

                if (bestSeg < 0) continue;

                
                if (bestSeg == 0 && bestSegT <= 0.0001f)
                {
                    float bowFwdX = pts[0].GlobalX - pts[1].GlobalX;
                    float bowFwdZ = pts[0].GlobalZ - pts[1].GlobalZ;
                    if (bestPerpX * bowFwdX + bestPerpZ * bowFwdZ > 0.5f)
                    {
                        continue;
                    }
                }

                
                if (bestSeg == tr.Count - 2 && bestSegT >= 0.999f)
                {
                    continue;
                }

                ShipHullState.TrackPoint pA = pts[bestSeg];
                ShipHullState.TrackPoint pB = pts[bestSeg + 1];
                float ptTime = pA.Time + (pB.Time - pA.Time) * bestSegT;
                float age = simTime - ptTime;
                if (age < 0f || age >= tr.Duration) continue;

                float bowAmp = pA.BowAmp + (pB.BowAmp - pA.BowAmp) * bestSegT;
                if (bowAmp <= 0.01f) continue;

                float spreadSpd = pA.SpreadSpeed + (pB.SpreadSpeed - pA.SpreadSpeed) * bestSegT;
                float speedNorm = pA.SpeedNorm + (pB.SpeedNorm - pA.SpeedNorm) * bestSegT;

                float armOffset = spreadSpd * age;
                float armWidth = Mathf.Clamp(tr.HalfBeam * 0.34f + age * 0.62f, 3.0f, 18f);
                float perpDist = Mathf.Sqrt(bestDistSq);
                float uArm = (perpDist - armOffset) / armWidth;
                if (uArm < -2.4f || uArm > 3.2f) continue;

                float ageNorm = age / tr.Duration;
                float fadeIn = Mathf.Clamp01(age / 0.25f);
                fadeIn = fadeIn * fadeIn * (3f - 2f * fadeIn);
                float fadeOut = Mathf.Pow(1f - ageNorm, 1.25f);
                float amp = bowAmp * fadeIn * fadeOut;

                
                float primaryCrest = Mathf.Exp(-uArm * uArm * 1.15f);
                float uTrough = uArm - 1.35f;
                float followTrough = -0.38f * Mathf.Exp(-uTrough * uTrough * 1.30f) * speedNorm;
                float uSecond = uArm - 2.40f;
                float secondCrest = 0.24f * Mathf.Exp(-uSecond * uSecond * 1.40f) * speedNorm;

                float h = Mathf.Clamp(amp * (primaryCrest + followTrough + secondCrest), -1.8f, 2.8f);
                dy += h;

                if (perpDist > 0.25f)
                {
                    float invPerp = 1f / perpDist;
                    float dHdU = amp * (
                        -2.30f * uArm * primaryCrest
                        - 2.60f * uTrough * followTrough
                        - 2.80f * uSecond * secondCrest) / armWidth;
                    float clampedSlope = Mathf.Clamp(dHdU, -1.15f, 1.15f) * normalStrength;
                    slopeX += clampedSlope * (bestPerpX * invPerp);
                    slopeZ += clampedSlope * (bestPerpZ * invPerp);
                }

                float posRaise = amp * primaryCrest;
                if (posRaise > 0.04f)
                {
                    shipWaveRaise = Mathf.Min(shipWaveRaise + posRaise, 3.6f);
                    float pk = Mathf.Max(bowAmp * 1.15f, 1.10f);
                    if (pk > shipWavePeak) shipWavePeak = pk;
                    float sg = speedNorm * fadeIn * fadeOut;
                    if (sg > shipSnowGain) shipSnowGain = sg;
                }
            }
        }

        private void EnsureOverlayFoamRT(Camera cam)
        {
            int targetW = Mathf.Clamp(cam.pixelWidth, 512, MaxOverlayRTWidth);
            int targetH = Mathf.Clamp(cam.pixelHeight, 512, MaxOverlayRTHeight);
            if ((object)_overlayFoamRT != null && (object)_overlayFoamHDR != null &&
                _overlayFoamRT.width == targetW && _overlayFoamRT.height == targetH)
            {
                return;
            }

            if ((object)_overlayFoamHDR != null)
            {
                _overlayFoamHDR.Release();
                Destroy(_overlayFoamHDR);
                _overlayFoamHDR = null;
            }
            if ((object)_overlayFoamRT != null)
            {
                _overlayFoamRT.Release();
                Destroy(_overlayFoamRT);
                _overlayFoamRT = null;
            }

            
            
            RenderTextureFormat hdrFmt = SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.ARGBHalf)
                ? RenderTextureFormat.ARGBHalf
                : RenderTextureFormat.ARGB32;
            _overlayFoamHDR = new RenderTexture(targetW, targetH, 0, hdrFmt, RenderTextureReadWrite.Linear)
            {
                name = "SP_Ceto_Overlay_FoamMap_HDR",
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
                useMipMap = false,
                hideFlags = HideFlags.HideAndDontSave
            };
            _overlayFoamHDR.Create();

            _overlayFoamRT = new RenderTexture(targetW, targetH, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Default)
            {
                name = "SP_Ceto_Overlay_FoamMap",
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
                useMipMap = false,
                hideFlags = HideFlags.HideAndDontSave
            };
            _overlayFoamRT.Create();

            if (_overlayFoamMat != null)
            {
                SetMatTexture(_overlayFoamMat, _overlayFoamUsesBaseMap, _overlayFoamRT);
            }
        }

        
        
        
        
        
        
        
        
        private bool RenderGpuOverlayFoamMap(Camera cam, Vector3 camPos, float seaY, Vector3 datumOrigin, int activeExp, int activeSplash)
        {
            if (_overlayCmd == null || (object)_overlayMaskAddMat == null ||
                (object)_overlayMultiplyMat == null || (object)_overlayBowMat == null ||
                (object)_overlayBatchMesh == null || (object)_overlayModMesh == null)
            {
                return false;
            }

            EnsureOverlayFoamRT(cam);
            if ((object)_overlayFoamRT == null || (object)_overlayFoamHDR == null)
            {
                return false;
            }

            float foamMaster = NuclearOceanPlugin.FoamIntensityNorm;
            float bowOverlayScale = NuclearOceanPlugin.OverlayFoamMaxAlphaValue;
            bool wakeTrailsEnabled = NuclearOceanPlugin.SternFoamAlphaValue > 0.01f || NuclearOceanPlugin.HullFoamAlphaValue > 0.01f;
            float maxDistSq = 6500f * 6500f;
            bool anyWakeMask = false;
            bool anyDirect = false;

            _ovViewMatrix = cam.worldToCameraMatrix;
            
            
            _ovGpuProjMatrix = GL.GetGPUProjectionMatrix(cam.projectionMatrix, renderIntoTexture: false);

            RenderTexture prevRT = RenderTexture.active;

            
            if (wakeTrailsEnabled && NuclearOceanFoamTranslator.HasFoamOverlays)
            {
                _overlayCmd.Clear();
                _overlayCmd.SetRenderTarget(_overlayFoamHDR);
                _overlayCmd.ClearRenderTarget(false, true, new Color(0f, 0f, 0f, 0f));
                Graphics.ExecuteCommandBuffer(_overlayCmd);

                List<WaveOverlay> overlays = NuclearOceanFoamTranslator.ActiveFoamOverlays;
                int ovCount = overlays.Count;

                
                Texture2D hullMask = NuclearOceanAssetLoader.CetoHullwakeSmooth ?? NuclearOceanAssetLoader.CetoHullwake;
                if ((object)hullMask != null)
                {
                    int qCount = 0;
                    for (int i = 0; i < ovCount; i++)
                    {
                        WaveOverlay ov = overlays[i];
                        if (ov.IsPropwash) continue;
                        float a = Mathf.Clamp01(ov.FoamTex.alpha * 0.42f * foamMaster);
                        if (a < 0.008f) continue;
                        float wx = ov.Position.x + datumOrigin.x;
                        float wz = ov.Position.z + datumOrigin.z;
                        if (!IsWithinOverlayRange(wx, wz, camPos, maxDistSq)) continue;
                        if (qCount >= MaxOverlayBatchQuads)
                        {
                            FlushOverlayBatch(_overlayFoamHDR, _overlayMaskAddMat, hullMask, _overlayMaskAddUsesBaseMap, qCount);
                            qCount = 0;
                        }
                        AppendOverlayQuad(
                            ref qCount, wx, wz, ov.RightX, ov.RightZ, ov.FwdX, ov.FwdZ,
                            ov.HalfSize.x, ov.HalfSize.y, seaY,
                            0f, 1f, 0f, 1f,
                            new Color32(255, 255, 255, (byte)Mathf.Clamp(Mathf.RoundToInt(a * 255f), 0, 255)));
                        anyWakeMask = true;
                    }
                    if (qCount > 0)
                    {
                        FlushOverlayBatch(_overlayFoamHDR, _overlayMaskAddMat, hullMask, _overlayMaskAddUsesBaseMap, qCount);
                    }
                }

                
                Texture2D propMask = NuclearOceanAssetLoader.CetoPropwashMask ?? NuclearOceanAssetLoader.CetoPropwash;
                if ((object)propMask != null)
                {
                    int qCount = 0;
                    for (int i = 0; i < ovCount; i++)
                    {
                        WaveOverlay ov = overlays[i];
                        if (!ov.IsPropwash) continue;
                        float a = Mathf.Clamp01(ov.FoamTex.alpha * 0.62f * foamMaster);
                        if (a < 0.008f) continue;
                        float wx = ov.Position.x + datumOrigin.x;
                        float wz = ov.Position.z + datumOrigin.z;
                        if (!IsWithinOverlayRange(wx, wz, camPos, maxDistSq)) continue;
                        if (qCount >= MaxOverlayBatchQuads)
                        {
                            FlushOverlayBatch(_overlayFoamHDR, _overlayMaskAddMat, propMask, _overlayMaskAddUsesBaseMap, qCount);
                            qCount = 0;
                        }
                        AppendOverlayQuad(
                            ref qCount, wx, wz, ov.RightX, ov.RightZ, ov.FwdX, ov.FwdZ,
                            ov.HalfSize.x, ov.HalfSize.y * 1.06f, seaY,
                            0f, 1f, 0f, 1f,
                            new Color32(255, 255, 255, (byte)Mathf.Clamp(Mathf.RoundToInt(a * 255f), 0, 255)));
                        anyWakeMask = true;
                    }
                    if (qCount > 0)
                    {
                        FlushOverlayBatch(_overlayFoamHDR, _overlayMaskAddMat, propMask, _overlayMaskAddUsesBaseMap, qCount);
                    }
                }
            }

            
            
            if (anyWakeMask && (object)NuclearOceanAssetLoader.WakeLacyModulator != null)
            {
                float simTime = WaveField.SimTime;
                float fScale = Mathf.Max(NuclearOceanPlugin.FoamTex0ScaleValue, 0.05f);
                float wakeScrollUv = NuclearOceanPlugin.FoamTex0ScrollSpeedValue / fScale;
                float wakeScrollU = simTime * wakeScrollUv * WaveField.WindDirectionXZ.x;
                float wakeScrollV = simTime * wakeScrollUv * WaveField.WindDirectionXZ.y;
                float invTile = 1f / (fScale * NuclearOceanOceanFoamConstants.NuclearOceanMetersPerUnit);
                const float halfSpan = 6500f;
                const float invHalfRes = 2f / OverlayModGridRes;

                int idx = 0;
                for (int iz = 0; iz <= OverlayModGridRes; iz++)
                {
                    float nz = iz * invHalfRes - 1f;
                    float wz = camPos.z + nz * Mathf.Abs(nz) * halfSpan;
                    float v = (wz - datumOrigin.z) * invTile + wakeScrollV;
                    for (int ix = 0; ix <= OverlayModGridRes; ix++)
                    {
                        float nx = ix * invHalfRes - 1f;
                        float wx = camPos.x + nx * Mathf.Abs(nx) * halfSpan;
                        float u = (wx - datumOrigin.x) * invTile + wakeScrollU;
                        _ovModVerts[idx] = new Vector3(wx, seaY, wz);
                        _ovModUVs[idx] = new Vector2(u, v);
                        idx++;
                    }
                }
                _overlayModMesh.SetVertices(_ovModVerts);
                _overlayModMesh.SetUVs(0, _ovModUVs);

                _overlayCmd.Clear();
                _overlayCmd.SetRenderTarget(_overlayFoamHDR);
                _overlayCmd.SetViewProjectionMatrices(_ovViewMatrix, _ovGpuProjMatrix);
                _overlayCmd.DrawMesh(_overlayModMesh, Matrix4x4.identity, _overlayMultiplyMat, 0, 0);
                Graphics.ExecuteCommandBuffer(_overlayCmd);

                
                Graphics.Blit(_overlayFoamHDR, _overlayFoamRT);
            }
            else
            {
                _overlayCmd.Clear();
                _overlayCmd.SetRenderTarget(_overlayFoamRT);
                _overlayCmd.ClearRenderTarget(false, true, new Color(0f, 0f, 0f, 0f));
                Graphics.ExecuteCommandBuffer(_overlayCmd);
            }

            
            if (bowOverlayScale > 0.01f && _shipStampCount > 0)
            {
                
                Texture2D sternBoilTex = NuclearOceanAssetLoader.SplashCeto ?? NuclearOceanAssetLoader.WaterCircleCeto;
                if ((object)sternBoilTex != null)
                {
                    int qCount = 0;
                    float simNow = WaveField.SimTime;
                    for (int i = 0; i < _shipStampCount; i++)
                    {
                        ref ShipHullState.ShipWaveStamp st = ref _shipStamps[i];
                        if (st.ForwardSpeed < 2.2f) continue;
                        float speedFrac = Mathf.Clamp01((st.ForwardSpeed - 2.0f) / 10f);
                        float bAlpha = speedFrac * 0.78f * foamMaster;
                        if (bAlpha < 0.02f) continue;

                        int bCount = st.BowCount > 0 ? st.BowCount : 1;
                        float hullBeam = bCount > 1 ? (st.HalfBeam / (bCount * 1.65f)) : st.HalfBeam;
                        float boilShift = -(st.HalfLength * 0.94f + hullBeam * 0.65f);
                        float baseW = hullBeam * 0.72f + 1.5f;
                        float baseL = hullBeam * 1.05f + 2.5f;
                        float cycleRate = Mathf.Lerp(0.60f, 1.25f, speedFrac);

                        for (int b = 0; b < bCount; b++)
                        {
                            float bx = b == 0 ? st.BowX0 : (b == 1 ? st.BowX1 : st.BowX2);
                            float spawnWx = st.GlobalX + st.FwdX * boilShift + st.RightX * bx + datumOrigin.x;
                            float spawnWz = st.GlobalZ + st.FwdZ * boilShift + st.RightZ * bx + datumOrigin.z;
                            if (!IsWithinOverlayRange(spawnWx, spawnWz, camPos, maxDistSq)) continue;

                            for (int phaseIdx = 0; phaseIdx < 2; phaseIdx++)
                            {
                                float t = (simNow * cycleRate + phaseIdx * 0.5f + b * 0.27f) % 1f;
                                
                                float fadeIn = Mathf.Clamp01(t * 5.0f);
                                float decay = (1f - t) * (1f - t);
                                float lifeAlpha = bAlpha * fadeIn * decay;
                                if (lifeAlpha < 0.02f) continue;

                                float expand = Mathf.Lerp(0.75f, 1.55f, t);
                                float driftBack = t * st.ForwardSpeed * 0.50f;
                                float px = spawnWx - st.FwdX * driftBack;
                                float pz = spawnWz - st.FwdZ * driftBack;

                                float spinRad = (phaseIdx == 0 ? 1f : -1f) * t * 2.2f + b * 0.9f;
                                float cs = Mathf.Cos(spinRad);
                                float sn = Mathf.Sin(spinRad);
                                float rx = st.RightX * cs - st.FwdX * sn;
                                float rz = st.RightZ * cs - st.FwdZ * sn;
                                float fx = st.RightX * sn + st.FwdX * cs;
                                float fz = st.RightZ * sn + st.FwdZ * cs;

                                byte aByte = (byte)Mathf.Clamp(Mathf.RoundToInt(lifeAlpha * 255f), 0, 255);
                                AppendOverlayQuad(
                                    ref qCount, px, pz, rx, rz, fx, fz,
                                    baseW * expand, baseL * expand, seaY,
                                    0f, 1f, 0f, 1f,
                                    new Color32(246, 252, 255, aByte));
                                anyDirect = true;
                            }
                        }
                    }
                    if (qCount > 0)
                    {
                        FlushOverlayBatch(_overlayBowMat, sternBoilTex, _overlayBowUsesBaseMap, qCount);
                    }
                }
            }

            
            if (NuclearOceanPlugin.IsDownwashOverlayEnabled && NuclearOceanOverlaySystem.ActiveDownwashCount > 0 && (object)NuclearOceanAssetLoader.HeliHover != null)
            {
                int n = NuclearOceanOverlaySystem.CopyActiveDownwashes(_dwStamps);
                int qCount = 0;
                for (int i = 0; i < n; i++)
                {
                    ref NuclearOceanOverlaySystem.DownwashStamp dw = ref _dwStamps[i];
                    float rad = dw.Radius * 1.65f;
                    float alpha = Mathf.Clamp01(dw.Strength * 0.75f * foamMaster);
                    if (alpha < 0.02f) continue;
                    float wx = dw.GlobalX + datumOrigin.x;
                    float wz = dw.GlobalZ + datumOrigin.z;
                    if (!IsWithinOverlayRange(wx, wz, camPos, maxDistSq)) continue;

                    float spin = WaveField.SimTime * 0.55f + i * 1.3f;
                    float cs = Mathf.Cos(spin);
                    float sn = Mathf.Sin(spin);
                    AppendOverlayQuad(
                        ref qCount, wx, wz, cs, sn, -sn, cs,
                        rad, rad, seaY,
                        0f, 1f, 0f, 1f,
                        new Color32(255, 255, 255, (byte)Mathf.Clamp(Mathf.RoundToInt(alpha * 255f), 0, 255)));
                    anyDirect = true;
                }
                if (qCount > 0)
                {
                    FlushOverlayBatch(_overlayBowMat, NuclearOceanAssetLoader.HeliHover, _overlayBowUsesBaseMap, qCount);
                }
            }

            
            if (activeExp > 0)
            {
                if ((object)NuclearOceanAssetLoader.WaterCircleCeto != null)
                {
                    int qCount = 0;
                    for (int i = 0; i < activeExp; i++)
                    {
                        ref NuclearOceanOverlaySystem.ExplosionRing er = ref _expStamps[i];
                        float rad = er.CurRadius * 1.15f;
                        float alpha = Mathf.Clamp01(er.CurFoam * 0.88f * foamMaster);
                        if (alpha < 0.02f || rad < 2f) continue;
                        float wx = er.GlobalX + datumOrigin.x;
                        float wz = er.GlobalZ + datumOrigin.z;
                        if (!IsWithinOverlayRange(wx, wz, camPos, maxDistSq)) continue;
                        AppendOverlayQuad(
                            ref qCount, wx, wz, 1f, 0f, 0f, 1f, rad, rad, seaY,
                            0f, 1f, 0f, 1f,
                            new Color32(255, 255, 255, (byte)Mathf.Clamp(Mathf.RoundToInt(alpha * 255f), 0, 255)));
                        anyDirect = true;
                    }
                    if (qCount > 0) FlushOverlayBatch(_overlayBowMat, NuclearOceanAssetLoader.WaterCircleCeto, _overlayBowUsesBaseMap, qCount);
                }
                if ((object)NuclearOceanAssetLoader.BlastAlphaCeto != null)
                {
                    int qCount = 0;
                    for (int i = 0; i < activeExp; i++)
                    {
                        ref NuclearOceanOverlaySystem.ExplosionRing er = ref _expStamps[i];
                        float rad = er.CurRadius * 0.72f;
                        float alpha = Mathf.Clamp01(er.CurFoam * (1f - er.NormAge) * 0.95f * foamMaster);
                        if (alpha < 0.02f || rad < 2f) continue;
                        float wx = er.GlobalX + datumOrigin.x;
                        float wz = er.GlobalZ + datumOrigin.z;
                        if (!IsWithinOverlayRange(wx, wz, camPos, maxDistSq)) continue;
                        AppendOverlayQuad(
                            ref qCount, wx, wz, 1f, 0f, 0f, 1f, rad, rad, seaY,
                            0f, 1f, 0f, 1f,
                            new Color32(219, 245, 252, (byte)Mathf.Clamp(Mathf.RoundToInt(alpha * 255f), 0, 255)));
                        anyDirect = true;
                    }
                    if (qCount > 0) FlushOverlayBatch(_overlayBowMat, NuclearOceanAssetLoader.BlastAlphaCeto, _overlayBowUsesBaseMap, qCount);
                }
                if ((object)NuclearOceanAssetLoader.WipeAlphaCeto != null)
                {
                    int qCount = 0;
                    for (int i = 0; i < activeExp; i++)
                    {
                        ref NuclearOceanOverlaySystem.ExplosionRing er = ref _expStamps[i];
                        float rad = er.CurRadius * 0.95f;
                        float alpha = Mathf.Clamp01(er.CurFoam * 0.50f * foamMaster);
                        if (alpha < 0.02f || rad < 2f) continue;
                        float wx = er.GlobalX + datumOrigin.x;
                        float wz = er.GlobalZ + datumOrigin.z;
                        if (!IsWithinOverlayRange(wx, wz, camPos, maxDistSq)) continue;
                        AppendOverlayQuad(
                            ref qCount, wx, wz, 1f, 0f, 0f, 1f, rad, rad, seaY,
                            0f, 1f, 0f, 1f,
                            new Color32(194, 240, 250, (byte)Mathf.Clamp(Mathf.RoundToInt(alpha * 255f), 0, 255)));
                        anyDirect = true;
                    }
                    if (qCount > 0) FlushOverlayBatch(_overlayBowMat, NuclearOceanAssetLoader.WipeAlphaCeto, _overlayBowUsesBaseMap, qCount);
                }
            }

            
            if (activeSplash > 0)
            {
                Texture2D splashTex = NuclearOceanAssetLoader.SplashCeto ?? NuclearOceanAssetLoader.WaterCircleCeto;
                if ((object)splashTex != null)
                {
                    int qCount = 0;
                    for (int i = 0; i < activeSplash; i++)
                    {
                        ref NuclearOceanOverlaySystem.SplashRing sp = ref _splashStamps[i];
                        float rad = sp.CurRadius * 1.25f;
                        float alpha = Mathf.Clamp01(sp.CurFoam * 0.85f * foamMaster);
                        if (alpha < 0.02f || rad < 1.5f) continue;
                        float wx = sp.GlobalX + datumOrigin.x;
                        float wz = sp.GlobalZ + datumOrigin.z;
                        if (!IsWithinOverlayRange(wx, wz, camPos, maxDistSq)) continue;
                        AppendOverlayQuad(
                            ref qCount, wx, wz, 1f, 0f, 0f, 1f, rad, rad, seaY,
                            0f, 1f, 0f, 1f,
                            new Color32(255, 255, 255, (byte)Mathf.Clamp(Mathf.RoundToInt(alpha * 255f), 0, 255)));
                        anyDirect = true;
                    }
                    if (qCount > 0) FlushOverlayBatch(_overlayBowMat, splashTex, _overlayBowUsesBaseMap, qCount);
                }
                if ((object)NuclearOceanAssetLoader.SplashWipe != null)
                {
                    int qCount = 0;
                    for (int i = 0; i < activeSplash; i++)
                    {
                        ref NuclearOceanOverlaySystem.SplashRing sp = ref _splashStamps[i];
                        float rad = sp.CurRadius * 0.90f;
                        float alpha = Mathf.Clamp01(sp.CurFoam * (1f - sp.NormAge) * 0.65f * foamMaster);
                        if (alpha < 0.02f || rad < 1.5f) continue;
                        float wx = sp.GlobalX + datumOrigin.x;
                        float wz = sp.GlobalZ + datumOrigin.z;
                        if (!IsWithinOverlayRange(wx, wz, camPos, maxDistSq)) continue;
                        AppendOverlayQuad(
                            ref qCount, wx, wz, 1f, 0f, 0f, 1f, rad, rad, seaY,
                            0f, 1f, 0f, 1f,
                            new Color32(204, 242, 250, (byte)Mathf.Clamp(Mathf.RoundToInt(alpha * 255f), 0, 255)));
                        anyDirect = true;
                    }
                    if (qCount > 0) FlushOverlayBatch(_overlayBowMat, NuclearOceanAssetLoader.SplashWipe, _overlayBowUsesBaseMap, qCount);
                }
            }

            Graphics.SetRenderTarget(prevRT);
            return anyWakeMask || anyDirect;
        }

        private void AppendOverlayQuad(
            ref int quadCount,
            float wx, float wz,
            float rightX, float rightZ,
            float fwdX, float fwdZ,
            float halfW, float halfL,
            float seaY,
            float uMin, float uMax, float vMin, float vMax,
            Color32 color)
        {
            if (quadCount >= MaxOverlayBatchQuads) return;
            float rx = rightX * halfW;
            float rz = rightZ * halfW;
            float fx = fwdX * halfL;
            float fz = fwdZ * halfL;

            int v = quadCount * 4;
            _ovVerts[v] = new Vector3(wx - rx - fx, seaY, wz - rz - fz);
            _ovVerts[v + 1] = new Vector3(wx + rx - fx, seaY, wz + rz - fz);
            _ovVerts[v + 2] = new Vector3(wx + rx + fx, seaY, wz + rz + fz);
            _ovVerts[v + 3] = new Vector3(wx - rx + fx, seaY, wz - rz + fz);

            _ovUVs[v] = new Vector2(uMin, vMin);
            _ovUVs[v + 1] = new Vector2(uMax, vMin);
            _ovUVs[v + 2] = new Vector2(uMax, vMax);
            _ovUVs[v + 3] = new Vector2(uMin, vMax);

            _ovColors[v] = color;
            _ovColors[v + 1] = color;
            _ovColors[v + 2] = color;
            _ovColors[v + 3] = color;
            quadCount++;
        }

        private void FlushOverlayBatch(Material mat, Texture2D tex, bool usesBaseMap, int quadCount)
        {
            FlushOverlayBatch(_overlayFoamRT, mat, tex, usesBaseMap, quadCount);
        }

        private void FlushOverlayBatch(RenderTexture targetRT, Material mat, Texture2D tex, bool usesBaseMap, int quadCount)
        {
            if (quadCount <= 0 || (object)targetRT == null || (object)mat == null || (object)tex == null) return;
            _overlayBatchMesh.SetVertices(_ovVerts);
            _overlayBatchMesh.SetUVs(0, _ovUVs);
            _overlayBatchMesh.SetColors(_ovColors);
            _overlayBatchMesh.SetSubMesh(
                0,
                new SubMeshDescriptor(0, quadCount * 6, MeshTopology.Triangles),
                MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices);

            SetMatTexture(mat, usesBaseMap, tex);
            _overlayCmd.Clear();
            _overlayCmd.SetRenderTarget(targetRT);
            _overlayCmd.SetViewProjectionMatrices(_ovViewMatrix, _ovGpuProjMatrix);
            _overlayCmd.DrawMesh(_overlayBatchMesh, Matrix4x4.identity, mat, 0, 0);
            Graphics.ExecuteCommandBuffer(_overlayCmd);
        }

        private static bool IsWithinOverlayRange(float wx, float wz, Vector3 camPos, float maxDistSq)
        {
            float dx = wx - camPos.x;
            float dz = wz - camPos.z;
            return (dx * dx + dz * dz) <= maxDistSq;
        }

        private void OnDestroy()
        {
            RenderPipelineManager.beginCameraRendering -= OnBeginCameraRendering;

            _inlandWater?.Dispose();
            _inlandWater = null;
            _oceanVisSurface?.Dispose();
            _oceanVisSurface = null;
            _inlandFloodRenderers.Clear();

            SetVanillaWaterHidden(false);
            _suppressedRenderers.Clear();

            _planarReflection?.Dispose();
            _planarReflection = null;

            _splashPlumes?.Dispose();
            _splashPlumes = null;

            NuclearOceanFoamTranslator.Reset();

            if ((object)_overlayFoamHDR != null)
            {
                _overlayFoamHDR.Release();
                Destroy(_overlayFoamHDR);
                _overlayFoamHDR = null;
            }

            if ((object)_overlayFoamRT != null)
            {
                _overlayFoamRT.Release();
                Destroy(_overlayFoamRT);
                _overlayFoamRT = null;
            }

            if (_overlayCmd != null)
            {
                _overlayCmd.Release();
                _overlayCmd = null;
            }

            DestroySafe(ref _oceanMat);
            DestroySafe(ref _reflMat);
            DestroySafe(ref _foamMat);
            DestroySafe(ref _overlayFoamMat);
            DestroySafe(ref _overlayMaskAddMat);
            DestroySafe(ref _overlayMultiplyMat);
            DestroySafe(ref _overlayBowMat);

            DestroySafe(ref _oceanMesh);
            DestroySafe(ref _reflMesh);
            DestroySafe(ref _foamMesh);
            DestroySafe(ref _overlayFoamMesh);
            DestroySafe(ref _overlayBatchMesh);
            DestroySafe(ref _overlayModMesh);

            DestroySafe(ref _chopNormalTex);
            DestroySafe(ref _capillaryNormalTex);
        }

        private static void DestroySafe<T>(ref T obj) where T : UnityEngine.Object
        {
            if ((object)obj != null && (UnityEngine.Object)obj != null)
            {
                Destroy(obj);
                obj = null;
            }
        }
    }
}
