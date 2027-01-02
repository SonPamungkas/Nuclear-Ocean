using System;
using System.Diagnostics;
using HarmonyLib;
using NuclearOption.Effects.VolumetricClouds;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

namespace NuclearOcean;

internal sealed class ReflectionClipPass
{
	private sealed class MatrixPass : ScriptableRenderPass
	{
		private sealed class Data
		{
			public Matrix4x4 View, Projection;
		}

		public Matrix4x4 View, Projection;

		public MatrixPass(RenderPassEvent at) => renderPassEvent = at;

		public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameContext)
		{
			using IUnsafeRenderGraphBuilder builder = renderGraph.AddUnsafePass<Data>("NO Reflection Clip Matrices", out Data data);
			data.View = View;
			data.Projection = Projection;
			builder.AllowPassCulling(false);
			builder.AllowGlobalStateModification(true);
			builder.SetRenderFunc(static (Data d, UnsafeGraphContext ctx) => ctx.cmd.SetViewProjectionMatrices(d.View, d.Projection));
		}
	}

	private sealed class DepthRedrawPass : ScriptableRenderPass
	{
		private static readonly ShaderTagId DepthOnlyTag = new ShaderTagId("DepthOnly");
		private static readonly FilteringSettings OpaqueFilter = new FilteringSettings(RenderQueueRange.opaque);
		private static readonly RenderStateBlock MarkState = new RenderStateBlock(RenderStateMask.Stencil)
		{
			stencilReference = 1,
			stencilState = new StencilState(true, 255, 255, CompareFunction.Always, StencilOp.Replace)
		};
		private static readonly RenderStateBlock RedrawState = new RenderStateBlock(RenderStateMask.Stencil)
		{
			stencilReference = 1,
			stencilState = new StencilState(true, 255, 255, CompareFunction.Equal, StencilOp.Keep)
		};

		private sealed class Data
		{
			public RendererListHandle Mark, Redraw;
			public Matrix4x4 View, Oblique, Standard;
			public bool HasColor;
		}

		public Matrix4x4 View, Oblique, Standard;

		public DepthRedrawPass() => renderPassEvent = RenderPassEvent.BeforeRenderingTransparents - 1;

		public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameContext)
		{
			UniversalResourceData resources = frameContext.Get<UniversalResourceData>();
			Record(renderGraph, frameContext, resources.activeDepthTexture, TextureHandle.nullHandle);

			TextureHandle copy = resources.cameraDepthTexture;
			if (!copy.IsValid() || copy.Equals(resources.activeDepthTexture)) return;
			if (renderGraph.GetTextureDesc(copy).colorFormat == GraphicsFormat.None)
				Record(renderGraph, frameContext, copy, TextureHandle.nullHandle);
			else
				Record(renderGraph, frameContext, resources.activeDepthTexture, copy);
		}

		private void Record(RenderGraph renderGraph, ContextContainer frameContext, TextureHandle depth, TextureHandle color)
		{
			UniversalRenderingData rendering = frameContext.Get<UniversalRenderingData>();
			UniversalCameraData camera = frameContext.Get<UniversalCameraData>();
			UniversalLightData light = frameContext.Get<UniversalLightData>();

			using IRasterRenderGraphBuilder builder = renderGraph.AddRasterRenderPass<Data>("NO Reflection Depth", out Data data);
			DrawingSettings draw = RenderingUtils.CreateDrawingSettings(DepthOnlyTag, rendering, camera, light, SortingCriteria.CommonOpaque);
			data.Mark = CreateList(renderGraph, rendering, draw, MarkState);
			data.Redraw = CreateList(renderGraph, rendering, draw, RedrawState);
			data.View = View;
			data.Oblique = Oblique;
			data.Standard = Standard;
			data.HasColor = color.IsValid();
			builder.UseRendererList(in data.Mark);
			builder.UseRendererList(in data.Redraw);
			if (data.HasColor) builder.SetRenderAttachment(color, 0, AccessFlags.Write);
			builder.SetRenderAttachmentDepth(depth, AccessFlags.Write);
			builder.AllowPassCulling(false);
			builder.AllowGlobalStateModification(true);
			builder.SetRenderFunc(static (Data d, RasterGraphContext ctx) =>
			{
				float far = SystemInfo.usesReversedZBuffer ? 0f : 1f;
				Color farColor = new Color(far, far, far, far);
				RTClearFlags colorFlag = d.HasColor ? RTClearFlags.Color : RTClearFlags.None;

				ctx.cmd.ClearRenderTarget(RTClearFlags.Depth | RTClearFlags.Stencil | colorFlag, farColor, 1f, 0);
				ctx.cmd.SetViewProjectionMatrices(d.View, d.Oblique);
				ctx.cmd.DrawRendererList(d.Mark);

				ctx.cmd.ClearRenderTarget(RTClearFlags.Depth | colorFlag, farColor, 1f, 0);
				ctx.cmd.SetViewProjectionMatrices(d.View, d.Standard);
				ctx.cmd.DrawRendererList(d.Redraw);
			});
		}

		private static RendererListHandle CreateList(RenderGraph renderGraph, UniversalRenderingData rendering, DrawingSettings draw, RenderStateBlock state)
		{
			using NativeArray<RenderStateBlock> blocks = new NativeArray<RenderStateBlock>(new[] { state }, Allocator.Temp);
			using NativeArray<ShaderTagId> tags = new NativeArray<ShaderTagId>(new[] { ShaderTagId.none }, Allocator.Temp);
			RendererListParams list = new RendererListParams(rendering.cullResults, draw, OpaqueFilter)
			{
				stateBlocks = blocks,
				tagValues = tags,
				isPassTagName = false
			};
			return renderGraph.CreateRendererList(in list);
		}
	}

	private readonly MatrixPass _clipPrepass = new MatrixPass(RenderPassEvent.BeforeRenderingPrePasses);
	private readonly MatrixPass _clipOpaques = new MatrixPass(RenderPassEvent.BeforeRenderingOpaques);
	private readonly MatrixPass _restore = new MatrixPass(RenderPassEvent.BeforeRenderingSkybox);
	private readonly DepthRedrawPass _depth = new DepthRedrawPass();

	internal void Enqueue(Camera cam, UniversalAdditionalCameraData urp, Matrix4x4 obliqueProjection)
	{
		Matrix4x4 view = cam.worldToCameraMatrix;
		Matrix4x4 stdProj = cam.projectionMatrix;
		_clipPrepass.View = _clipOpaques.View = _restore.View = view;
		_clipPrepass.Projection = _clipOpaques.Projection = obliqueProjection;
		_restore.Projection = stdProj;
		_depth.View = view;
		_depth.Oblique = obliqueProjection;
		_depth.Standard = stdProj;

		ScriptableRenderer renderer = (urp != null ? urp : cam.GetUniversalAdditionalCameraData()).scriptableRenderer;
		renderer.EnqueuePass(_clipPrepass);
		renderer.EnqueuePass(_clipOpaques);
		renderer.EnqueuePass(_restore);
		renderer.EnqueuePass(_depth);
	}
}

