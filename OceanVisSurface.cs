using System;
using UnityEngine;
using UnityEngine.Rendering;
namespace NuclearOcean
{
    internal sealed class OceanVisSurface : IDisposable
    {
        private static readonly int PropSrcBlend = Shader.PropertyToID("_SrcBlend");
        private static readonly int PropDstBlend = Shader.PropertyToID("_DstBlend");
        private static readonly int PropZTest = Shader.PropertyToID("_ZTest");
        private static readonly int PropZWrite = Shader.PropertyToID("_ZWrite");
        private NuclearOceanPlanarReflection _reflection;
        private ScreenReflectionGrid _grid;
        private Material _reflMat;
        private bool _usesBaseMap;
        private bool _hasFrame;
        private float _lastPlaneY;
        private float _nextDiagLogTime;
        private Matrix4x4 _lastLateUpdateVP = Matrix4x4.identity;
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
            if (!seaWins || !ShouldBeActive || !NuclearOceanPlugin.IsReflectionsEnabled ||
                (object)cam == null || (UnityEngine.Object)cam == null ||
                cam.cameraType != CameraType.Game || !ReferenceEquals(cam, Camera.main) ||
                _reflection == null || (object)_reflMat == null || (UnityEngine.Object)_reflMat == null)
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
                    _lastLateUpdateVP = _reflection.LastReflVP;
                    NuclearOceanRenderer.SetMatTexture(_reflMat, _usesBaseMap, rt);
                }
            }
        }
        internal void UpdateAndPrepare(Camera cam, Vector3 camPos, Color envReflTint, float envReflInt, float stormFactor)
        {
            if (!ShouldBeActive || !NuclearOceanPlugin.IsReflectionsEnabled ||
                (object)cam == null || (UnityEngine.Object)cam == null ||
                cam.cameraType != CameraType.Game || !ReferenceEquals(cam, Camera.main) ||
                !_hasFrame || _reflection == null || !_reflection.HasValidFrame || _grid == null ||
                (object)_reflMat == null || (UnityEngine.Object)_reflMat == null)
            {
                SetVisible(false);
                return;
            }
            RenderTexture rt = _reflection.ReflectionTexture;
            float planeY = Datum.originPosition.y;
            float altFade = Mathf.Clamp01((camPos.y - (planeY + 0.25f)) / 4.0f);
            if ((object)rt == null || !rt.IsCreated() || Mathf.Abs(_lastPlaneY - planeY) > 1.0f || altFade <= 0.001f)
            {
                SetVisible(false);
                return;
            }
            float reflMaster = Mathf.Max(0f,
                NuclearOceanPlugin.ReflectionIntensityValue * (envReflInt / 0.75f) * (1f - stormFactor * 0.30f));
            _grid.Project(cam, camPos, planeY, envReflTint, reflMaster, altFade);
            if (NuclearOceanPlugin.IsDebugLogging && Time.unscaledTime >= _nextDiagLogTime)
            {
                _nextDiagLogTime = Time.unscaledTime + 2.0f;
                Matrix4x4 rvp = cam.projectionMatrix * cam.worldToCameraMatrix;
                float deltaMat = 0f;
                for (int i = 0; i < 16; i++) deltaMat = Mathf.Max(deltaMat, Mathf.Abs(_lastLateUpdateVP[i] - rvp[i]));
                NuclearOceanPlugin.Log?.LogInfo(
                    $"[OceanVisDiag] grid=screen{ScreenReflectionGrid.Cells} planeY={planeY:F2} camPos={camPos} camEuler={cam.transform.eulerAngles} " +
                    $"rt={rt.width}x{rt.height} reflMaster={reflMaster:F2} deltaMatrix={deltaMat:F5}");
            }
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
}