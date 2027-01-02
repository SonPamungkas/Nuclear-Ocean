using System.IO;
using System.Reflection;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

namespace NuclearOcean;





internal static class LightStreaks
{
	private const float BaseStrength = 4f;
	private const float ViewNearestM = 300f;
	private const int GlowPass = 0;
	private const int SkyPass = 1;

	private static class ShaderIds
	{
		public static readonly int Area = Shader.PropertyToID("_Area");
		public static readonly int Threshold = Shader.PropertyToID("_Threshold");
		public static readonly int Nearest = Shader.PropertyToID("_Nearest");
		public static readonly int Upward = Shader.PropertyToID("_Upward");
		public static readonly int Depth = Shader.PropertyToID("_StreakDepth");
		public static readonly int Sky = Shader.PropertyToID("_Sky");
		public static readonly int Glow = Shader.PropertyToID("_Glow");
		public static readonly int ViewGlow = Shader.PropertyToID("_ViewGlow");
		public static readonly int Waves = Shader.PropertyToID("_Waves");
		public static readonly int ViewProjection = Shader.PropertyToID("_ViewProjection");
		public static readonly int LastViewProjection = Shader.PropertyToID("_LastViewProjection");
		public static readonly int Origin = Shader.PropertyToID("_Origin");
		public static readonly int Strength = Shader.PropertyToID("_Strength");
	}

	private sealed class CapturePass : ScriptableRenderPass
	{
		private sealed class PassData
		{
			public TextureHandle Color, Depth;
			public RenderTexture Target;
			public Material Material;
			public int Pass;
		}

		private readonly Material _material;
		private readonly int _pass;

		public RenderTexture Target;

		public CapturePass(RenderPassEvent at, Material material, int pass)
		{
			renderPassEvent = at;
			_material = material;
			_pass = pass;
			ConfigureInput(ScriptableRenderPassInput.Depth);
			requiresIntermediateTexture = true;
		}