internal sealed class NuclearOceanPlanarReflection : IDisposable
{
	private const float LodBiasScale = 0.5f;
	private const int LowestLodLevel = 7;

	private static readonly AccessTools.FieldRef<UniversalAdditionalCameraData, int> UrpRendererIndexRef =
		AccessTools.FieldRefAccess<UniversalAdditionalCameraData, int>("m_RendererIndex");

	private static int _perfRenders, _perfOverlays, _perfStartFrame;
	private static float _perfArea, _perfStart;
	private static long _perfTicks, _perfOverlayTicks;

	private readonly Vector3[] _corners = new Vector3[4];
	private readonly ReflectionClipPass _clipPass = new ReflectionClipPass();
	private readonly Action<ScriptableRenderContext, Camera> _enqueuePasses;

	private GameObject _camGo;
	private Camera _reflCam;
	private UniversalAdditionalCameraData _reflUrp;
	private Camera _cachedMainCam;
	private UniversalAdditionalCameraData _cachedMainUrp;
	private RenderTexture _reflRT, _blurTempHalf, _glowRT;
	private int _builtW, _builtH, _lastRendererIndex = int.MinValue;
	private bool _insideRender, _clip;
	private Matrix4x4 _obliqueProjection;

	internal RenderTexture ReflectionTexture => _reflRT;
	internal RenderTexture GlowTexture => _glowRT;
	internal Matrix4x4 LastReflVP { get; private set; } = Matrix4x4.identity;
	internal bool HasValidFrame { get; private set; }

