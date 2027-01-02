using System;
using System.Runtime.CompilerServices;
using UnityEngine;
using UnityEngine.Rendering;

namespace NuclearOcean;

internal abstract class ReflectionOverlay : IDisposable
{
	protected const float BoundsExtentM = 100000f;

	private GameObject _go;
	protected Mesh MeshData;
	private Material _streakMat;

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

	
	protected void AddStreaks(int renderQueue)
	{
		_streakMat = LightStreaks.CreateMaterial(renderQueue);
		if ((object)_streakMat == null) return;
		Material[] mats = Renderer.sharedMaterials;
		Array.Resize(ref mats, mats.Length + 1);
		mats[mats.Length - 1] = _streakMat;
		Renderer.sharedMaterials = mats;
	}

	internal void PrepareStreaks(Camera cam, RenderTexture glow) => LightStreaks.Prepare(_streakMat, cam, glow);

	protected void Place(Vector3 camPos, float planeY) =>
		_go.transform.position = new Vector3(camPos.x, planeY, camPos.z);

	public void Dispose()
	{
		if ((object)_go != null && (UnityEngine.Object)_go != null) UnityEngine.Object.Destroy(_go);
		if ((object)MeshData != null && (UnityEngine.Object)MeshData != null) UnityEngine.Object.Destroy(MeshData);
		if ((object)_streakMat != null && (UnityEngine.Object)_streakMat != null) UnityEngine.Object.Destroy(_streakMat);
		_go = null;
		_streakMat = null;
		MeshData = null;
		Renderer = null;
	}
}

