using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using HarmonyLib;
using NuclearOcean.NuclearOceanFoam;
using UnityEngine;
using UnityEngine.Rendering;
namespace NuclearOcean;
[DefaultExecutionOrder(32000)]
internal sealed class NuclearOceanRenderer : MonoBehaviour
{
	private const int MaxShipStamps = 12;
	private const int MaxRingStamps = 24;
	private const int StripRows = 16;
	private const float RotCos37 = 0.7986355f;
	private const float RotSin37 = 0.6018150f;
	internal const MeshUpdateFlags FastMeshUpdateFlags = MeshUpdateFlags.DontValidateIndices
		| MeshUpdateFlags.DontResetBoneBounds
		| MeshUpdateFlags.DontNotifyMeshUsers
		| MeshUpdateFlags.DontRecalculateBounds;
	internal static readonly Bounds HugeBounds = new Bounds(Vector3.zero, new Vector3(200000f, 10000f, 200000f));
	private static readonly int PropBaseMap = Shader.PropertyToID("_BaseMap");
	private static readonly int PropMainTex = Shader.PropertyToID("_MainTex");
	private static readonly int PropBaseColor = Shader.PropertyToID("_BaseColor");
	private static readonly int PropColor = Shader.PropertyToID("_Color");
	private static readonly int PropSmoothness = Shader.PropertyToID("_Smoothness");
	private static readonly int PropMetallic = Shader.PropertyToID("_Metallic");
	private static readonly Color OceanBaseColor = new Color(0.92f, 0.98f, 1.0f, 1f);
	private static readonly AccessTools.FieldRef<Dam, Renderer> DamFloodRendererRef =
		AccessTools.FieldRefAccess<Dam, Renderer>("floodRenderer");
	private static readonly Dictionary<Transform, NuclearOceanRenderer> Instances = new Dictionary<Transform, NuclearOceanRenderer>();
	[Flags]
	private enum WaterKind { None = 0, Lake = 1, Flood = 2, Ocean = 4, Surf = 8 }
	private sealed class Layer
	{
		public MeshRenderer Renderer;
		public MeshFilter Filter;
		public Mesh Mesh;
		public Material Material;
		public bool UsesBaseMap;
	}
	private struct GridParams
	{
		public Matrix4x4 MainVP, ReflVP;
		public Vector3 CamPos, Origin, Datum;
		public Color FoamColor;
		public Color32 Refl, Foam;
		public float SeaY, CamAlt, NormalStrength, FoamMaster, ReflMaster, ReflDistort, FresnelPower, MinFresnel;
		public float InvGrid2, InvFoamTile, ScrollU, ScrollV, WindX, WindZ, SeaState, SimTime, RoughRelax, HqRadius;
		public float FogDensity, FogStart, FogInvSpan;
		public FogMode FogMode;
		public int FastPowMode;
		public bool FogEnabled, WantWaves, ShowFoam, HasRefl, HasOverlay, HasShips, HasTracks;
		public Rect Ships, Tracks;
	}
	private readonly HashSet<MeshRenderer> _suppressed = new HashSet<MeshRenderer>();
	private readonly CetoProjection _projection = new CetoProjection();
	private readonly WaterVisibility _waterVisibility = new WaterVisibility();
	private readonly ShipHullState.ShipWaveStamp[] _ships = new ShipHullState.ShipWaveStamp[MaxShipStamps];
	private readonly NuclearOceanOverlaySystem.ExplosionRing[] _explosions = new NuclearOceanOverlaySystem.ExplosionRing[MaxRingStamps];
	private readonly NuclearOceanOverlaySystem.SplashRing[] _splashes = new NuclearOceanOverlaySystem.SplashRing[MaxRingStamps];
	private Transform _waterPlane;
	private GameObject _levelOcean;
	private Material _vanillaWaterMat;
	private Camera _mainCamera;
	private bool _wantWaves, _wantRefl, _hasReflFrame, _insideRender, _vanillaHidden;
	private bool _needsRescan = true;
	private float _followupRescanTime = -1f;
	private Layer _ocean, _refl, _foam, _overlay;
	private Texture2D _chopNormalTex, _capillaryNormalTex;
	private NuclearOceanPlanarReflection _planarReflection;
	private InlandWaterSurface _inlandWater;
	private OceanVisSurface _oceanVisSurface;
	private OverlayFoamMap _overlayMap;
	private NuclearOceanSplashPlumeRenderer _splashPlumes;
	private float _lastSmoothness = -1f, _lastMetallic = -1f;
	private Color _lastBaseColor = new Color(-1f, -1f, -1f, -1f);
	private int _lastEnvOff = -1;
	private float _lastFoamTime = -1f;
	private int _builtQuality = -1, _builtW = -1, _builtH = -1;
	private int _cols, _rows, _shipCount;
	private float[] _axisU, _borderSignX, _borderSqX, _axisV, _borderSignY, _borderSqY;
	private Vector3[] _verts, _normals;
	private Vector2[] _oceanUVs, _reflUVs, _foamUVs, _overlayUVs;
	private Color32[] _oceanColors, _reflColors, _foamColors, _overlayColors;
	private GridParams _grid;
	private Action<int> _stripAction;
	internal static void NotifyMapLoaded()
	{
		ShallowDepthField.NotifyMapLoaded();
		RequestRescan(1.5f); 
	}
	internal static void NotifyDamFloodStarted() => RequestRescan(0.5f);
	private static void RequestRescan(float followupDelay)
	{
		foreach (NuclearOceanRenderer inst in Instances.Values)
		{
			if (inst == null) continue;
			inst._needsRescan = true;
			inst._followupRescanTime = Time.time + followupDelay;
		}
	}
	internal static void DestroyAll()
	{
		foreach (NuclearOceanRenderer inst in Instances.Values)
			if (inst != null) Destroy(inst.gameObject);
		Instances.Clear();
	}
	internal static void OnUpdateWaterPlane(Transform waterPlane, GameObject levelOcean, Material waterMaterial, Camera mainCamera)
	{
		if (waterPlane == null) return;
		bool wantWaves = NuclearOceanPlugin.IsEnabled && NuclearOceanPlugin.IsVisualWavesEnabled;
		bool wantRefl = NuclearOceanPlugin.IsEnabled && NuclearOceanPlugin.IsReflectionsEnabled;
		if (!Instances.TryGetValue(waterPlane, out NuclearOceanRenderer renderer) || renderer == null)
		{
			if (!wantWaves && !wantRefl) return;
			GameObject go = new GameObject("NuclearOceanOceanRoot") { layer = PhysicsLayers.Water };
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
		_stripAction = EvaluateStrip;
		_chopNormalTex = CreateNormalMap("SP_FftChopNormal");
		_capillaryNormalTex = CreateNormalMap("SP_FftCapillaryNormal");
		_ocean = CreateLayer(gameObject, CreateOceanMaterial(), false);
		_ocean.Renderer.receiveShadows = true;
		if (_ocean.Material == null) _ocean.Renderer.sharedMaterial = waterMaterial;
		_refl = CreateLayer("NuclearOceanPlanarReflection", "SP_PlanarReflectionMat", 2015);
		_foam = CreateLayer("NuclearOceanWaterFoam", "SP_WaterFoamTileMat", 2020);
		SetMatTexture(_foam.Material, _foam.UsesBaseMap, NuclearOceanAssetLoader.SeamlessWaterFoamTile ?? NuclearOceanAssetLoader.WaterFoam);
		_overlay = CreateLayer("NuclearOceanOverlayFoam", "SP_CetoOverlayFoamMat", 2025);
		if (_overlay.Material != null) 
			SetBlend(_overlay.Material, BlendMode.One, BlendMode.OneMinusSrcAlpha, BlendMode.One, BlendMode.OneMinusSrcAlpha);
		_planarReflection = new NuclearOceanPlanarReflection();
		_inlandWater = new InlandWaterSurface();
		_oceanVisSurface = new OceanVisSurface();
		_overlayMap = new OverlayFoamMap(_overlay.Material, _overlay.UsesBaseMap);
		_splashPlumes = new NuclearOceanSplashPlumeRenderer(transform);
		SyncLocalTransform();
		BuildMeshes(NuclearOceanPlugin.OceanDetailValue, Mathf.Max(Screen.width, 1280), Mathf.Max(Screen.height, 720));
		SetLayers(false, false, false, false);
		RenderPipelineManager.beginCameraRendering += OnBeginCameraRendering;
	}
	private static Texture2D CreateNormalMap(string name) =>
		new Texture2D(WaveField.FftGridSize, WaveField.FftGridSize, TextureFormat.RGBA32, mipChain: true, linear: true)
		{
			name = name,
			wrapMode = TextureWrapMode.Repeat,
			filterMode = FilterMode.Trilinear,
			anisoLevel = 8,
			hideFlags = HideFlags.HideAndDontSave
		};
	private Layer CreateLayer(string name, string matName, int queue)
	{
		GameObject go = new GameObject(name) { layer = PhysicsLayers.Water };
		go.transform.SetParent(transform, worldPositionStays: false);
		return CreateLayer(go, CreateTransparentUnlitMaterial(matName, queue, out bool usesBaseMap), usesBaseMap);
	}
	private static Layer CreateLayer(GameObject go, Material mat, bool usesBaseMap)
	{
		Layer layer = new Layer
		{
			Filter = go.AddComponent<MeshFilter>(),
			Renderer = go.AddComponent<MeshRenderer>(),
			Material = mat,
			UsesBaseMap = usesBaseMap
		};
		layer.Renderer.shadowCastingMode = ShadowCastingMode.Off;
		layer.Renderer.receiveShadows = false;
		if (mat != null) layer.Renderer.sharedMaterial = mat;
		return layer;
	}
	private Material CreateOceanMaterial()
	{
		Shader shader = Shader.Find("Universal Render Pipeline/Particles/Lit")
			?? Shader.Find("Universal Render Pipeline/Lit")
			?? Shader.Find("Universal Render Pipeline/Simple Lit")
			?? Shader.Find("Standard");
		if (shader == null) return null;
		Material mat = new Material(shader) { name = "SP_OceanSurfaceLitMat", hideFlags = HideFlags.HideAndDontSave, renderQueue = 2010 };
		SetMatTexture(mat, mat.HasProperty(PropBaseMap), NuclearOceanAssetLoader.DeepOceanAlbedo);
		mat.SetColor(mat.HasProperty(PropBaseColor) ? PropBaseColor : PropColor, OceanBaseColor);
		if (mat.HasProperty("_BumpMap"))
		{
			mat.SetTexture("_BumpMap", _chopNormalTex);
			mat.EnableKeyword("_NORMALMAP");
		}
		SetFloat(mat, "_BumpScale", 1.05f);
		if (mat.HasProperty("_DetailNormalMap"))
		{
			Vector2 tiling = new Vector2(6.94f, 6.94f);
			mat.SetTexture("_DetailNormalMap", _capillaryNormalTex);
			mat.SetTextureScale("_DetailNormalMap", tiling);
			if (mat.HasProperty("_DetailAlbedoMap")) mat.SetTextureScale("_DetailAlbedoMap", tiling);
			SetFloat(mat, "_DetailNormalMapScale", 0.88f);
			mat.EnableKeyword("_DETAIL_MULX2");
		}
		SetFloat(mat, "_Smoothness", 0.84f);
		SetFloat(mat, "_Metallic", 0.04f);
		SetFloat(mat, "_Surface", 1f);
		SetFloat(mat, "_Blend", 0f);
		SetInt(mat, "_SrcBlend", (int)BlendMode.SrcAlpha);
		SetInt(mat, "_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
		SetInt(mat, "_ZWrite", 1);
		mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
		return mat;
	}
	internal static Material CreateTransparentUnlitMaterial(string matName, int renderQueue, out bool usesBaseMap)
	{
		usesBaseMap = false;
		Shader shader = Shader.Find("Universal Render Pipeline/Particles/Unlit")
			?? Shader.Find("Universal Render Pipeline/Unlit")
			?? Shader.Find("Sprites/Default");
		if (shader == null) return null;
		Material mat = new Material(shader) { name = matName, hideFlags = HideFlags.HideAndDontSave };
		usesBaseMap = mat.HasProperty(PropBaseMap);
		SetFloat(mat, "_Surface", 1f);
		SetFloat(mat, "_Blend", 0f);
		SetInt(mat, "_SrcBlend", (int)BlendMode.SrcAlpha);
		SetInt(mat, "_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
		SetInt(mat, "_ZWrite", 0);
		SetInt(mat, "_ZTest", (int)CompareFunction.LessEqual);
		SetInt(mat, "_Cull", (int)CullMode.Back);
		SetFloat(mat, "_ColorMode", 0f);
		if (mat.HasProperty(PropBaseColor)) mat.SetColor(PropBaseColor, Color.white);
		if (mat.HasProperty(PropColor)) mat.SetColor(PropColor, Color.white);
		mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
		mat.DisableKeyword("_ALPHAPREMULTIPLY_ON");
		mat.renderQueue = renderQueue;
		return mat;
	}
	internal static void SetBlend(Material mat, BlendMode src, BlendMode dst, BlendMode srcAlpha, BlendMode dstAlpha)
	{
		SetInt(mat, "_SrcBlend", (int)src);
		SetInt(mat, "_DstBlend", (int)dst);
		SetInt(mat, "_SrcBlendAlpha", (int)srcAlpha);
		SetInt(mat, "_DstBlendAlpha", (int)dstAlpha);
	}
	private static void SetFloat(Material mat, string prop, float value)
	{
		if (mat.HasProperty(prop)) mat.SetFloat(prop, value);
	}
	private static void SetInt(Material mat, string prop, int value)
	{
		if (mat.HasProperty(prop)) mat.SetInt(prop, value);
	}
	internal static void SetMatTexture(Material mat, bool usesBaseMap, Texture tex)
	{
		if (mat != null && tex != null) mat.SetTexture(usesBaseMap ? PropBaseMap : PropMainTex, tex);
	}
	internal static byte ToByte(float v) => (byte)Mathf.Clamp(Mathf.RoundToInt(v * 255f), 0, 255);
	private static Color32 ToTint(Color c) => new Color32(ToByte(c.r), ToByte(c.g), ToByte(c.b), 0);
	internal static bool IsLakeMaterial(Material mat) => (Classify(mat) & WaterKind.Lake) != 0;
	private static WaterKind Classify(Material mat)
	{
		if (mat == null) return WaterKind.None;
		string name = mat.name;
		WaterKind kind = Named(name, "Water_lake") ? WaterKind.Lake
			: Named(name, "FloodWater") ? WaterKind.Flood
			: Named(name, "Surf") ? WaterKind.Surf
			: Named(name, "WaterMat") || Named(name, "OceanUnderlay") ? WaterKind.Ocean
			: WaterKind.None;
		Shader shader = mat.shader;
		return shader == null ? kind : kind | shader.name switch
		{
			"Shader Graphs/Lake" => WaterKind.Lake,
			"Shader Graphs/FloodWater5" => WaterKind.Flood,
			"Shader Graphs/surf" => WaterKind.Surf,
			"Shader Graphs/WaterSurface" => WaterKind.Ocean,
			_ => WaterKind.None
		};
	}
	private static bool Named(string name, string id) =>
		name.StartsWith(id, StringComparison.Ordinal) && (name.Length == id.Length || name[id.Length] == ' ');
	private void RescanVanillaWater()
	{
		_needsRescan = false;
		_suppressed.Clear();
		_inlandWater.Clear();
		SuppressChildren(_waterPlane);
		if (_levelOcean != null) SuppressChildren(_levelOcean.transform);
		float seaY = Datum.LocalSeaY;
		int surfCount = 0;
		Dictionary<Material, WaterKind> kinds = new Dictionary<Material, WaterKind>(512);
		List<Material> mats = new List<Material>(8);
		foreach (MeshRenderer mr in FindObjectsByType<MeshRenderer>(FindObjectsInactive.Include, FindObjectsSortMode.None))
		{
			WaterKind kind = WaterKind.None;
			mr.GetSharedMaterials(mats);
			for (int m = 0; m < mats.Count; m++)
			{
				Material mat = mats[m];
				if (mat == null) continue;
				if (!kinds.TryGetValue(mat, out WaterKind k))
					kinds[mat] = k = Classify(mat) | (ReferenceEquals(mat, _vanillaWaterMat) ? WaterKind.Ocean : WaterKind.None);
				kind |= k;
			}
			if (kind == WaterKind.None)
			{
				string name = mr.gameObject.name;
				if (name != "oceanPlane" && name != "oceanUnderlay") continue;
			}
			if (mr.transform.IsChildOf(transform)) continue;
			if ((kind & WaterKind.Lake) != 0)
			{
				Bounds bounds = mr.bounds;
				if (bounds.size.sqrMagnitude > 0.01f && bounds.max.y <= seaY + 3.5f) _suppressed.Add(mr);
				else _inlandWater.RegisterFromRescan(mr);
				continue;
			}
			if ((kind & WaterKind.Flood) != 0
				|| mr.GetComponent<WaterBlock>() != null || mr.GetComponentInParent<WaterBlock>() != null
				|| mr.GetComponentInParent<Dam>() != null) continue;
			if ((kind & WaterKind.Surf) != 0) surfCount++;
			else if (kind == WaterKind.Ocean && IsElevated(mr, seaY)) continue;
			_suppressed.Add(mr);
		}
		foreach (Dam dam in FindObjectsByType<Dam>(FindObjectsInactive.Include, FindObjectsSortMode.None))
			if (DamFloodRendererRef(dam) is MeshRenderer flood) _suppressed.Remove(flood);
		_inlandWater.SetBlockCountFromRescan(SceneSingleton<WaterManager>.i != null ? WaterManager.GetWaterBlocks().waterBlocks.Length : 0);
		if (NuclearOceanPlugin.IsDebugLogging)
			NuclearOceanPlugin.Log?.LogInfo($"[NuclearOceanRenderer] Suppressed {_suppressed.Count} vanilla water renderers ({surfCount} surf beaches), wrapped {_inlandWater.EntryCount} inland surfaces");
	}
	private static bool IsElevated(MeshRenderer mr, float seaY)
	{
		string name = mr.gameObject.name;
		if (name == "oceanPlane" || name == "oceanUnderlay") return false;
		Bounds bounds = mr.bounds;
		return bounds.size.sqrMagnitude > 0.01f && Mathf.Abs(bounds.center.y - seaY) >= 25f;
	}
	private void SuppressChildren(Transform root)
	{
		if (root == null) return;
		foreach (MeshRenderer mr in root.GetComponentsInChildren<MeshRenderer>(includeInactive: true))
			if (!mr.transform.IsChildOf(transform)) _suppressed.Add(mr);
	}
	private void SetVanillaWaterHidden(bool hide)
	{
		if (OceanVisSurface.ShouldBeActive) hide = false;
		if (_followupRescanTime > 0f && Time.time >= _followupRescanTime)
		{
			_followupRescanTime = -1f;
			_needsRescan = true;
		}
		bool changed = _needsRescan || _vanillaHidden != hide;
		if (_needsRescan) RescanVanillaWater();
		_vanillaHidden = hide;
		if (!changed && !hide) return;
		foreach (MeshRenderer mr in _suppressed)
			if (mr != null && mr.enabled == hide) mr.enabled = !hide;
	}
	private void SetLayers(bool ocean, bool refl, bool foam, bool overlay)
	{
		_ocean.Renderer.enabled = ocean;
		_refl.Renderer.enabled = refl;
		_foam.Renderer.enabled = foam;
		_overlay.Renderer.enabled = overlay;
	}
	private void SyncLocalTransform()
	{
		Vector3 s = _waterPlane.lossyScale;
		transform.localPosition = Vector3.zero;
		transform.localRotation = Quaternion.Inverse(_waterPlane.rotation);
		transform.localScale = new Vector3(Inverse(s.x), Inverse(s.y), Inverse(s.z));
	}
	private static float Inverse(float v) => Mathf.Abs(v) > 1e-5f ? 1f / v : 1f;
	private void BuildMeshes(int quality, int screenW, int screenH)
	{
		_builtQuality = quality;
		_builtW = screenW;
		_builtH = screenH;
		int maxCols = Mathf.Max(screenW, 65), maxRows = Mathf.Max(screenH, 49);
		float fraction = Mathf.Clamp(quality, 1, 4) * 0.25f;
		_cols = Mathf.Clamp(Mathf.RoundToInt(maxCols * fraction), 65, maxCols);
		_rows = Mathf.Clamp(Mathf.RoundToInt(maxRows * fraction), 49, maxRows);
		CetoProjection.BuildGridAxisSamples(_cols, out _axisU, out _borderSignX, out _borderSqX);
		CetoProjection.BuildGridAxisSamples(_rows, out _axisV, out _borderSignY, out _borderSqY);
		int count = _cols * _rows;
		_verts = new Vector3[count];
		_normals = new Vector3[count];
		_oceanUVs = new Vector2[count];
		_reflUVs = new Vector2[count];
		_foamUVs = new Vector2[count];
		_overlayUVs = new Vector2[count];
		_oceanColors = new Color32[count];
		_reflColors = new Color32[count];
		_foamColors = new Color32[count];
		_overlayColors = new Color32[count];
		int[] tris = BuildGridTriangles(_cols - 1, _rows - 1);
		RebuildMesh(_ocean, "SP_OceanMesh", tris);
		RebuildMesh(_refl, "SP_ReflMesh", tris);
		RebuildMesh(_foam, "SP_FoamMesh", tris);
		RebuildMesh(_overlay, "SP_OverlayFoamMesh", tris);
	}
	private void RebuildMesh(Layer layer, string name, int[] tris)
	{
		DestroySafe(ref layer.Mesh);
		Mesh mesh = new Mesh { name = name, indexFormat = _verts.Length > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
		mesh.MarkDynamic();
		mesh.vertices = _verts;
		mesh.triangles = tris;
		mesh.bounds = HugeBounds;
		layer.Mesh = layer.Filter.sharedMesh = mesh;
	}
	internal static int[] BuildGridTriangles(int cellsX, int cellsZ)
	{
		int cols = cellsX + 1, t = 0;
		int[] tris = new int[cellsX * cellsZ * 6];
		for (int z = 0; z < cellsZ; z++)
		{
			for (int x = 0; x < cellsX; x++)
			{
				int v00 = z * cols + x, v10 = v00 + 1, v01 = v00 + cols, v11 = v01 + 1;
				tris[t++] = v00; tris[t++] = v01; tris[t++] = v10;
				tris[t++] = v10; tris[t++] = v01; tris[t++] = v11;
			}
		}
		return tris;
	}
	private void Tick(GameObject levelOcean, Material waterMaterial, Camera mainCamera, bool wantWaves, bool wantRefl)
	{
		if ((object)levelOcean != null) _levelOcean = levelOcean;
		if ((object)waterMaterial != null) _vanillaWaterMat = waterMaterial;
		if (mainCamera != null) _mainCamera = mainCamera;
		_wantWaves = wantWaves;
		_wantRefl = wantRefl;
		bool off = !wantWaves && !wantRefl;
		if (off || !OceanVisSurface.ShouldBeActive) _oceanVisSurface.Hide();
		if (off) _inlandWater.HideWrappersAndRestoreVanilla();
		if (off || OceanVisSurface.ShouldBeActive)
		{
			_hasReflFrame = false;
			SetVanillaWaterHidden(false);
			SetLayers(false, false, false, false);
			_splashPlumes.HideAll();
			NuclearOceanFoamTranslator.Reset();
			return;
		}
		SetVanillaWaterHidden(NuclearOceanPlugin.IsSuppressVanillaOcean && wantWaves);
	}
	private void LateUpdate()
	{
		RenderReflectionCameras();
		if (!NuclearOceanPlugin.IsTsunamiEnabled) return;
		if (_mainCamera != null) TsunamiSpray.Update(_mainCamera);
		TsunamiAftermath.Update();
	}
	private void RenderReflectionCameras()
	{
		_hasReflFrame = false;
		Camera cam = _mainCamera != null ? _mainCamera : Camera.main;
		if (cam == null) return;
		float seaY = Datum.LocalSeaY;
		if (NuclearOceanPlugin.IsReflectionsEnabled)
		{
			_waterVisibility.Update(cam, seaY, true, _wantWaves ? _inlandWater : null);
			NuclearOceanPlanarReflection.LogPerf(_waterVisibility.Targets[0]);
		}
		if (OceanVisSurface.ShouldBeActive)
		{
			_oceanVisSurface.RenderReflections(cam, _waterVisibility.HasSea);
		}
		else
		{
			if (!_wantRefl || _refl.Material == null) return;
			if (cam.transform.position.y > seaY + 0.2f)
			{
				_hasReflFrame = _planarReflection.Render(cam, new WaterSheet(new Vector3(0f, seaY, 0f), Vector3.up));
				if (_hasReflFrame) SetMatTexture(_refl.Material, _refl.UsesBaseMap, _planarReflection.ReflectionTexture);
			}
		}
		if (_wantWaves) _inlandWater.RenderReflections(cam, _waterVisibility.Targets);
	}
	private void OnBeginCameraRendering(ScriptableRenderContext ctx, Camera cam)
	{
		if (_insideRender || (!_wantWaves && !_wantRefl) || cam == null || _waterPlane == null) return;
		if (!ReferenceEquals(cam, _mainCamera) && (cam.cameraType != CameraType.Game || !cam.CompareTag("MainCamera"))) return;
		_insideRender = true;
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
			_insideRender = false;
		}
	}
	private void RenderForCamera(Camera cam)
	{
		int camW = Mathf.Max(cam.pixelWidth, 640), camH = Mathf.Max(cam.pixelHeight, 360);
		int detail = NuclearOceanPlugin.OceanDetailValue;
		if (_builtQuality != detail || _builtW != camW || _builtH != camH) BuildMeshes(detail, camW, camH);
		SyncLocalTransform();
		SetVanillaWaterHidden(NuclearOceanPlugin.IsSuppressVanillaOcean && _wantWaves);
		float seaY = Datum.LocalSeaY;
		Vector3 datum = Datum.originPosition, camPos = cam.transform.position;
		float shadowDistance = Mathf.Clamp(PlayerSettings.graphics.ShadowDistance, 500f, 15000f);
		ShallowDepthField.EnsureSynced(camPos, datum, seaY, shadowDistance);
		WaveField.EnsureUpdatedForVisualFrame();
		LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
		float storm = level != null ? Mathf.Clamp01((level.conditions - 0.50f) * 2.0f) : 0f;
		NuclearOceanAssetLoader.SampleOceanLighting(SunElevationDeg(level), out Color reflTint, out float reflIntensity, out Color foamColor);
		if (_wantWaves && _ocean.Material != null) UpdateOceanMaterial(storm);
		if (_wantWaves && _inlandWater.UpdateAndPrepare(cam, camPos, reflTint, reflIntensity, storm)) _needsRescan = true;
		if (OceanVisSurface.ShouldBeActive)
		{
			_oceanVisSurface.UpdateAndPrepare(cam, camPos, reflTint, reflIntensity, storm);
			SetLayers(false, false, false, false);
			return;
		}
		float normalStrength = 1f / Mathf.Clamp(NuclearOceanPlugin.WaveSmoothingValue, 1f, 6f);
		if (_wantWaves) WaveField.UploadFftNormalMaps(_chopNormalTex, _capillaryNormalTex, normalStrength);
		_shipCount = ShipHullState.CollectWaveStamps(camPos, datum, _ships);
		ShipHullState.BuildVisibleWakeTracks(WaveField.SimTime, camPos, datum);
		bool showFoam = _wantWaves && NuclearOceanPlugin.FoamIntensityValue > 0.01f;
		FeedShipFoam(showFoam, datum, seaY, foamColor);
		int explosionCount = NuclearOceanOverlaySystem.ActiveExplosionCount > 0 ? NuclearOceanOverlaySystem.CopyActiveExplosions(_explosions) : 0;
		int splashCount = NuclearOceanOverlaySystem.ActiveSplashCount > 0 ? NuclearOceanOverlaySystem.CopyActiveSplashes(_splashes) : 0;
		bool hasOverlay = showFoam && _overlayMap.Render(cam, camPos, seaY, datum, _ships, _shipCount, _explosions, explosionCount, _splashes, splashCount);
		bool hasRefl = _wantRefl && _hasReflFrame && camPos.y - seaY > 0.2f && _planarReflection.HasValidFrame && _refl.Material != null;
		bool visible = _projection.UpdateProjection(cam, seaY, WaveField.MaxDisplacementY);
		if (visible)
		{
			SetGridParams(cam, camPos, datum, seaY, shadowDistance, storm, normalStrength, hasRefl, hasOverlay, reflTint, reflIntensity, foamColor);
			EvaluateGrid();
		}
		SetLayers(visible && _wantWaves, visible && hasRefl, visible && showFoam, visible && hasOverlay);
		_splashPlumes.Update(cam, _waterPlane.position, datum, foamColor, _explosions, explosionCount, _splashes, splashCount, _wantWaves);
	}
	private void UpdateOceanMaterial(float storm)
	{
		Material mat = _ocean.Material;
		float smoothness = Mathf.Clamp01(1f - NuclearOceanPlugin.SpecularRoughnessValue * 0.8f) * (1f - storm * 0.78f);
		if (Mathf.Abs(smoothness - _lastSmoothness) > 0.002f) mat.SetFloat(PropSmoothness, _lastSmoothness = smoothness);
		float metallic = Mathf.Clamp(NuclearOceanPlugin.SpecularIntensityValue * 0.4f, 0f, 0.4f) * (1f - storm * 0.80f);
		if (Mathf.Abs(metallic - _lastMetallic) > 0.002f) mat.SetFloat(PropMetallic, _lastMetallic = metallic);
		Color color = Color.Lerp(OceanBaseColor, RenderSettings.fogColor * 0.25f, storm * 0.88f);
		color.a = 1f;
		if (Mathf.Abs(color.r - _lastBaseColor.r) > 0.003f || Mathf.Abs(color.g - _lastBaseColor.g) > 0.003f || Mathf.Abs(color.b - _lastBaseColor.b) > 0.003f)
			mat.SetColor(mat.HasProperty(PropBaseColor) ? PropBaseColor : PropColor, _lastBaseColor = color);
		int envOff = storm > 0.30f ? 1 : 0;
		if (envOff == _lastEnvOff) return;
		_lastEnvOff = envOff;
		if (envOff == 1) mat.EnableKeyword("_ENVIRONMENTREFLECTIONS_OFF");
		else mat.DisableKeyword("_ENVIRONMENTREFLECTIONS_OFF");
	}
	private void FeedShipFoam(bool showFoam, Vector3 datum, float seaY, Color foamColor)
	{
		float now = WaveField.SimTime;
		float dt = _lastFoamTime < 0f ? 0f : Mathf.Clamp(now - _lastFoamTime, 0f, 0.1f);
		_lastFoamTime = now;
		bool trails = showFoam && (NuclearOceanPlugin.SternFoamAlphaValue > 0.01f || NuclearOceanPlugin.HullFoamAlphaValue > 0.01f);
		bool spray = showFoam && NuclearOceanPlugin.OverlayFoamMaxAlphaValue > 0.01f;
		NuclearOceanFoamTranslator.BeginVisualFrame(now);
		for (int i = 0; i < _shipCount; i++)
		{
			ref ShipHullState.ShipWaveStamp st = ref _ships[i];
			Ship ship = st.ShipRef;
			if (ship == null) continue;
			ShipHullState hull = ShipHullState.GetOrCreate(ship);
			NuclearOceanFoamTranslator.FeedShip(
				ship.GetInstanceID(), ship.transform, datum, seaY,
				st.HullCenterLocalX, st.HullCenterLocalZ, st.HalfLength, st.HalfBeam,
				st.DisplacementScale, st.ForwardSpeed, foamColor, dt, trails, spray,
				hull.BowLocalOffsets, hull.BowCount, hull.SternLocalOffsets, hull.SternCount);
		}
		NuclearOceanFoamTranslator.EndVisualFrame(dt);
	}
	private static float SunElevationDeg(LevelInfo level) =>
		level != null && level.sun != null
			? Mathf.Asin(Mathf.Clamp(-level.sun.transform.forward.y, -1f, 1f)) * Mathf.Rad2Deg
			: 25f;
	private void SetGridParams(
		Camera cam, Vector3 camPos, Vector3 datum, float seaY, float shadowDistance, float storm, float normalStrength,
		bool hasRefl, bool hasOverlay, Color reflTint, float reflIntensity, Color foamColor)
	{
		Matrix4x4 mainVP = cam.projectionMatrix * cam.worldToCameraMatrix;
		float foamScale = Mathf.Max(NuclearOceanPlugin.FoamTex0ScaleValue, 0.05f);
		float scroll = WaveField.SimTime * NuclearOceanPlugin.FoamTex0ScrollSpeedValue / foamScale;
		float foamMaster = NuclearOceanPlugin.FoamIntensityNorm;
		Vector2 wind = WaveField.WindDirectionXZ;
		_grid = new GridParams
		{
			MainVP = mainVP,
			ReflVP = hasRefl ? _planarReflection.LastReflVP : mainVP,
			CamPos = camPos,
			Origin = _waterPlane.position,
			Datum = datum,
			FoamColor = foamColor,
			Refl = ToTint(reflTint),
			Foam = ToTint(foamColor),
			SeaY = seaY,
			CamAlt = Mathf.Max(camPos.y - seaY, 0.25f),
			NormalStrength = normalStrength,
			FoamMaster = foamMaster,
			ReflMaster = NuclearOceanPlugin.ReflectionIntensityValue * (reflIntensity / 0.75f) * (1f - storm * 0.72f),
			ReflDistort = NuclearOceanPlugin.ReflectionDistortionValue / 2.5f * 0.0042f,
			FresnelPower = NuclearOceanPlugin.FresnelPowerValue,
			MinFresnel = NuclearOceanPlugin.MinFresnelValue,
			FastPowMode = ReflectionShading.GetFastPowMode(NuclearOceanPlugin.FresnelPowerValue),
			InvGrid2 = 1f / Mathf.Max(WaveField.ActiveGridSize2, 1f),
			InvFoamTile = 1f / (foamScale * NuclearOceanOceanFoamConstants.NuclearOceanMetersPerUnit),
			ScrollU = scroll * wind.x,
			ScrollV = scroll * wind.y,
			WindX = wind.x,
			WindZ = wind.y,
			SeaState = WaveField.CurrentSeaState,
			SimTime = WaveField.SimTime,
			RoughRelax = Mathf.Clamp01((WaveField.CurrentSeaState - 4.5f) / 4.5f),
			HqRadius = Mathf.Clamp(NuclearOceanPlugin.OceanDetailValue, 1, 5) * 0.10f * shadowDistance,
			FogEnabled = RenderSettings.fog,
			FogMode = RenderSettings.fogMode,
			FogDensity = RenderSettings.fogDensity,
			FogStart = RenderSettings.fogStartDistance,
			FogInvSpan = 1f / Mathf.Max(RenderSettings.fogEndDistance - RenderSettings.fogStartDistance, 1f),
			WantWaves = _wantWaves,
			ShowFoam = _wantWaves && foamMaster > 0.01f,
			HasRefl = hasRefl,
			HasOverlay = hasOverlay,
			HasShips = _shipCount > 0,
			HasTracks = ShipHullState.VisibleTrackCount > 0
		};
		float minX = float.MaxValue, maxX = float.MinValue, minZ = float.MaxValue, maxZ = float.MinValue;
		for (int i = 0; i < _shipCount; i++)
		{
			ref ShipHullState.ShipWaveStamp st = ref _ships[i];
			float r = Mathf.Sqrt(st.MaxRadiusSq);
			minX = Mathf.Min(minX, st.GlobalX - r);
			maxX = Mathf.Max(maxX, st.GlobalX + r);
			minZ = Mathf.Min(minZ, st.GlobalZ - r);
			maxZ = Mathf.Max(maxZ, st.GlobalZ + r);
		}
		_grid.Ships = Rect.MinMaxRect(minX, minZ, maxX, maxZ);
		minX = minZ = float.MaxValue;
		maxX = maxZ = float.MinValue;
		for (int i = 0; i < ShipHullState.VisibleTrackCount; i++)
		{
			ref ShipHullState.VisibleWakeTrack tr = ref ShipHullState.VisibleTracks[i];
			minX = Mathf.Min(minX, tr.MinGX);
			maxX = Mathf.Max(maxX, tr.MaxGX);
			minZ = Mathf.Min(minZ, tr.MinGZ);
			maxZ = Mathf.Max(maxZ, tr.MaxGZ);
		}
		_grid.Tracks = Rect.MinMaxRect(minX, minZ, maxX, maxZ);
	}
	private void EvaluateGrid()
	{
		int strips = (_rows + StripRows - 1) / StripRows;
		if (strips > 1 && Environment.ProcessorCount > 1) Parallel.For(0, strips, _stripAction);
		else for (int s = 0; s < strips; s++) EvaluateStrip(s);
		if (_grid.WantWaves)
		{
			Upload(_ocean.Mesh, _oceanUVs, _oceanColors);
			_ocean.Mesh.SetNormals(_normals, 0, _normals.Length, FastMeshUpdateFlags);
			if (_grid.ShowFoam) Upload(_foam.Mesh, _foamUVs, _foamColors);
			if (_grid.HasOverlay) Upload(_overlay.Mesh, _overlayUVs, _overlayColors);
		}
		if (_grid.HasRefl) Upload(_refl.Mesh, _reflUVs, _reflColors);
	}
	private void Upload(Mesh mesh, Vector2[] uvs, Color32[] colors)
	{
		mesh.SetVertices(_verts, 0, _verts.Length, FastMeshUpdateFlags);
		mesh.SetUVs(0, uvs, 0, uvs.Length, FastMeshUpdateFlags);
		mesh.SetColors(colors, 0, colors.Length, FastMeshUpdateFlags);
	}
	private void EvaluateStrip(int strip)
	{
		GridParams p = _grid;
		int rowStart = strip * StripRows, rowEnd = Mathf.Min(rowStart + StripRows, _rows), cols = _cols;
		float seaY = p.SeaY, hq = p.HqRadius;
		float waveInvSpan = 1f / Mathf.Max(hq * 1.5f, 1500f), overlayInvSpan = 1f / Mathf.Max(hq * 0.5f, 500f);
		float altGain = Mathf.Clamp01(p.CamAlt / 30f + 0.40f);
		float distortU = p.ReflDistort * 0.75f, distortV = p.ReflDistort * 1.50f;
		float foamOffU = -p.ScrollV * 0.7f, foamOffV = p.ScrollU * 0.7f;
		float shipX0 = p.Ships.xMin, shipX1 = p.Ships.xMax, shipZ0 = p.Ships.yMin, shipZ1 = p.Ships.yMax;
		float trackX0 = p.Tracks.xMin, trackX1 = p.Tracks.xMax, trackZ0 = p.Tracks.yMin, trackZ1 = p.Tracks.yMax;
		Color32 noFoam = p.Foam, clear = default;
		Matrix4x4 m = p.MainVP, r = p.ReflVP;
		float m01 = m.m01 * seaY + m.m03, m11 = m.m11 * seaY + m.m13, m31 = m.m31 * seaY + m.m33;
		float r01 = r.m01 * seaY + r.m03, r11 = r.m11 * seaY + r.m13, r31 = r.m31 * seaY + r.m33;
		for (int row = rowStart; row < rowEnd; row++)
		{
			float axisV = _axisV[row], signY = _borderSignY[row], sqY = _borderSqY[row];
			int idx = row * cols;
			for (int c = 0; c < cols; c++, idx++)
			{
				_projection.EvaluatePoint(_axisU[c], axisV, _borderSignX[c], _borderSqX[c], signY, sqY, seaY, out float wx, out float wz);
				float camDx = wx - p.CamPos.x, camDz = wz - p.CamPos.z;
				float distSq = camDx * camDx + camDz * camDz;
				float dist = Mathf.Sqrt(distSq);
				float fogVis = 1f;
				if (p.FogEnabled)
				{
					float dist3D = Mathf.Sqrt(distSq + p.CamAlt * p.CamAlt);
					if (p.FogMode == FogMode.Linear) fogVis = 1f - (dist3D - p.FogStart) * p.FogInvSpan;
					else if (p.FogMode == FogMode.Exponential) fogVis = Mathf.Exp(-p.FogDensity * dist3D);
					else { float fd = p.FogDensity * dist3D; fogVis = Mathf.Exp(-(fd * fd)); }
					if (fogVis < 0f) fogVis = 0f; else if (fogVis > 1f) fogVis = 1f;
				}
				float waveFade = dist <= hq ? 1f : 1f - (dist - hq) * waveInvSpan;
				if (waveFade < 0f) waveFade = 0f;
				float gx = wx - p.Datum.x, gz = wz - p.Datum.z;
				float dx = 0f, dy = 0f, dz = 0f, sx = 0f, sz = 0f, openSx = 0f, openSz = 0f, foam = 0f, opacity = 1f;
				if (p.WantWaves && waveFade > 0.001f && fogVis > 0.003f)
				{
					WaveField.SampleVisual(gx, gz, dist, hq, out dx, out dy, out dz, out sx, out sz, out foam, out opacity);
					openSx = sx * waveFade;
					openSz = sz * waveFade;
					float px = gx + dx, pz = gz + dz;
					bool inShips = p.HasShips && px >= shipX0 && px <= shipX1 && pz >= shipZ0 && pz <= shipZ1;
					bool inTracks = p.HasTracks && px >= trackX0 && px <= trackX1 && pz >= trackZ0 && pz <= trackZ1;
					if (inShips || inTracks)
					{
						float raise = 0f, peak = ShipWaves.DefaultPeak, snowGain = 0f;
						if (inShips)
							ShipWaves.ApplyHulls(_ships, _shipCount, px, pz, p.NormalStrength, p.RoughRelax, p.WindX, p.WindZ, p.SeaState,
								ref dx, ref dy, ref dz, ref sx, ref sz, ref foam, ref raise, ref peak, ref snowGain);
						if (inTracks)
							ShipWaves.ApplyKelvinTracks(px, pz, p.SimTime, p.NormalStrength, ref dy, ref sx, ref sz, ref raise, ref peak, ref snowGain);
						if (raise > 0.05f && snowGain > 0.01f)
							foam = Mathf.Max(foam, WaveField.EvaluateDeformedSnowlineFoam(raise, peak) * snowGain);
					}
					dx *= waveFade;
					dy *= waveFade;
					dz *= waveFade;
					sx *= waveFade * p.NormalStrength;
					sz *= waveFade * p.NormalStrength;
					foam *= waveFade;
				}
				float vx = wx + dx, vy = seaY + dy, vz = wz + dz;
				_verts[idx] = new Vector3(vx - p.Origin.x, vy - p.Origin.y, vz - p.Origin.z);
				float invN = 1f / Mathf.Sqrt(sx * sx + 1f + sz * sz);
				_normals[idx] = new Vector3(-sx * invN, invN, -sz * invN);
				float uvX = gx + dx, uvZ = gz + dz;
				_oceanUVs[idx] = new Vector2(uvX * p.InvGrid2, uvZ * p.InvGrid2);
				_oceanColors[idx] = new Color32(255, 255, 255, (byte)(opacity * 255f + 0.5f));
				float foamCore = 0f;
				if (p.ShowFoam)
				{
					_foamUVs[idx] = new Vector2(
						(uvX * RotCos37 - uvZ * RotSin37) * p.InvFoamTile + foamOffU,
						(uvX * RotSin37 + uvZ * RotCos37) * p.InvFoamTile + foamOffV);
					foamCore = foam * p.FoamMaster * fogVis;
					if (foamCore > 1f) foamCore = 1f;
					if (foamCore <= 0.002f)
					{
						_foamColors[idx] = noFoam;
					}
					else
					{
						CetoFoamCopy.ApplyNuclearOceanAbsorption(foamCore, p.FoamColor, out byte fr, out byte fg, out byte fb, out byte fa);
						_foamColors[idx] = new Color32(fr, fg, fb, fa);
					}
				}
				if (p.HasOverlay)
				{
					Vector2 uv = Vector2.zero;
					Color32 tint = clear;
					float w = m.m30 * vx + m.m32 * vz + m31;
					if (w > 0.05f)
					{
						float invW = 0.5f / w;
						float u = (m.m00 * vx + m.m02 * vz + m01) * invW + 0.5f, v = (m.m10 * vx + m.m12 * vz + m11) * invW + 0.5f;
						if (u > 0.002f && u < 0.998f && v > 0.002f && v < 0.998f)
						{
							float edge = Mathf.Clamp01(Mathf.Min(Mathf.Min(u, 1f - u), Mathf.Min(v, 1f - v)) * 50f);
							float lod = dist <= hq ? 1f : Mathf.Clamp01(1f - (dist - hq) * overlayInvSpan);
							uv = new Vector2(u, v);
							tint = p.Foam;
							tint.a = (byte)(fogVis * edge * lod * 255f + 0.5f);
						}
					}
					_overlayUVs[idx] = uv;
					_overlayColors[idx] = tint;
				}
				if (p.HasRefl)
				{
					float w = r.m30 * wx + r.m32 * wz + r31;
					float invW = w > 1e-4f || w < -1e-4f ? 0.5f / w : 0f;
					float calm = Mathf.Max(0f, 1f - dist * (1f / 2600f)) * altGain;
					float u = (r.m00 * wx + r.m02 * wz + r01) * invW + 0.5f + Mathf.Clamp(openSx * distortU * calm, -0.0035f, 0.0035f);
					float v = (r.m10 * wx + r.m12 * wz + r11) * invW + 0.5f + Mathf.Clamp(openSz * distortV * calm, -0.0075f, 0.0075f);
					_reflUVs[idx] = new Vector2(Mathf.Clamp(u, 0.002f, 0.998f), Mathf.Clamp(v, 0.002f, 0.998f));
					float nx = -openSx * 0.28f, nz = -openSz * 0.28f;
					float ex = p.CamPos.x - vx, ey = p.CamPos.y - vy, ez = p.CamPos.z - vz;
					float lenSq = (nx * nx + 1f + nz * nz) * (ex * ex + ey * ey + ez * ez);
					float ndotv = lenSq > 1e-8f ? Mathf.Clamp01((nx * ex + ey + nz * ez) / Mathf.Sqrt(lenSq)) : 1f;
					float fresnel = Mathf.Clamp01(p.MinFresnel + (1f - p.MinFresnel) * ReflectionShading.FastFresnelPow(1f - ndotv, p.FresnelPower, p.FastPowMode));
					Color32 tint = p.Refl;
					tint.a = (byte)(Mathf.Clamp01(fresnel * p.ReflMaster * (1f - foamCore * 0.85f) * fogVis) * 255f + 0.5f);
					_reflColors[idx] = tint;
				}
			}
		}
	}
	private void OnDestroy()
	{
		RenderPipelineManager.beginCameraRendering -= OnBeginCameraRendering;
		_needsRescan = false;
		_followupRescanTime = -1f;
		SetVanillaWaterHidden(false);
		_suppressed.Clear();
		_inlandWater?.Dispose();
		_oceanVisSurface?.Dispose();
		_planarReflection?.Dispose();
		_overlayMap?.Dispose();
		_splashPlumes?.Dispose();
		NuclearOceanFoamTranslator.Reset();
		foreach (Layer layer in new[] { _ocean, _refl, _foam, _overlay })
		{
			if (layer == null) continue;
			DestroySafe(ref layer.Material);
			DestroySafe(ref layer.Mesh);
		}
		DestroySafe(ref _chopNormalTex);
		DestroySafe(ref _capillaryNormalTex);
	}
	internal static void DestroySafe<T>(ref T obj) where T : UnityEngine.Object
	{
		if (obj == null) return;
		Destroy(obj);
		obj = null;
	}
}