	internal NuclearOceanPlanarReflection()
	{
		_enqueuePasses = (_, cam) =>
		{
			if (!ReferenceEquals(cam, _reflCam)) return;
			if (_clip) _clipPass.Enqueue(cam, _reflUrp, _obliqueProjection);
			if (LightStreaks.IsOn) LightStreaks.CaptureSky(cam, _reflUrp);
		};
	}

	internal bool RenderTimed(Camera mainCamera, WaterSheet sheet, bool forceObliqueClip = false, Rect? area = null, bool lowestDetail = false)
	{
		if (!NuclearOceanPlugin.IsDebugLogging)
			return Render(mainCamera, sheet, forceObliqueClip, area, lowestDetail);

		long start = Stopwatch.GetTimestamp();
		if (!Render(mainCamera, sheet, forceObliqueClip, area, lowestDetail)) return false;
		_perfTicks += Stopwatch.GetTimestamp() - start;
		_perfRenders++;
		return true;
	}

	internal static void CountOverlay(long ticks)
	{
		_perfOverlayTicks += ticks;
		_perfOverlays++;
	}

	internal static void LogPerf(int target)
	{
		if (!NuclearOceanPlugin.IsDebugLogging) return;
		float elapsed = Time.unscaledTime - _perfStart;
		if (elapsed < 2f) return;

		double ms = _perfRenders > 0 ? _perfTicks * 1000.0 / Stopwatch.Frequency / _perfRenders : 0.0;
		double overlayMs = _perfOverlays > 0 ? _perfOverlayTicks * 1000.0 / Stopwatch.Frequency / _perfOverlays : 0.0;
		string water = target == WaterVisibility.None ? "none" : target == WaterVisibility.Sea ? "sea" : "lake " + target;
		NuclearOceanPlugin.Log?.LogInfo(
			$"[ReflPerf] fps={(Time.frameCount - _perfStartFrame) / elapsed:F0} renders/s={_perfRenders / elapsed:F0} cpuMs/render={ms:F1} overlayMs={overlayMs:F1} water={water} area={(_perfRenders > 0 ? _perfArea / _perfRenders : 0f):P0}");
		_perfRenders = _perfOverlays = 0;
		_perfArea = 0f;
		_perfTicks = _perfOverlayTicks = 0;
		_perfStart = Time.unscaledTime;
		_perfStartFrame = Time.frameCount;
	}

