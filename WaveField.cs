using UnityEngine;
using NuclearOcean.NuclearOceanFoam;
namespace NuclearOcean
{
    internal static class WaveField
    {
        internal static readonly CetoFftOcean Fft = new CetoFftOcean();
        private static float _simTime;
        private static float _lastUnityTime = -1f;
        private static int _lastUpdateFrame = -1;
        internal static int FftGridSize => CetoFftOcean.Size;
        internal static float ActiveGridSize1 => Fft.ActiveGridSize1;
        internal static float ActiveGridSize2 => Fft.ActiveGridSize2;
        internal static float MaxDisplacementY => Fft.MaxDisplacementY + 2.5f + NuclearOceanOverlaySystem.MaxActiveWaveHeight;
        internal static float CurrentSeaState { get; private set; } = 3f;
        internal static Vector2 WindDirectionXZ { get; private set; } = new Vector2(0.7071f, 0.7071f);
        internal static float SimTime => _simTime;
        internal static void Reset()
        {
            _simTime = 0f;
            _lastUnityTime = -1f;
            _lastUpdateFrame = -1;
            NuclearOceanOverlaySystem.Clear();
            ShipHullState.ClearActiveRegistry();
            ShallowDepthField.Reset();
            NuclearOceanFoamTranslator.Reset();
        }
        internal static void EnsureUpdatedForFixedStep()
        {
            EnsureUpdated();
        }
        internal static void EnsureUpdatedForVisualFrame()
        {
            EnsureUpdated();
        }
        private static void EnsureUpdated()
        {
            int frame = Time.frameCount;
            if (frame == _lastUpdateFrame)
            {
                return;
            }
            _lastUpdateFrame = frame;
            float now = Time.time;
            float dt = _lastUnityTime < 0f ? 0f : Mathf.Clamp(now - _lastUnityTime, 0f, 0.10f);
            _lastUnityTime = now;
            StepOcean(dt);
        }
        private static void StepOcean(float dt)
        {
            _simTime += dt;
            RefreshWeatherState();
            Fft.Update(_simTime, CurrentSeaState, WindDirectionXZ, 1.0f);
            NuclearOceanOverlaySystem.Update(_simTime);
        }
        private static void RefreshWeatherState()
        {
            LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
            if ((object)level != null && (UnityEngine.Object)level != null)
            {
                Vector3 wind = level.windVelocity;
                float wMag = Mathf.Sqrt(wind.x * wind.x + wind.z * wind.z);
                if (wMag > 0.1f)
                {
                    WindDirectionXZ = new Vector2(wind.x / wMag, wind.z / wMag);
                }
                if (NuclearOceanPlugin.IsAutoSeaState)
                {
                    float windSS = Mathf.Pow(Mathf.Max(wMag, 0.2f) / 0.836f, 0.6667f);
                    float condBoost = Mathf.Clamp01(level.conditions) * 1.0f;
                    CurrentSeaState = Mathf.Clamp(windSS + condBoost, 0.5f, 11f);
                }
                else
                {
                    CurrentSeaState = NuclearOceanPlugin.SeaStateValue;
                }
            }
            else
            {
                CurrentSeaState = NuclearOceanPlugin.SeaStateValue;
            }
        }
        internal static float SampleHeight(float gx, float gz)
        {
            ShallowDepthField.SampleShallow(gx, gz, out float shallowScale, out _, out _, out float depthM, out float sdx, out float sdz);
            float bend = 1f - shallowScale;
            float sx = gx - sdx * (depthM * 0.85f * bend);
            float sz = gz - sdz * (depthM * 0.85f * bend);
            float h = Fft.SampleHeightOnly(sx, sz) * shallowScale;
            float slx = 0f, slz = 0f, foam = 0f, wakeFoam = 0f;
            NuclearOceanOverlaySystem.SampleHeightAndSlopes(gx, gz, ref h, ref slx, ref slz, ref foam, ref wakeFoam);
            return h;
        }
        internal static void SamplePhysics(float gx, float gz, out float height, out float slopeX, out float slopeZ, out float velY)
        {
            ShallowDepthField.SampleShallow(gx, gz, out float shallowScale, out _, out _, out float depthM, out float sdx, out float sdz);
            float bend = 1f - shallowScale;
            float sx = gx - sdx * (depthM * 0.85f * bend);
            float sz = gz - sdz * (depthM * 0.85f * bend);
            Fft.SamplePhysics(sx, sz, out height, out slopeX, out slopeZ, out velY);
            height *= shallowScale;
            slopeX *= shallowScale;
            slopeZ *= shallowScale;
            velY *= shallowScale * (1f + bend);
            float foam = 0f, wakeFoam = 0f;
            float ovVx = 0f, ovVy = 0f, ovVz = 0f;
            NuclearOceanOverlaySystem.SampleHeightSlopesAndVel(gx, gz, ref height, ref slopeX, ref slopeZ, ref ovVx, ref ovVy, ref ovVz, ref foam, ref wakeFoam);
            velY += ovVy;
        }
        internal static void SampleShipPhysics(float gx, float gz, float chopWeight, out float height, out float velY)
        {
            ShallowDepthField.SampleShallow(gx, gz, out float shallowScale, out _, out _, out float depthM, out float sdx, out float sdz);
            float bend = 1f - shallowScale;
            float sx = gx - sdx * (depthM * 0.85f * bend);
            float sz = gz - sdz * (depthM * 0.85f * bend);
            Fft.SamplePhysicsFiltered(sx, sz, chopWeight, out height, out velY);
            height *= shallowScale;
            velY *= shallowScale * (1f + bend);
            float slx = 0f, slz = 0f, foam = 0f, wakeFoam = 0f;
            float ovVx = 0f, ovVy = 0f, ovVz = 0f;
            NuclearOceanOverlaySystem.SampleHeightSlopesAndVel(gx, gz, ref height, ref slx, ref slz, ref ovVx, ref ovVy, ref ovVz, ref foam, ref wakeFoam);
            velY += ovVy;
        }
        internal static void SampleShipFootprintPhysics(
            float gx, float gz, float patchSpan, float chopWeight,
            out float height, out float slopeX, out float slopeZ,
            out float velX, out float velY, out float velZ)
        {
            ShallowDepthField.SampleShallow(gx, gz, out float shallowScale, out _, out _, out float depthM, out float sdx, out float sdz);
            float bend = 1f - shallowScale;
            float sx = gx - sdx * (depthM * 0.85f * bend);
            float sz = gz - sdz * (depthM * 0.85f * bend);
            Fft.SampleShipFootprintFast(sx, sz, patchSpan, chopWeight, out height, out slopeX, out slopeZ, out velY);
            height *= shallowScale;
            slopeX *= shallowScale;
            slopeZ *= shallowScale;
            float speedMult = 1f + bend;
            velY *= shallowScale * speedMult;
            Vector2 wDir = WindDirectionXZ;
            float bx = wDir.x * shallowScale + sdx * bend;
            float bz = wDir.y * shallowScale + sdz * bend;
            float bLen = Mathf.Sqrt(bx * bx + bz * bz);
            if (bLen > 1e-4f) { bx /= bLen; bz /= bLen; } else { bx = wDir.x; bz = wDir.y; }
            float openHorizSurge = Mathf.Clamp(height * 0.72f * speedMult, -4.5f, 4.5f);
            velX = bx * openHorizSurge;
            velZ = bz * openHorizSurge;
            float foam = 0f, wakeFoam = 0f;
            NuclearOceanOverlaySystem.SampleHeightSlopesAndVel(gx, gz, ref height, ref slopeX, ref slopeZ, ref velX, ref velY, ref velZ, ref foam, ref wakeFoam);
        }
        internal static void SampleVisual(
            float gx, float gz, float distFromCam, float shadowDist,
            out float dx, out float dy, out float dz,
            out float slopeX, out float slopeZ,
            out float foam, out float wakeFoam, out float waterOpacity)
        {
            ShallowDepthField.SampleShallow(
                gx, gz,
                out float shallowScale, out waterOpacity, out float contactFoam,
                out float depthM, out float shoreDirX, out float shoreDirZ);
            if (shallowScale <= 0.001f)
            {
                dx = 0f; dy = 0f; dz = 0f;
                slopeX = 0f; slopeZ = 0f;
                foam = contactFoam;
                wakeFoam = 0f;
                float preDryY = dy;
                NuclearOceanOverlaySystem.SampleHeightAndSlopes(gx, gz, ref dy, ref slopeX, ref slopeZ, ref foam, ref wakeFoam);
                if (NuclearOceanOverlaySystem.MaxActiveWaveHeight >= 3.0f && (dy - preDryY) > 0.35f)
                {
                    waterOpacity = 1f;
                }
                return;
            }
            float bendFactor = 1f - shallowScale;
            float dirLenSq = shoreDirX * shoreDirX + shoreDirZ * shoreDirZ;
            if (bendFactor > 0.01f && dirLenSq > 0.01f)
            {
                float invDir = 1f / Mathf.Sqrt(dirLenSq);
                float sdx = shoreDirX * invDir;
                float sdz = shoreDirZ * invDir;
                Vector2 wDir = WindDirectionXZ;
                float bx = wDir.x * shallowScale + sdx * bendFactor;
                float bz = wDir.y * shallowScale + sdz * bendFactor;
                float bLen = Mathf.Sqrt(bx * bx + bz * bz);
                if (bLen > 1e-4f) { bx /= bLen; bz /= bLen; } else { bx = sdx; bz = sdz; }
                const float basePhaseSpeed = 7.5f;
                float speedMult = 1f + bendFactor;
                float dvX = (bx * speedMult - wDir.x) * basePhaseSpeed;
                float dvZ = (bz * speedMult - wDir.y) * basePhaseSpeed;
                float p0 = (_simTime * 0.10f) % 1f;
                if (p0 < 0f) p0 += 1f;
                float p1 = p0 + 0.5f;
                if (p1 >= 1f) p1 -= 1f;
                float t0 = (p0 - 0.5f) * 10.0f;
                float t1 = (p1 - 0.5f) * 10.0f;
                float w1 = Mathf.Abs(2f * p0 - 1f);
                float w0 = 1f - w1;
                Fft.SampleVisual(gx - dvX * t0, gz - dvZ * t0, distFromCam, shadowDist,
                    out float dx0, out float dy0, out float dz0, out float sx0, out float sz0, out float f0);
                Fft.SampleVisual(gx - dvX * t1, gz - dvZ * t1, distFromCam, shadowDist,
                    out float dx1, out float dy1, out float dz1, out float sx1, out float sz1, out float f1);
                float drySuppress = depthM < 0.05f ? Mathf.Clamp01(shallowScale * 5.0f) : 1.0f;
                float surfScale = Mathf.Lerp(shallowScale, 0.70f, Mathf.Clamp01(bendFactor * 5.0f)) * drySuppress;
                dx = (dx0 * w0 + dx1 * w1) * surfScale;
                dy = (dy0 * w0 + dy1 * w1) * surfScale;
                dz = (dz0 * w0 + dz1 * w1) * surfScale;
                slopeX = (sx0 * w0 + sx1 * w1) * surfScale;
                slopeZ = (sz0 * w0 + sz1 * w1) * surfScale;
                foam = Mathf.Max((f0 * w0 + f1 * w1) * surfScale, contactFoam);
            }
            else
            {
                Fft.SampleVisual(gx, gz, distFromCam, shadowDist, out dx, out dy, out dz, out slopeX, out slopeZ, out foam);
                dx *= shallowScale;
                dy *= shallowScale;
                dz *= shallowScale;
                slopeX *= shallowScale;
                slopeZ *= shallowScale;
                foam = Mathf.Max(foam * shallowScale, contactFoam);
            }
            wakeFoam = 0f;
            float preOverlayY = dy;
            NuclearOceanOverlaySystem.SampleHeightAndSlopes(gx, gz, ref dy, ref slopeX, ref slopeZ, ref foam, ref wakeFoam);
            if (NuclearOceanOverlaySystem.MaxActiveWaveHeight >= 3.0f && (dy - preOverlayY) > 0.35f)
            {
                waterOpacity = 1f;
            }
            _ = depthM;
        }
        internal static float EvaluateDeformedSnowlineFoam(float shipWaveRaise, float shipWavePeak)
        {
            return Fft.EvaluateAltitudeSnowlineFoam(shipWaveRaise, shipWavePeak);
        }
        internal static void UploadFftNormalMaps(Texture2D chopNormalTex, Texture2D capillaryNormalTex, float normalStrength)
        {
            Fft.UploadNormalMaps(chopNormalTex, capillaryNormalTex, normalStrength);
        }
        internal static float GetLocalWaterSurfaceY(Vector3 worldPos, float maxHeightAbove, out bool isInlandWater)
        {
            float seaY = Datum.LocalSeaY;
            isInlandWater = false;
            WaterManager wm = SceneSingleton<WaterManager>.i;
            if ((object)wm == null || (UnityEngine.Object)wm == null)
            {
                return seaY;
            }
            WaterManager.BurstWaterBlocks blocks = WaterManager.GetWaterBlocks();
            int len = blocks.waterBlocks.Length;
            if (len <= 0)
            {
                return seaY;
            }
            Vector3 datumOrigin = Datum.originPosition;
            float globalY = worldPos.y - datumOrigin.y;
            if (globalY - maxHeightAbove >= blocks.highestGlobalY)
            {
                return seaY;
            }
            Vector3 globalPos = worldPos - datumOrigin;
            float bestY = seaY;
            for (int i = 0; i < len; i++)
            {
                if (blocks.waterBlocks[i].InsideOrAbove(globalPos, maxHeightAbove, out float heightAbove))
                {
                    float surfY = worldPos.y - heightAbove;
                    if (surfY > bestY + 0.5f)
                    {
                        bestY = surfY;
                        isInlandWater = true;
                    }
                }
            }
            return bestY;
        }
    }
}