		public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameContext)
		{
			UniversalResourceData resources = frameContext.Get<UniversalResourceData>();
			if (!resources.cameraDepthTexture.IsValid()) return;
			using IUnsafeRenderGraphBuilder builder = renderGraph.AddUnsafePass<PassData>("NO Light Streak Capture", out PassData data);
			data.Color = resources.activeColorTexture;
			data.Depth = resources.cameraDepthTexture;
			data.Target = Target;
			data.Material = _material;
			data.Pass = _pass;
			builder.UseTexture(data.Color);
			builder.UseTexture(data.Depth);
			builder.AllowPassCulling(false);
			builder.AllowGlobalStateModification(true);
			builder.SetRenderFunc(static (PassData d, UnsafeGraphContext ctx) =>
			{
				CommandBuffer cmd = CommandBufferHelpers.GetNativeCommandBuffer(ctx.cmd);
				cmd.SetGlobalTexture(ShaderIds.Depth, d.Depth);
				cmd.Blit((RTHandle)d.Color, d.Target, d.Material, d.Pass);
				if (d.Pass == GlowPass) cmd.GenerateMips(d.Target);
			});
		}
	}

	private static Shader _shader;
	private static Texture2D _waves;
	private static Material _glowMat, _viewMat;
	private static RenderTexture _viewGlow, _sky;
	private static CapturePass _viewPass, _skyPass;
	private static Matrix4x4 _viewProjection;
	private static int _viewFrame = -10;

	internal static bool IsOn => (object)_shader != null && NuclearOceanPlugin.LightStreakIntensityValue > 0f;

	internal static void Load()
	{
		using Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("lightstreaks");
		byte[] data = new byte[stream.Length];
		stream.Read(data, 0, data.Length);
		AssetBundle bundle = AssetBundle.LoadFromMemory(data);
		Shader shader = bundle != null ? bundle.LoadAllAssets<Shader>()[0] : null;
		if (shader == null || !shader.isSupported)
		{
			NuclearOceanPlugin.Log.LogError("Light streak shader did not load.");
			return;
		}
		Use(shader, bundle.LoadAllAssets<Texture2D>()[0]);
		bundle.Unload(false);
	}

	internal static void Use(Shader shader, Texture2D waves)
	{
		shader.hideFlags = waves.hideFlags = HideFlags.DontUnloadUnusedAsset;
		_shader = shader;
		_waves = waves;
		_glowMat = CreateMaterial(-1);
		_viewMat = CreateMaterial(-1);
		
		_skyPass = new CapturePass(RenderPassEvent.BeforeRenderingTransparents + 1, CreateMaterial(-1), SkyPass);
		_viewPass = new CapturePass(RenderPassEvent.BeforeRenderingPostProcessing, _viewMat, GlowPass);
	}

	internal static Material CreateMaterial(int renderQueue)
	{
		if ((object)_shader == null) return null;
		Material mat = new Material(_shader) { name = "NO_LightStreakMat", renderQueue = renderQueue, hideFlags = HideFlags.HideAndDontSave };
		mat.SetTexture(ShaderIds.Waves, _waves);
		return mat;
	}

	
	private static int GlowWidth(Camera cam) => Mathf.ClosestPowerOfTwo(Mathf.Max(128, cam.pixelWidth / 4));

	internal static RenderTexture CreateGlow(Camera cam)
	{
		RenderTextureFormat format = SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.RGB111110Float)
			? RenderTextureFormat.RGB111110Float
			: RenderTextureFormat.ARGBHalf;
		RenderTexture glow = new RenderTexture(GlowWidth(cam), Mathf.ClosestPowerOfTwo(Mathf.Max(32, cam.pixelHeight / 16)), 0, format)
		{
			name = "NO_LightStreakGlow",
			filterMode = FilterMode.Trilinear,
			wrapMode = TextureWrapMode.Clamp,
			useMipMap = true,
			autoGenerateMips = false,
			hideFlags = HideFlags.HideAndDontSave
		};
		glow.Create();
		return glow;
	}

	
	internal static void CaptureSky(Camera cam, UniversalAdditionalCameraData urp)
	{
		if ((object)_sky == null) _sky = CreateGlow(cam);
		_skyPass.Target = _sky;
		urp.scriptableRenderer.EnqueuePass(_skyPass);
	}

	
	internal static void Capture(RenderTexture reflection, RenderTexture glow, Vector4 area)
	{
		SetCapture(_glowMat, area, 0f, new Vector4(0f, 0f, 1f));
		Graphics.Blit(reflection, glow, _glowMat, GlowPass);
		glow.GenerateMips();
	}

	
	internal static void CaptureView(Camera cam)
	{
		if (!IsOn) return;
		if ((object)_viewGlow != null && _viewGlow.width != GlowWidth(cam)) Release();
		if ((object)_viewGlow == null) _viewPass.Target = _viewGlow = CreateGlow(cam);
		UniversalAdditionalCameraData urp = cam.GetUniversalAdditionalCameraData();
		CaptureSky(cam, urp);

		Matrix4x4 toWorld = cam.cameraToWorldMatrix, projection = cam.projectionMatrix;
		float right = toWorld.m10 / projection.m00, up = toWorld.m11 / projection.m11;
		Vector4 upward = new Vector4(2f * right, 2f * up, (projection.m02 - 1f) * right + (projection.m12 - 1f) * up - toWorld.m12);
		SetCapture(_viewMat, new Vector4(0f, 0f, 1f, 1f), ViewNearestM, upward);
		_viewProjection = projection * cam.worldToCameraMatrix;
		_viewFrame = Time.frameCount;
		urp.scriptableRenderer.EnqueuePass(_viewPass);
	}

	private static void SetCapture(Material mat, Vector4 area, float nearest, Vector4 upward)
	{
		
		Bloom bloom = LevelInfo.i != null ? LevelInfo.i.bloom : null;
		mat.SetFloat(ShaderIds.Threshold, bloom != null ? bloom.threshold.value : 1.3f);
		mat.SetFloat(ShaderIds.Nearest, nearest);
		mat.SetVector(ShaderIds.Upward, upward);
		mat.SetVector(ShaderIds.Area, area);
		mat.SetTexture(ShaderIds.Sky, _sky);
	}

	internal static void Prepare(Material mat, Camera cam, RenderTexture glow)
	{
		if ((object)mat == null) return;
		bool on = IsOn && (object)glow != null;
		
		mat.SetFloat(ShaderIds.Strength, on ? BaseStrength * NuclearOceanPlugin.LightStreakIntensityValue / Mathf.Max(NuclearOceanPlugin.ReflectionIntensityValue, 0.01f) : 0f);
		if (!on) return;
		bool hasView = (object)_viewGlow != null && Time.frameCount - _viewFrame <= 1;
		mat.SetTexture(ShaderIds.Glow, glow);
		mat.SetTexture(ShaderIds.ViewGlow, hasView ? _viewGlow : Texture2D.blackTexture);
		mat.SetMatrix(ShaderIds.ViewProjection, cam.projectionMatrix * cam.worldToCameraMatrix);
		mat.SetMatrix(ShaderIds.LastViewProjection, _viewProjection);
		mat.SetVector(ShaderIds.Origin, Datum.originPosition);
	}

	internal static void Release()
	{
		Release(ref _viewGlow);
		Release(ref _sky);
		_viewFrame = -10;
	}

	private static void Release(ref RenderTexture rt)
	{
		if ((object)rt == null) return;
		rt.Release();
		Object.Destroy(rt);
		rt = null;
	}
}