	internal bool Render(Camera mainCamera, WaterSheet sheet, bool forceObliqueClip = false, Rect? area = null, bool lowestDetail = false)
	{
		HasValidFrame = false;
		if (_insideRender || (object)mainCamera == null || (UnityEngine.Object)mainCamera == null) return false;

		Transform mainTf = mainCamera.transform;
		Vector3 mainPos = mainTf.position;
		if (sheet.Above(mainPos) <= 0.15f) return false;

		float waterTop = WaterViewportTop(mainCamera, mainTf, sheet.Normal);
		if (waterTop <= 0f) return false;

		EnsureCamera();
		EnsureRenderTargets(mainCamera);
		if ((object)_reflCam == null || (object)_reflRT == null) return false;

		float x0 = 0f, y0 = 0f, x1 = 1f, y1 = waterTop;
		if (area.HasValue)
		{
			Rect a = area.Value;
			x0 = SnapDown(a.xMin, _builtW);
			x1 = 1f - SnapDown(1f - a.xMax, _builtW);
			y0 = SnapDown(a.yMin, _builtH);
			y1 = Mathf.Min(y1, 1f - SnapDown(1f - a.yMax, _builtH));
			if (x1 <= x0 || y1 <= y0) return false;
		}
		if (NuclearOceanPlugin.IsDebugLogging) _perfArea += (x1 - x0) * (y1 - y0);

		_insideRender = true;
		bool oldInvertCulling = GL.invertCulling;
		try
		{
			_reflCam.CopyFrom(mainCamera);
			_reflCam.enabled = false;
			_reflCam.targetTexture = _reflRT;
			_reflCam.useOcclusionCulling = false;
			_reflCam.allowMSAA = false;
			_reflCam.allowHDR = mainCamera.allowHDR;
			_reflCam.farClipPlane = mainCamera.farClipPlane;

			int excludeMask = PhysicsLayers.WaterMask
				| PhysicsLayers.PreCloudMask
				| PhysicsLayers.UIMask
				| PhysicsLayers.HUDMask
				| PhysicsLayers.CockpitMask
				| PhysicsLayers.ExclusionZonesMask
				| PhysicsLayers.PreviewRenderMask
				| PhysicsLayers.EditorSelectOnlyMask
				| PhysicsLayers.PPMask
				| PhysicsLayers.TargetCamPPMask;
			if (!NuclearOceanPlugin.IsRenderTerrain) excludeMask |= PhysicsLayers.StaticsMask;
			if (!NuclearOceanPlugin.IsRenderEffects) excludeMask |= PhysicsLayers.EffectsMask | PhysicsLayers.TransparentFXMask;
			_reflCam.cullingMask = mainCamera.cullingMask & ~excludeMask;

			if ((object)_reflUrp != null)
			{
				if (!ReferenceEquals(mainCamera, _cachedMainCam))
				{
					_cachedMainCam = mainCamera;
					_cachedMainUrp = mainCamera.GetComponent<UniversalAdditionalCameraData>();
				}
				if ((object)_cachedMainUrp != null && UrpRendererIndexRef != null)
				{
					int rIdx = UrpRendererIndexRef(_cachedMainUrp);
					if (rIdx != _lastRendererIndex)
					{
						_reflUrp.SetRenderer(rIdx);
						_lastRendererIndex = rIdx;
					}
				}
				_reflUrp.renderShadows = false;
				_reflUrp.renderPostProcessing = false;
				_reflUrp.requiresColorOption = CameraOverrideOption.On;
				_reflUrp.requiresDepthOption = CameraOverrideOption.On;
				_reflUrp.antialiasing = AntialiasingMode.None;
			}

			float clipOffset = NuclearOceanPlugin.ClipPlaneOffsetValue;
			Vector3 n = sheet.Normal;
			float d = -Vector3.Dot(n, sheet.Point) - clipOffset;
			Matrix4x4 reflection = CalculateReflectionMatrix(new Vector4(n.x, n.y, n.z, d));

			Matrix4x4 mainW2C = mainCamera.worldToCameraMatrix;
			Matrix4x4 mainProj = mainCamera.projectionMatrix;
			_reflCam.worldToCameraMatrix = mainW2C * reflection;
			_reflCam.transform.position = reflection.MultiplyPoint(mainPos);
			Vector3 reflFwd = Vector3.Reflect(mainTf.forward, n);
			Vector3 reflUp = Vector3.Reflect(mainTf.up, n);
			if (reflFwd.sqrMagnitude > 1e-6f && reflUp.sqrMagnitude > 1e-6f)
				_reflCam.transform.rotation = Quaternion.LookRotation(reflFwd, reflUp);

			LastReflVP = mainProj * mainW2C;

			LevelInfo lvl = NetworkSceneSingleton<LevelInfo>.i;
			bool useVolumetricClouds = (object)lvl != null && (UnityEngine.Object)lvl != null && lvl.useVolumetricClouds;

			float wRect = x1 - x0, hRect = y1 - y0;
			_reflCam.rect = new Rect(x0, y0, wRect, hRect);
			if (x0 == 0f && y0 == 0f && x1 == 1f && y1 == 1f)
			{
				_reflCam.projectionMatrix = mainProj;
			}
			else
			{
				Matrix4x4 crop = Matrix4x4.identity;
				crop.m00 = 1f / wRect;
				crop.m03 = (1f - x0 - x1) / wRect;
				crop.m11 = 1f / hRect;
				crop.m13 = (1f - y0 - y1) / hRect;
				_reflCam.projectionMatrix = crop * mainProj;
			}

			_clip = forceObliqueClip || !useVolumetricClouds;
			if (_clip)
			{
				Vector4 clipPlane = CameraSpacePlane(_reflCam, sheet.Point, n, 1f, clipOffset);
				_obliqueProjection = _reflCam.CalculateObliqueMatrix(clipPlane);
			}

			GL.invertCulling = true;
			RenderPipelineManager.beginCameraRendering += _enqueuePasses;
			float lodBias = QualitySettings.lodBias;
			int maxLodLevel = QualitySettings.maximumLODLevel;
			QualitySettings.lodBias = lodBias * LodBiasScale;
			if (lowestDetail) QualitySettings.maximumLODLevel = LowestLodLevel;
			try
			{
				_reflCam.Render();
			}
			finally
			{
				RenderPipelineManager.beginCameraRendering -= _enqueuePasses;
				QualitySettings.lodBias = lodBias;
				QualitySettings.maximumLODLevel = maxLodLevel;
			}
			GL.invertCulling = oldInvertCulling;

			if (LightStreaks.IsOn) CaptureGlow(mainCamera, new Vector4(x0, y0, x1, y1));
			ApplyNuclearOceanBlur(NuclearOceanPlugin.BlurIterationsValue);
			HasValidFrame = true;
			return true;
		}
		catch (Exception ex)
		{
			GL.invertCulling = oldInvertCulling;
			if (NuclearOceanPlugin.IsDebugLogging)
				NuclearOceanPlugin.Log?.LogWarning($"[NuclearOceanPlanarReflection] Render failed: {ex.Message}");
			return false;
		}
		finally
		{
			_insideRender = false;
		}
	}

