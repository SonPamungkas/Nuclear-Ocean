using System;
using HarmonyLib;
using NuclearOption.Effects.VolumetricClouds;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace NuclearOcean
{
    
    
    
    
    
    
    
    internal sealed class NuclearOceanPlanarReflection : IDisposable
    {
        private const float ClipPlaneOffset = 0.07f;

        private static readonly AccessTools.FieldRef<UniversalAdditionalCameraData, int> UrpRendererIndexRef =
            AccessTools.FieldRefAccess<UniversalAdditionalCameraData, int>("m_RendererIndex");

        private GameObject _camGo;
        private Camera _reflCam;
        private VolumetricCloudCamera _vcc;
        private RenderTexture _reflRT;
        private RenderTexture _terrainRT;
        private RenderTexture _blurTempHalf;
        private Material _compositeMat;
        private int _builtW;
        private int _builtH;
        private int _lastRendererIndex = int.MinValue;
        private bool _insideRender;

        internal RenderTexture ReflectionTexture => _reflRT;
        internal Matrix4x4 LastReflVP { get; private set; } = Matrix4x4.identity;
        internal bool HasValidFrame { get; private set; }

        internal bool Render(Camera mainCamera, float seaY, bool forceObliqueClip = false)
        {
            HasValidFrame = false;
            if (_insideRender || (object)mainCamera == null || (UnityEngine.Object)mainCamera == null)
            {
                return false;
            }

            
            if (mainCamera.transform.position.y <= seaY + 0.15f)
            {
                return false;
            }

            EnsureCamera();
            EnsureRenderTargets(mainCamera);
            if ((object)_reflCam == null || (object)_reflRT == null)
            {
                return false;
            }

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
                float d = -seaY - clipOffset;
                Vector4 reflPlane = new Vector4(0f, 1f, 0f, d);
                Matrix4x4 reflection = CalculateReflectionMatrix(reflPlane);

                _reflCam.worldToCameraMatrix = mainCamera.worldToCameraMatrix * reflection;
                Vector3 reflPos = reflection.MultiplyPoint(mainCamera.transform.position);
                _reflCam.transform.position = reflPos;
                Vector3 mainFwd = mainCamera.transform.forward;
                Vector3 mainUp = mainCamera.transform.up;
                Vector3 reflFwd = new Vector3(mainFwd.x, -mainFwd.y, mainFwd.z);
                Vector3 reflUp = new Vector3(mainUp.x, -mainUp.y, mainUp.z);
                if (reflFwd.sqrMagnitude > 1e-6f && reflUp.sqrMagnitude > 1e-6f)
                {
                    _reflCam.transform.rotation = Quaternion.LookRotation(reflFwd, reflUp);
                }

                
                
                
                LastReflVP = mainCamera.projectionMatrix * mainCamera.worldToCameraMatrix;

                LevelInfo lvl = NetworkSceneSingleton<LevelInfo>.i;
                bool useVolumetricClouds = (object)lvl != null && (UnityEngine.Object)lvl != null && lvl.useVolumetricClouds;
                int normalMask = _reflCam.cullingMask;
                CameraClearFlags normalClear = mainCamera.clearFlags;
                VolumetricCloudCamera vcc = _vcc;

                GL.invertCulling = true;
                if (useVolumetricClouds && forceObliqueClip)
                {
                    EnsureTerrainRT();
                    try
                    {
                        
                        _reflCam.targetTexture = _reflRT;
                        _reflCam.projectionMatrix = mainCamera.projectionMatrix;
                        _reflCam.clearFlags = CameraClearFlags.Skybox;
                        _reflCam.cullingMask = 0;
                        if ((object)vcc != null) vcc.enabled = true;
                        _reflCam.Render();

                        
                        if ((object)_terrainRT != null)
                        {
                            _reflCam.targetTexture = _terrainRT;
                            _reflCam.clearFlags = CameraClearFlags.SolidColor;
                            _reflCam.backgroundColor = new Color(0f, 0f, 0f, 0f);
                            Vector4 clipPlane = CameraSpacePlane(_reflCam, new Vector3(0f, seaY, 0f), Vector3.up, 1f, clipOffset);
                            _reflCam.projectionMatrix = _reflCam.CalculateObliqueMatrix(clipPlane);
                            _reflCam.cullingMask = normalMask;
                            if ((object)vcc != null) vcc.enabled = false;
                            _reflCam.Render();

                            
                            EnsureCompositeMaterial();
                            if ((object)_compositeMat != null)
                            {
                                Graphics.Blit(_terrainRT, _reflRT, _compositeMat);
                            }
                        }
                    }
                    finally
                    {
                        _reflCam.targetTexture = _reflRT;
                        if ((object)vcc != null) vcc.enabled = true;
                        _reflCam.clearFlags = normalClear;
                        _reflCam.cullingMask = normalMask;
                    }
                }
                else
                {
                    if (useVolumetricClouds)
                    {
                        _reflCam.projectionMatrix = mainCamera.projectionMatrix;
                    }
                    else
                    {
                        Vector4 clipPlane = CameraSpacePlane(_reflCam, new Vector3(0f, seaY, 0f), Vector3.up, 1f, clipOffset);
                        _reflCam.projectionMatrix = _reflCam.CalculateObliqueMatrix(clipPlane);
                    }
                    _reflCam.Render();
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

            
            int passes = Mathf.Min(iterations, 2);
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
            _vcc = _camGo.AddComponent<VolumetricCloudCamera>();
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

        private void EnsureTerrainRT()
        {
            if ((object)_terrainRT != null && _terrainRT.width == _builtW && _terrainRT.height == _builtH)
            {
                return;
            }
            ReleaseRT(ref _terrainRT);
            RenderTextureFormat terrainFmt = SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.DefaultHDR)
                ? RenderTextureFormat.DefaultHDR
                : RenderTextureFormat.ARGB32;
            _terrainRT = CreateRT(_builtW, _builtH, 24, terrainFmt, "SP_PlanarTerrainRT");
        }

        private void EnsureCompositeMaterial()
        {
            if ((object)_compositeMat != null && (UnityEngine.Object)_compositeMat != null)
            {
                return;
            }
            Shader s = Shader.Find("Sprites/Default");
            if ((object)s == null) s = Shader.Find("Unlit/Transparent");
            if ((object)s == null) s = Shader.Find("Universal Render Pipeline/Unlit");
            if ((object)s != null)
            {
                _compositeMat = new Material(s)
                {
                    name = "NO_PlanarReflComposite",
                    hideFlags = HideFlags.HideAndDontSave
                };
                if (_compositeMat.HasProperty("_SrcBlend")) _compositeMat.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
                if (_compositeMat.HasProperty("_DstBlend")) _compositeMat.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                if (_compositeMat.HasProperty("_ZWrite")) _compositeMat.SetFloat("_ZWrite", 0f);
                if (_compositeMat.HasProperty("_ZTest")) _compositeMat.SetFloat("_ZTest", (float)UnityEngine.Rendering.CompareFunction.Always);
            }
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
            ReleaseRT(ref _terrainRT);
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
            if ((object)_compositeMat != null && (UnityEngine.Object)_compositeMat != null)
            {
                UnityEngine.Object.Destroy(_compositeMat);
                _compositeMat = null;
            }
            if ((object)_camGo != null && (UnityEngine.Object)_camGo != null)
            {
                UnityEngine.Object.Destroy(_camGo);
                _camGo = null;
                _reflCam = null;
            }
        }
    }
}