internal readonly struct ReflectionShading
{
	private readonly float _reflMasterAlt, _fresnelPower, _minFresnel, _oneMinusMinFresnel, _fogDensity, _fogStart, _fogInvSpan;
	private readonly int _fastPowMode;
	private readonly bool _fogOn;
	private readonly FogMode _fogMode;
	private readonly byte _r, _g, _b;

	internal ReflectionShading(Color envReflTint, float reflMaster, float altFade)
	{
		_reflMasterAlt = reflMaster * altFade;
		_fresnelPower = NuclearOceanPlugin.FresnelPowerValue;
		_minFresnel = NuclearOceanPlugin.MinFresnelValue;
		_oneMinusMinFresnel = 1f - _minFresnel;
		_fastPowMode = GetFastPowMode(_fresnelPower);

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

	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	internal static int GetFastPowMode(float power) =>
		Mathf.Abs(power - 10f) < 0.01f ? 10
		: Mathf.Abs(power - 2f) < 0.01f ? 2
		: Mathf.Abs(power - 4f) < 0.01f ? 4
		: Mathf.Abs(power - 5f) < 0.01f ? 5
		: 0;

	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	internal static float FastFresnelPow(float x, float power, int mode)
	{
		switch (mode)
		{
			case 10: { float x2 = x * x, x4 = x2 * x2; return x4 * x4 * x2; }
			case 2: return x * x;
			case 4: { float x2 = x * x; return x2 * x2; }
			case 5: { float x2 = x * x; return x2 * x2 * x; }
			default: return Mathf.Pow(x, power);
		}
	}

	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	internal Color32 Shade(float lx, float lz, float drop)
	{
		float dist3D = Mathf.Sqrt(lx * lx + drop * drop + lz * lz);

		float fogVis = 1f;
		if (_fogOn)
		{
			if (_fogMode == FogMode.Linear) fogVis = 1f - (dist3D - _fogStart) * _fogInvSpan;
			else if (_fogMode == FogMode.Exponential) fogVis = Mathf.Exp(-_fogDensity * dist3D);
			else { float fd = _fogDensity * dist3D; fogVis = Mathf.Exp(-(fd * fd)); }
			if (fogVis <= 0f) return new Color32(_r, _g, _b, 0);
			if (fogVis > 1f) fogVis = 1f;
		}

		float ndotv = dist3D > 1e-4f ? drop / dist3D : 1f;
		if (ndotv < 0f) ndotv = 0f; else if (ndotv > 1f) ndotv = 1f;
		float fresPow = FastFresnelPow(1f - ndotv, _fresnelPower, _fastPowMode);
		float fresnel = _minFresnel + _oneMinusMinFresnel * fresPow;
		if (fresnel < 0f) fresnel = 0f; else if (fresnel > 1f) fresnel = 1f;

		float a = fresnel * _reflMasterAlt * fogVis;
		if (a < 0f) a = 0f; else if (a > 1f) a = 1f;
		return new Color32(_r, _g, _b, (byte)(a * 255f + 0.5f));
	}
}

internal sealed class ScreenReflectionGrid : ReflectionOverlay
{
	internal const int Cells = 96;
	private const int Side = Cells + 1;
	private const float InvCells = 1f / Cells;
	private const float MaxDepthM = 25000f;

	private readonly Vector3[] _verts = new Vector3[Side * Side];
	private readonly Vector2[] _uvs = new Vector2[Side * Side];
	private readonly Color32[] _colors = new Color32[Side * Side];
	private readonly Vector3[] _corners = new Vector3[4];

	internal ScreenReflectionGrid(string name, Material mat) : base(name, mat)
	{
		AddStreaks(2505);
		int[] tris = new int[Cells * Cells * 6];
		int ti = 0;
		for (int z = 0; z < Cells; z++)
		{
			for (int x = 0; x < Cells; x++)
			{
				int v00 = z * Side + x, v10 = v00 + 1, v01 = v00 + Side, v11 = v01 + 1;
				tris[ti++] = v00; tris[ti++] = v01; tris[ti++] = v10;
				tris[ti++] = v10; tris[ti++] = v01; tris[ti++] = v11;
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
		Color32 hidden = shading.Hidden;

		cam.CalculateFrustumCorners(new Rect(0f, 0f, 1f, 1f), 1f, Camera.MonoOrStereoscopicEye.Mono, _corners);
		Transform camT = cam.transform;
		Vector3 c0 = camT.TransformDirection(_corners[0]);
		Vector3 c1 = camT.TransformDirection(_corners[1]);
		Vector3 c2 = camT.TransformDirection(_corners[2]);
		Vector3 c3 = camT.TransformDirection(_corners[3]);

		float limitY = -height / MaxDepthM;
		for (int x = 0; x < Side; x++)
		{
			float u = x * InvCells;
			float bx = c0.x + (c3.x - c0.x) * u, by = c0.y + (c3.y - c0.y) * u, bz = c0.z + (c3.z - c0.z) * u;
			float rx = (c1.x + (c2.x - c1.x) * u) - bx;
			float ry = (c1.y + (c2.y - c1.y) * u) - by;
			float rz = (c1.z + (c2.z - c1.z) * u) - bz;
			float topY = by + ry;

			bool bottomHits = by <= limitY;
			bool topHits = topY <= limitY;
			bool hit = bottomHits || topHits;
			float v0 = 0f, v1 = 1f;
			if (bottomHits != topHits)
			{
				float edge = Mathf.Clamp01((limitY - by) / ry);
				if (bottomHits) v1 = edge; else v0 = edge;
			}
			else if (!hit)
			{
				v0 = v1 = by < topY ? 0f : 1f;
			}
			float vSpan = v1 - v0;

			for (int z = 0; z < Side; z++)
			{
				int idx = z * Side + x;
				float v = v0 + vSpan * (z * InvCells);
				float dy = by + ry * v;
				float t = height / -(dy < limitY ? dy : limitY);
				float lx = (bx + rx * v) * t, lz = (bz + rz * v) * t;
				_verts[idx] = new Vector3(lx, 0f, lz);
				_colors[idx] = hit ? shading.Shade(lx, lz, height) : hidden;
				_uvs[idx] = new Vector2(u, v);
			}
		}

		MeshData.SetVertices(_verts, 0, _verts.Length, NuclearOceanRenderer.FastMeshUpdateFlags);
		MeshData.SetUVs(0, _uvs, 0, _uvs.Length, NuclearOceanRenderer.FastMeshUpdateFlags);
		MeshData.SetColors(_colors, 0, _colors.Length, NuclearOceanRenderer.FastMeshUpdateFlags);
		Renderer.enabled = true;
	}
}

internal sealed class OceanVisSurface : IDisposable
{
	private static readonly int PropSrcBlend = Shader.PropertyToID("_SrcBlend");
	private static readonly int PropDstBlend = Shader.PropertyToID("_DstBlend");
	private static readonly int PropZTest = Shader.PropertyToID("_ZTest");
	private static readonly int PropZWrite = Shader.PropertyToID("_ZWrite");

	private NuclearOceanPlanarReflection _reflection;
	private ScreenReflectionGrid _grid;
	private Material _reflMat;
	private readonly bool _usesBaseMap;
	private bool _hasFrame;
	private float _lastPlaneY;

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
		_grid = new ScreenReflectionGrid("NO_OceanVisRefl", _reflMat);
	}

	internal void Hide()
	{
		_hasFrame = false;
		SetVisible(false);
	}

	private void SetVisible(bool on)
	{
		MeshRenderer mr = _grid?.Renderer;
		if ((object)mr != null && (UnityEngine.Object)mr != null) mr.enabled = on;
	}

	internal void RenderReflections(Camera cam, bool seaWins)
	{
		_hasFrame = false;
		if (!seaWins || !ShouldBeActive || !NuclearOceanPlugin.IsReflectionsEnabled
			|| (object)cam == null || (UnityEngine.Object)cam == null
			|| cam.cameraType != CameraType.Game || !ReferenceEquals(cam, Camera.main)
			|| _reflection == null || (object)_reflMat == null || (UnityEngine.Object)_reflMat == null)
		{
			SetVisible(false);
			return;
		}

		float planeY = Datum.originPosition.y;
		if (cam.transform.position.y <= planeY + 0.25f)
		{
			SetVisible(false);
			return;
		}

		if (_reflection.RenderTimed(cam, new WaterSheet(new Vector3(0f, planeY, 0f), Vector3.up), forceObliqueClip: true))
		{
			RenderTexture rt = _reflection.ReflectionTexture;
			if ((object)rt != null && rt.IsCreated())
			{
				_hasFrame = true;
				_lastPlaneY = planeY;
				NuclearOceanRenderer.SetMatTexture(_reflMat, _usesBaseMap, rt);
			}
		}
	}

	internal void UpdateAndPrepare(Camera cam, Vector3 camPos, Color envReflTint, float envReflInt, float stormFactor)
	{
		if (!ShouldBeActive || !NuclearOceanPlugin.IsReflectionsEnabled
			|| (object)cam == null || (UnityEngine.Object)cam == null
			|| cam.cameraType != CameraType.Game || !ReferenceEquals(cam, Camera.main)
			|| !_hasFrame || _reflection == null || !_reflection.HasValidFrame || _grid == null
			|| (object)_reflMat == null || (UnityEngine.Object)_reflMat == null)
		{
			SetVisible(false);
			return;
		}

		RenderTexture rt = _reflection.ReflectionTexture;
		float planeY = Datum.originPosition.y;
		float altFade = Mathf.Clamp01((camPos.y - (planeY + 0.25f)) * 0.25f);
		if ((object)rt == null || !rt.IsCreated() || Mathf.Abs(_lastPlaneY - planeY) > 1.0f || altFade <= 0.001f)
		{
			SetVisible(false);
			return;
		}

		float reflMaster = Mathf.Max(0f,
			NuclearOceanPlugin.ReflectionIntensityValue * (envReflInt / 0.75f) * (1f - stormFactor * 0.30f));
		_grid.Project(cam, camPos, planeY, envReflTint, reflMaster, altFade);
		_grid.PrepareStreaks(cam, _reflection.GlowTexture);
	}

	public void Dispose()
	{
		_hasFrame = false;
		if ((object)_reflMat != null && (UnityEngine.Object)_reflMat != null)
		{
			NuclearOceanRenderer.SetMatTexture(_reflMat, _usesBaseMap, null);
			UnityEngine.Object.Destroy(_reflMat);
			_reflMat = null;
		}
		_reflection?.Dispose();
		_reflection = null;
		_grid?.Dispose();
		_grid = null;
	}
}