	private static float SnapDown(float v, int pixels) =>
		Mathf.Clamp01(Mathf.Floor((v * pixels - 16f) * (1f / 64f)) * 64f / pixels);

	private float WaterViewportTop(Camera cam, Transform camTf, Vector3 up)
	{
		cam.CalculateFrustumCorners(new Rect(0f, 0f, 1f, 1f), 1f, Camera.MonoOrStereoscopicEye.Mono, _corners);
		float top = 0f;
		for (int side = 0; side < 2; side++)
		{
			float bottomY = Vector3.Dot(camTf.TransformDirection(_corners[side == 0 ? 0 : 3]), up);
			float topY = Vector3.Dot(camTf.TransformDirection(_corners[side == 0 ? 1 : 2]), up);
			if (topY < 0f) return 1f;
			if (bottomY < 0f) top = Mathf.Max(top, bottomY / (bottomY - topY));
		}
		return top > 0f ? Mathf.Min(1f, top + 0.03f) : 0f;
	}

	private void CaptureGlow(Camera mainCamera, Vector4 area)
	{
		if ((object)_glowRT == null) _glowRT = LightStreaks.CreateGlow(mainCamera);
		LightStreaks.Capture(_reflRT, _glowRT, area);
	}

	private void ApplyNuclearOceanBlur(int iterations)
	{
		if (iterations <= 0) return;

		if ((object)_blurTempHalf == null)
		{
			RenderTextureFormat fmt = SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.RGB111110Float)
				? RenderTextureFormat.RGB111110Float
				: RenderTextureFormat.ARGB32;
			_blurTempHalf = CreateRT(Mathf.Max(128, _builtW / 2), Mathf.Max(72, _builtH / 2), 0, fmt, "SP_ReflBlurHalf");
		}

