using System;
using HarmonyLib;
using NuclearOption.Effects.VolumetricClouds;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
namespace NuclearOcean
{
    internal sealed class NuclearOceanPlanarReflection : IDisposable
    {
        private const float ClipPlaneOffset = 0.07f;
        private static readonly AccessTools.FieldRef<UniversalAdditionalCameraData, int> UrpRendererIndexRef =
            AccessTools.FieldRefAccess<UniversalAdditionalCameraData, int>("m_RendererIndex");
        private readonly Vector3[] _corners = new Vector3[4];
        private GameObject _camGo;
        private Camera _reflCam;
        private RenderTexture _reflRT;
        private RenderTexture _blurTempHalf;
        private int _builtW;
        private int _builtH;
        private int _lastRendererIndex = int.MinValue;
        private bool _insideRender;
        private readonly ReflectionClipPass _clipPass = new ReflectionClipPass();
        private readonly Action<ScriptableRenderContext, Camera> _enqueueClip;
        private Matrix4x4 _obliqueProjection;
        internal NuclearOceanPlanarReflection()
        {
            _enqueueClip = (_, cam) =>
            {
                if (ReferenceEquals(cam, _reflCam)) _clipPass.Enqueue(cam, _obliqueProjection);
            };
        }
        internal RenderTexture ReflectionTexture => _reflRT;
        internal Matrix4x4 LastReflVP { get; private set; } = Matrix4x4.identity;
        internal bool HasValidFrame { get; private set; }
        private const float LodBiasScale = 0.5f;
        private const int LowestLodLevel = 7;
        private static int _perfRenders;
        private static float _perfArea;
        private static long _perfTicks;
        private static float _perfStart;
        private static long _perfOverlayTicks;
        private static int _perfOverlays;
        private static int _perfStartFrame;
        internal bool RenderTimed(Camera mainCamera, WaterSheet sheet, bool forceObliqueClip = false, Rect? area = null, bool lowestDetail = false)
        {
            long start = System.Diagnostics.Stopwatch.GetTimestamp();
            if (!Render(mainCamera, sheet, forceObliqueClip, area, lowestDetail)) return false;
            _perfTicks += System.Diagnostics.Stopwatch.GetTimestamp() - start;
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
            float elapsed = Time.unscaledTime - _perfStart;
            if (!NuclearOceanPlugin.IsDebugLogging || elapsed < 2f) return;
            double ms = _perfRenders > 0 ? _perfTicks * 1000.0 / System.Diagnostics.Stopwatch.Frequency / _perfRenders : 0.0;
            double overlayMs = _perfOverlays > 0 ? _perfOverlayTicks * 1000.0 / System.Diagnostics.Stopwatch.Frequency / _perfOverlays : 0.0;
            string water = target == WaterVisibility.None ? "none" : target == WaterVisibility.Sea ? "sea" : "lake " + target;
            NuclearOceanPlugin.Log?.LogInfo(
                $"[ReflPerf] fps={(Time.frameCount - _perfStartFrame) / elapsed:F0} renders/s={_perfRenders / elapsed:F0} cpuMs/render={ms:F1} overlayMs={overlayMs:F1} water={water} area={(_perfRenders > 0 ? _perfArea / _perfRenders : 0f):P0}");
            _perfRenders = 0;
            _perfArea = 0f;
            _perfTicks = 0;
            _perfOverlayTicks = 0;
            _perfOverlays = 0;
            _perfStart = Time.unscaledTime;
            _perfStartFrame = Time.frameCount;
        }
        internal bool Render(Camera mainCamera, WaterSheet sheet, bool forceObliqueClip = false, Rect? area = null, bool lowestDetail = false)
        {
            HasValidFrame = false;
            if (_insideRender || (object)mainCamera == null || (UnityEngine.Object)mainCamera == null)
            {
                return false;
            }
            if (sheet.Above(mainCamera.transform.position) <= 0.15f)
            {
                return false;
            }
            float waterTop = WaterViewportTop(mainCamera, sheet.Normal);
            if (waterTop <= 0f)
            {
                return false;
            }
            EnsureCamera();
            EnsureRenderTargets(mainCamera);
            if ((object)_reflCam == null || (object)_reflRT == null)
            {
                return false;
            }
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
            _perfArea += (x1 - x0) * (y1 - y0);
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
                if (!NuclearOceanPlugin.IsRenderTerrain)
                {
                    excludeMask |= PhysicsLayers.StaticsMask;
                }
                if (!NuclearOceanPlugin.IsRenderEffects)
                {
                    excludeMask |= PhysicsLayers.EffectsMask | PhysicsLayers.TransparentFXMask;
                }
                _reflCam.cullingMask = mainCamera.cullingMask & ~excludeMask;
                UniversalAdditionalCameraData urp = _reflCam.GetComponent<UniversalAdditionalCameraData>();
                if ((object)urp != null)
                {
                    UniversalAdditionalCameraData mainUrp = mainCamera.GetComponent<UniversalAdditionalCameraData>();
                    if ((object)mainUrp != null && UrpRendererIndexRef != null)
                    {
                        int rIdx = UrpRendererIndexRef(mainUrp);
                        if (rIdx != _lastRendererIndex)
                        {
                            urp.SetRenderer(rIdx);
                            _lastRendererIndex = rIdx;
                        }
                    }
                    urp.renderShadows = false;
                    urp.renderPostProcessing = false;
                    urp.requiresColorOption = CameraOverrideOption.On;
                    urp.requiresDepthOption = CameraOverrideOption.On;
                    urp.antialiasing = AntialiasingMode.None;
                }
                float clipOffset = NuclearOceanPlugin.ClipPlaneOffsetValue;
                Vector3 n = sheet.Normal;
                float d = -Vector3.Dot(n, sheet.Point) - clipOffset;
                Vector4 reflPlane = new Vector4(n.x, n.y, n.z, d);
                Matrix4x4 reflection = CalculateReflectionMatrix(reflPlane);
                _reflCam.worldToCameraMatrix = mainCamera.worldToCameraMatrix * reflection;
                Vector3 reflPos = reflection.MultiplyPoint(mainCamera.transform.position);
                _reflCam.transform.position = reflPos;
                Vector3 mainFwd = mainCamera.transform.forward;
                Vector3 mainUp = mainCamera.transform.up;
                Vector3 reflFwd = Vector3.Reflect(mainFwd, n);
                Vector3 reflUp = Vector3.Reflect(mainUp, n);
                if (reflFwd.sqrMagnitude > 1e-6f && reflUp.sqrMagnitude > 1e-6f)
                {
                    _reflCam.transform.rotation = Quaternion.LookRotation(reflFwd, reflUp);
                }
                LastReflVP = mainCamera.projectionMatrix * mainCamera.worldToCameraMatrix;
                LevelInfo lvl = NetworkSceneSingleton<LevelInfo>.i;
                bool useVolumetricClouds = (object)lvl != null && (UnityEngine.Object)lvl != null && lvl.useVolumetricClouds;
                Matrix4x4 crop = Matrix4x4.identity;
                crop.m00 = 1f / (x1 - x0);
                crop.m03 = (1f - x0 - x1) / (x1 - x0);
                crop.m11 = 1f / (y1 - y0);
                crop.m13 = (1f - y0 - y1) / (y1 - y0);
                _reflCam.rect = new Rect(x0, y0, x1 - x0, y1 - y0);
                _reflCam.projectionMatrix = crop * mainCamera.projectionMatrix;
                bool clip = forceObliqueClip || !useVolumetricClouds;
                if (clip)
                {
                    Vector4 clipPlane = CameraSpacePlane(_reflCam, sheet.Point, n, 1f, clipOffset);
                    _obliqueProjection = _reflCam.CalculateObliqueMatrix(clipPlane);
                }
                GL.invertCulling = true;
                if (clip) RenderPipelineManager.beginCameraRendering += _enqueueClip;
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
                    if (clip) RenderPipelineManager.beginCameraRendering -= _enqueueClip;
                    QualitySettings.lodBias = lodBias;
                    QualitySettings.maximumLODLevel = maxLodLevel;
                }
                GL.invertCulling = oldInvertCulling;
                ApplyNuclearOceanBlur(NuclearOceanPlugin.BlurIterationsValue);
                HasValidFrame = true;
                return true;
            }
            catch (Exception ex)
            {
                GL.invertCulling = oldInvertCulling;
                if (NuclearOceanPlugin.IsDebugLogging)
                {
                    NuclearOceanPlugin.Log?.LogWarning($"[NuclearOceanPlanarReflection] Render failed: {ex.Message}");
                }
                return false;
            }
            finally
            {
                _insideRender = false;
            }
        }
        private static float SnapDown(float v, int pixels) =>
            Mathf.Clamp01(Mathf.Floor((v * pixels - 16f) / 64f) * 64f / pixels);
        private float WaterViewportTop(Camera cam, Vector3 up)
        {
            cam.CalculateFrustumCorners(new Rect(0f, 0f, 1f, 1f), 1f, Camera.MonoOrStereoscopicEye.Mono, _corners);
            float top = 0f;
            for (int side = 0; side < 2; side++)
            {
                float bottomY = Vector3.Dot(cam.transform.TransformDirection(_corners[side == 0 ? 0 : 3]), up);
                float topY = Vector3.Dot(cam.transform.TransformDirection(_corners[side == 0 ? 1 : 2]), up);
                if (topY < 0f) return 1f;
                if (bottomY < 0f) top = Mathf.Max(top, bottomY / (bottomY - topY));
            }
            return top > 0f ? Mathf.Min(1f, top + 0.03f) : 0f;
        }
        private void ApplyNuclearOceanBlur(int iterations)
        {
            if (iterations <= 0)
            {
                return;
            }
            if ((object)_blurTempHalf == null)
            {
                RenderTextureFormat fmt = SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.RGB111110Float)
                    ? RenderTextureFormat.RGB111110Float
                    : RenderTextureFormat.ARGB32;
                _blurTempHalf = CreateRT(Mathf.Max(128, _builtW / 2), Mathf.Max(72, _builtH / 2), 0, fmt, "SP_ReflBlurHalf");
            }
            int passes = iterations;
            for (int i = 0; i < passes; i++)
            {
                Graphics.Blit(_reflRT, _blurTempHalf);
                Graphics.Blit(_blurTempHalf, _reflRT);
            }
        }
        private void EnsureCamera()
        {
            if ((object)_reflCam != null && (UnityEngine.Object)_reflCam != null)
            {
                return;
            }
            _camGo = new GameObject("NuclearOceanPlanarReflectionCam")
            {
                hideFlags = HideFlags.HideAndDontSave
            };
            _reflCam = _camGo.AddComponent<Camera>();
            _reflCam.enabled = false;
            _camGo.AddComponent<UniversalAdditionalCameraData>();
            _camGo.AddComponent<VolumetricCloudCamera>();
        }
        private void EnsureRenderTargets(Camera mainCamera)
        {
            int scaleDiv = NuclearOceanPlugin.ReflectionResolutionValue switch
            {
                0 => 4,
                2 => 1,
                _ => 2
            };
            int w = Mathf.Clamp(mainCamera.pixelWidth / scaleDiv, 256, 2560);
            int h = Mathf.Clamp(mainCamera.pixelHeight / scaleDiv, 144, 1440);
            if ((object)_reflRT != null && _builtW == w && _builtH == h)
            {
                return;
            }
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
        }
        private static void ReleaseRT(ref RenderTexture rt)
        {
            if ((object)rt != null)
            {
                rt.Release();
                UnityEngine.Object.Destroy(rt);
                rt = null;
            }
        }
        public void Dispose()
        {
            ReleaseRenderTargets();
            if ((object)_camGo != null && (UnityEngine.Object)_camGo != null)
            {
                UnityEngine.Object.Destroy(_camGo);
                _camGo = null;
                _reflCam = null;
            }
        }
    }
}