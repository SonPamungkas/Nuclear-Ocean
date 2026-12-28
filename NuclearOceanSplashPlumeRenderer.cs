using System;
using UnityEngine;
using UnityEngine.Rendering;
namespace NuclearOcean;
internal sealed class NuclearOceanSplashPlumeRenderer : IDisposable
{
	private const int MaxPlumes = 20;
	private readonly struct Sheet
	{
		public readonly Material Material;
		public readonly int Cols, Rows;
		public Sheet(Material material, int cols, int rows)
		{
			Material = material;
			Cols = cols;
			Rows = rows;
		}
	}
	private sealed class Quad
	{
		public readonly Transform Transform;
		public readonly MeshRenderer Renderer;
		public readonly Vector2[] UVs = { new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(0f, 1f) };
		private readonly Color32[] _colors = new Color32[4];
		private Mesh _mesh;
		public Quad(Transform parent, string name, Material mat)
		{
			GameObject go = new GameObject(name) { layer = PhysicsLayers.Water };
			Transform = go.transform;
			Transform.SetParent(parent, worldPositionStays: false);
			_mesh = new Mesh { name = "SP_PlumeQuad_" + name };
			_mesh.MarkDynamic();
			_mesh.vertices = new[] { new Vector3(-0.5f, 0f, 0f), new Vector3(0.5f, 0f, 0f), new Vector3(0.5f, 1f, 0f), new Vector3(-0.5f, 1f, 0f) };
			_mesh.uv = UVs;
			_mesh.triangles = new[] { 0, 2, 1, 0, 3, 2 };
			_mesh.bounds = new Bounds(new Vector3(0f, 0.5f, 0f), new Vector3(4f, 4f, 4f));
			go.AddComponent<MeshFilter>().sharedMesh = _mesh;
			Renderer = go.AddComponent<MeshRenderer>();
			Renderer.shadowCastingMode = ShadowCastingMode.Off;
			Renderer.receiveShadows = false;
			if (mat != null) Renderer.sharedMaterial = mat;
		}
		public void SetMaterial(Material mat)
		{
			if (!ReferenceEquals(Renderer.sharedMaterial, mat)) Renderer.sharedMaterial = mat;
		}
		public void UploadUVs() => _mesh.uv = UVs;
		public void Set(float width, float height, Color32 tint, float alpha)
		{
			Transform.localScale = new Vector3(width, height, 1f);
			tint.a = NuclearOceanRenderer.ToByte(Mathf.Clamp01(alpha));
			_colors[0] = _colors[1] = _colors[2] = _colors[3] = tint;
			_mesh.colors32 = _colors;
		}
		public void DestroyMesh() => NuclearOceanRenderer.DestroySafe(ref _mesh);
	}
	private sealed class Plume
	{
		public GameObject Root;
		public Quad Spike, Jet, Cloud;
		public bool Active;
		public void SetActive(bool active)
		{
			if (Active == active) return;
			Active = active;
			ApplyActive();
		}
		public void ApplyActive() => Spike.Renderer.enabled = Jet.Renderer.enabled = Cloud.Renderer.enabled = Active;
	}
	private readonly Plume[] _plumes = new Plume[MaxPlumes];
	private readonly Sheet[] _sheets;
	private Material _jetMat, _splashMat, _cloudMat;
	private Vector3 _camPos, _origin, _datum;
	private Color32 _tint;
	internal NuclearOceanSplashPlumeRenderer(Transform parent)
	{
		_sheets = new[]
		{
			new Sheet(CreateMaterial("SP_HdSplash9x9Mat", NuclearOceanAssetLoader.HdSplash1_9x9, 3011), 9, 9),
			new Sheet(CreateMaterial("SP_WaterSpike1Mat", NuclearOceanAssetLoader.WaterSpike1, 3010), 8, 8),
			new Sheet(CreateMaterial("SP_WaterSpike2Mat", NuclearOceanAssetLoader.WaterSpike2, 3010), 16, 8),
			new Sheet(CreateMaterial("SP_WaterSpike1OldMat", NuclearOceanAssetLoader.WaterSpike1Old, 3010), 8, 8),
			new Sheet(CreateMaterial("SP_WaterSpike2OldMat", NuclearOceanAssetLoader.WaterSpike2Old, 3010), 16, 8)
		};
		_jetMat = CreateMaterial("SP_ImpactJetWaterMat", NuclearOceanAssetLoader.ImpactJetWater, 3012);
		_splashMat = CreateMaterial("SP_ImpactWaterSplashMat", NuclearOceanAssetLoader.ImpactWaterSplash, 3013);
		_cloudMat = CreateMaterial("SP_ImpactWaterCloudMat", NuclearOceanAssetLoader.ImpactWaterCloud, 3014);
		for (int i = 0; i < MaxPlumes; i++)
		{
			GameObject root = new GameObject("SP_SplashPlume_" + i) { layer = PhysicsLayers.Water };
			root.transform.SetParent(parent, worldPositionStays: false);
			_plumes[i] = new Plume
			{
				Root = root,
				Spike = new Quad(root.transform, "Spike", _sheets[0].Material),
				Jet = new Quad(root.transform, "Jet", _jetMat),
				Cloud = new Quad(root.transform, "Cloud", _cloudMat)
			};
			_plumes[i].ApplyActive();
		}
	}
	private static Material CreateMaterial(string name, Texture2D tex, int queue)
	{
		Material mat = NuclearOceanRenderer.CreateTransparentUnlitMaterial(name, queue, out bool usesBaseMap);
		if (mat == null) return null;
		if (mat.HasProperty("_Cull")) mat.SetInt("_Cull", (int)CullMode.Off);
		NuclearOceanRenderer.SetMatTexture(mat, usesBaseMap, tex);
		return mat;
	}
	internal void Update(
		Camera cam, Vector3 origin, Vector3 datum, Color foamColor,
		NuclearOceanOverlaySystem.ExplosionRing[] explosions, int explosionCount,
		NuclearOceanOverlaySystem.SplashRing[] splashes, int splashCount, bool enabled)
	{
		if (!enabled || NuclearOceanPlugin.FoamIntensityValue <= 0.01f)
		{
			HideAll();
			return;
		}
		_camPos = cam.transform.position;
		_origin = origin;
		_datum = datum;
		_tint = new Color32(NuclearOceanRenderer.ToByte(foamColor.r), NuclearOceanRenderer.ToByte(foamColor.g), NuclearOceanRenderer.ToByte(foamColor.b), 0);
		float foam = NuclearOceanPlugin.FoamIntensityNorm;
		int used = 0;
		for (int i = 0; i < explosionCount && used < MaxPlumes; i++)
		{
			ref NuclearOceanOverlaySystem.ExplosionRing e = ref explosions[i];
			if (e.NormAge >= 0.85f || e.PeakHeight < 0.25f) continue;
			float height = Mathf.Clamp(e.MaxRadius * 0.42f + e.PeakHeight * 12f, 14f, 185f);
			int variant = Mathf.Abs(Mathf.RoundToInt(e.GlobalX * 7f + e.GlobalZ * 13f)) % _sheets.Length;
			Stamp(_plumes[used++], e.GlobalX, e.GlobalZ, height * 0.52f, height, Mathf.Clamp01(e.NormAge / 0.85f), Mathf.Clamp01(e.PeakFoam * foam), variant, _jetMat);
		}
		for (int i = 0; i < splashCount && used < MaxPlumes; i++)
		{
			ref NuclearOceanOverlaySystem.SplashRing s = ref splashes[i];
			if (s.NormAge >= 0.82f || s.MaxRadius < 2f) continue;
			float height = Mathf.Clamp(s.MaxRadius * 0.55f + s.PeakHeight * 14f, 6f, 62f);
			int variant = Mathf.Abs(Mathf.RoundToInt(s.GlobalX * 11f + s.GlobalZ * 5f)) % _sheets.Length;
			Stamp(_plumes[used++], s.GlobalX, s.GlobalZ, height * 0.48f, height, Mathf.Clamp01(s.NormAge / 0.82f), Mathf.Clamp01(s.PeakFoam * foam), variant, _splashMat);
		}
		for (int i = used; i < MaxPlumes; i++) _plumes[i].SetActive(false);
	}
	private void Stamp(Plume plume, float gx, float gz, float width, float height, float life, float strength, int variant, Material jetMat)
	{
		float wx = gx + _datum.x, wz = gz + _datum.z;
		Transform root = plume.Root.transform;
		root.localPosition = new Vector3(wx - _origin.x, WaveField.SampleHeight(gx, gz) - 0.35f, wz - _origin.z);
		root.localRotation = Quaternion.Euler(0f, Mathf.Atan2(_camPos.x - wx, _camPos.z - wz) * Mathf.Rad2Deg, 0f);
		ref readonly Sheet sheet = ref _sheets[variant];
		int frame = (int)(life * (sheet.Cols * sheet.Rows - 1));
		float u = 1f / sheet.Cols, v = 1f / sheet.Rows;
		float u0 = frame % sheet.Cols * u, v1 = 1f - frame / sheet.Cols * v;
		Quad spike = plume.Spike;
		spike.SetMaterial(sheet.Material);
		spike.UVs[0] = new Vector2(u0, v1 - v);
		spike.UVs[1] = new Vector2(u0 + u, v1 - v);
		spike.UVs[2] = new Vector2(u0 + u, v1);
		spike.UVs[3] = new Vector2(u0, v1);
		spike.UploadUVs();
		float rise = Mathf.Sin(Mathf.Clamp01(life * 1.45f) * Mathf.PI * 0.5f);
		spike.Set(width * (0.75f + 0.45f * life), height * (0.35f + 0.65f * rise), _tint, Mathf.Clamp01((1f - life) * 2.2f) * strength * 0.92f);
		float jetLife = Mathf.Clamp01(life / 0.55f);
		plume.Jet.SetMaterial(jetMat);
		plume.Jet.Set(width * (0.42f + 0.35f * jetLife), height * (0.45f + 0.50f * Mathf.Sin(jetLife * Mathf.PI)), _tint,
			(1f - jetLife) * Mathf.Sin(Mathf.Clamp01(jetLife * 4f) * Mathf.PI * 0.5f) * strength * 0.85f);
		plume.Cloud.Set(width * (0.95f + 1.15f * life), height * (0.28f + 0.34f * life), _tint,
			Mathf.Sin(life * Mathf.PI) * (1f - life * 0.45f) * strength * 0.55f);
		plume.SetActive(true);
	}
	internal void HideAll()
	{
		for (int i = 0; i < MaxPlumes; i++) _plumes[i].SetActive(false);
	}
	public void Dispose()
	{
		for (int i = 0; i < MaxPlumes; i++)
		{
			Plume p = _plumes[i];
			p.Spike.DestroyMesh();
			p.Jet.DestroyMesh();
			p.Cloud.DestroyMesh();
			NuclearOceanRenderer.DestroySafe(ref p.Root);
		}
		for (int i = 0; i < _sheets.Length; i++)
			if (_sheets[i].Material != null) UnityEngine.Object.Destroy(_sheets[i].Material);
		NuclearOceanRenderer.DestroySafe(ref _jetMat);
		NuclearOceanRenderer.DestroySafe(ref _splashMat);
		NuclearOceanRenderer.DestroySafe(ref _cloudMat);
	}
}