		for (int i = 0; i < iterations; i++)
		{
			Graphics.Blit(_reflRT, _blurTempHalf);
			Graphics.Blit(_blurTempHalf, _reflRT);
		}
	}

	private void EnsureCamera()
	{
		if ((object)_reflCam != null && (UnityEngine.Object)_reflCam != null) return;

		_camGo = new GameObject("NuclearOceanPlanarReflectionCam") { hideFlags = HideFlags.HideAndDontSave };
		_reflCam = _camGo.AddComponent<Camera>();
		_reflCam.enabled = false;
		_reflUrp = _camGo.AddComponent<UniversalAdditionalCameraData>();
		_camGo.AddComponent<VolumetricCloudCamera>();
	}

	private void EnsureRenderTargets(Camera mainCamera)
	{
		int scaleDiv = NuclearOceanPlugin.ReflectionResolutionValue switch { 0 => 4, 2 => 1, _ => 2 };
		int w = Mathf.Clamp(mainCamera.pixelWidth / scaleDiv, 256, 2560);
		int h = Mathf.Clamp(mainCamera.pixelHeight / scaleDiv, 144, 1440);
		if ((object)_reflRT != null && _builtW == w && _builtH == h) return;

		ReleaseRenderTargets();
		_builtW = w;
		_builtH = h;

		RenderTextureFormat fmt = SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.RGB111110Float)
			? RenderTextureFormat.RGB111110Float
			: RenderTextureFormat.ARGB32;
		_reflRT = CreateRT(w, h, 24, fmt, "SP_PlanarReflectionRT");
	}

	private static RenderTexture CreateRT(int w, int h, int depth, RenderTextureFormat fmt, string name)
	{
		RenderTexture rt = new RenderTexture(w, h, depth, fmt)
		{
			name = name,
			filterMode = FilterMode.Bilinear,
			wrapMode = TextureWrapMode.Clamp,
			useMipMap = false,
			autoGenerateMips = false,
			hideFlags = HideFlags.HideAndDontSave
		};
		rt.Create();
		return rt;
	}

	private static Matrix4x4 CalculateReflectionMatrix(Vector4 plane)
	{
		Matrix4x4 m = Matrix4x4.identity;
		m.m00 = 1f - 2f * plane.x * plane.x;
		m.m01 = -2f * plane.x * plane.y;
		m.m02 = -2f * plane.x * plane.z;
		m.m03 = -2f * plane.w * plane.x;

		m.m10 = -2f * plane.y * plane.x;
		m.m11 = 1f - 2f * plane.y * plane.y;
		m.m12 = -2f * plane.y * plane.z;
		m.m13 = -2f * plane.w * plane.y;

		m.m20 = -2f * plane.z * plane.x;
		m.m21 = -2f * plane.z * plane.y;
		m.m22 = 1f - 2f * plane.z * plane.z;
		m.m23 = -2f * plane.w * plane.z;
		return m;
	}

	private static Vector4 CameraSpacePlane(Camera cam, Vector3 pos, Vector3 normal, float sideSign, float clipOffset)
	{
		Vector3 offsetPos = pos + normal * clipOffset;
		Matrix4x4 m = cam.worldToCameraMatrix;
		Vector3 cPos = m.MultiplyPoint(offsetPos);
		Vector3 cNormal = m.MultiplyVector(normal).normalized * sideSign;
		return new Vector4(cNormal.x, cNormal.y, cNormal.z, -Vector3.Dot(cPos, cNormal));
	}

	private void ReleaseRenderTargets()
	{
		ReleaseRT(ref _reflRT);
		ReleaseRT(ref _blurTempHalf);
		ReleaseRT(ref _glowRT);
	}

	private static void ReleaseRT(ref RenderTexture rt)
	{
		if ((object)rt == null) return;
		rt.Release();
		UnityEngine.Object.Destroy(rt);
		rt = null;
	}

	public void Dispose()
	{
		ReleaseRenderTargets();
		if ((object)_camGo != null && (UnityEngine.Object)_camGo != null)
		{
			UnityEngine.Object.Destroy(_camGo);
			_camGo = null;
			_reflCam = null;
			_reflUrp = null;
		}
		_cachedMainCam = null;
		_cachedMainUrp = null;
	}
}
