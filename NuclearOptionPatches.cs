using System;
using System.Runtime.CompilerServices;
using HarmonyLib;
using NuclearOption.Jobs;
using Unity.Collections;
using Unity.Jobs;
using UnityEngine;

namespace NuclearOcean
{
    
    
    
    
    internal static class NuclearOptionPatches
    {
        
        private static readonly AccessTools.FieldRef<LevelInfo, Transform> WaterPlaneRef =
            AccessTools.FieldRefAccess<LevelInfo, Transform>("waterPlane");
        private static readonly AccessTools.FieldRef<LevelInfo, Material> WaterMaterialRef =
            AccessTools.FieldRefAccess<LevelInfo, Material>("waterMaterial");

        private static readonly AccessTools.FieldRef<ShipPropulsion, Transform> PropThrustTfRef =
            AccessTools.FieldRefAccess<ShipPropulsion, Transform>("thrustTransform");
        private static readonly AccessTools.FieldRef<ShipPropulsion, bool> PropUnderwaterRef =
            AccessTools.FieldRefAccess<ShipPropulsion, bool>("underwater");

        private static readonly AccessTools.FieldRef<Container, float> ContainerDistSubmergedRef =
            AccessTools.FieldRefAccess<Container, float>("distanceSubmerged");
        private static readonly AccessTools.FieldRef<Container, float> ContainerHeightRef =
            AccessTools.FieldRefAccess<Container, float>("height");

        private static readonly AccessTools.FieldRef<Shockwave, float> ShockwaveYieldRef =
            AccessTools.FieldRefAccess<Shockwave, float>("yieldKilotons");

        private static readonly AccessTools.FieldRef<Downwash, bool> DownwashWaterPlayingRef =
            AccessTools.FieldRefAccess<Downwash, bool>("waterEffectPlaying");
        private static readonly AccessTools.FieldRef<Downwash, Transform> DownwashWaterTfRef =
            AccessTools.FieldRefAccess<Downwash, Transform>("waterSprayTransform");
        private static readonly AccessTools.FieldRef<Downwash, Unit> DownwashAircraftRef =
            AccessTools.FieldRefAccess<Downwash, Unit>("aircraft");
        private static readonly AccessTools.FieldRef<Downwash, float> DownwashRangeRef =
            AccessTools.FieldRefAccess<Downwash, float>("downwashRange");

        private static readonly AccessTools.FieldRef<DownwashEffect, ParticleSystem[]> DownwashEffectWaterSysRef =
            AccessTools.FieldRefAccess<DownwashEffect, ParticleSystem[]>("waterEffects");
        private static readonly AccessTools.FieldRef<DownwashEffect, Aircraft> DownwashEffectAircraftRef =
            AccessTools.FieldRefAccess<DownwashEffect, Aircraft>("aircraft");
        private static readonly AccessTools.FieldRef<DownwashEffect, float> DownwashEffectRangeRef =
            AccessTools.FieldRefAccess<DownwashEffect, float>("range");

        private static readonly AccessTools.FieldRef<BulletSim, ParticleEffectManager.PrefabEffect[]> BulletSimEffectsRef =
            AccessTools.FieldRefAccess<BulletSim, ParticleEffectManager.PrefabEffect[]>("impactEffects");
        private static readonly AccessTools.FieldRef<BulletSim, WeaponInfo> BulletSimWeaponInfoRef =
            AccessTools.FieldRefAccess<BulletSim, WeaponInfo>("weaponInfo");

        private static readonly AccessTools.FieldRef<WaterJobsSettings, int> WaterJobCountRef =
            AccessTools.FieldRefAccess<WaterJobsSettings, int>("countInJob");
        private static readonly AccessTools.FieldRef<WaterJobsSettings, JobHandle> WaterJobHandleMathRef =
            AccessTools.FieldRefAccess<WaterJobsSettings, JobHandle>("handleMath");
        private static readonly AccessTools.FieldRef<WaterJobsSettings, ShipPart[]> WaterJobPartsRef =
            AccessTools.FieldRefAccess<WaterJobsSettings, ShipPart[]>("partsInJob");

        
        private sealed class SplashEffectInfo
        {
            public float SizeMeters;
        }
        private static readonly ConditionalWeakTable<ParticleEffectManager.PrefabEffect, SplashEffectInfo> TypedSplashEffects =
            new ConditionalWeakTable<ParticleEffectManager.PrefabEffect, SplashEffectInfo>();

        private static void RegisterTypedSplash(ParticleEffectManager.PrefabEffect effect, float sizeMeters)
        {
            if (effect == null) return;
            if (!TypedSplashEffects.TryGetValue(effect, out _))
            {
                TypedSplashEffects.Add(effect, new SplashEffectInfo { SizeMeters = sizeMeters });
            }
        }

        
        
        

        [HarmonyPatch(typeof(LevelInfo), nameof(LevelInfo.ApplyMapSettings))]
        private static class LevelInfoApplyMapSettingsPatch
        {
            private static void Postfix()
            {
                WaveField.Reset();
                
                NuclearOceanRenderer.NotifyMapLoaded();
            }
        }

        [HarmonyPatch(typeof(MissionManager), nameof(MissionManager.StartMission))]
        private static class MissionManagerStartMissionPatch
        {
            private static void Postfix()
            {
                WaveField.Reset();
            }
        }

        [HarmonyPatch(typeof(MissionManager), nameof(MissionManager.RestartMission))]
        private static class MissionManagerRestartMissionPatch
        {
            private static void Prefix()
            {
                WaveField.Reset();
            }
        }

        [HarmonyPatch(typeof(LevelInfo), "UpdateWaterPlane")]
        private static class LevelInfoUpdateWaterPlanePatch
        {
            private static void Postfix(LevelInfo __instance, Camera mainCamera)
            {
                try
                {
                    if ((object)__instance == null || (UnityEngine.Object)__instance == null) return;
                    Transform waterPlane = WaterPlaneRef(__instance);
                    Material waterMaterial = WaterMaterialRef(__instance);
                    NuclearOceanRenderer.OnUpdateWaterPlane(waterPlane, __instance.ocean, waterMaterial, mainCamera);
                }
                catch (Exception ex)
                {
                    NuclearOceanPlugin.Log?.LogError($"[LevelInfoUpdateWaterPlanePatch] {ex}");
                }
            }
        }

        [HarmonyPatch(typeof(Dam), "Dam_OnUnitDestroyed")]
        private static class DamFloodStartedPatch
        {
            private static void Postfix()
            {
                NuclearOceanRenderer.NotifyDamFloodStarted();
            }
        }

        
        
        

        [HarmonyPatch(typeof(WaterJobsSettings), nameof(WaterJobsSettings.FinishJob))]
        private static class WaterJobsFinishPatch
        {
            private static void Prefix(WaterJobsSettings __instance)
            {
                if (!NuclearOceanPlugin.IsPhysicsEnabled) return;
                try
                {
                    WaveField.EnsureUpdatedForFixedStep();
                    if (__instance == null) return;

                    int count = WaterJobCountRef(__instance);
                    if (count <= 0) return;

                    
                    ref JobHandle handleMath = ref WaterJobHandleMathRef(__instance);
                    handleMath.Complete();

                    NativeArray<Ptr<ShipPartFields>> fields = __instance.fields;
                    NativeArray<JobTransformValues> transforms = __instance.transformValues;
                    ShipPart[] partsInJob = WaterJobPartsRef(__instance);
                    if (!fields.IsCreated || !transforms.IsCreated) return;

                    float seaY = Datum.LocalSeaY;
                    Vector3 datumOrigin = Datum.originPosition;
                    int limit = Mathf.Min(count, Mathf.Min(fields.Length, transforms.Length));
                    int physFrame = Time.frameCount;

                    
                    const float SwWaveVelFactorRising = 0.50f;
                    const float SwWaveVelFactorFalling = 0.30f;

                    Ship cachedParentShip = null;
                    ShipHullState cachedHullState = null;
                    bool cachedShipIsInland = false;

                    for (int i = 0; i < limit; i++)
                    {
                        ref ShipPartFields f = ref fields[i].Ref();
                        JobTransformValues tv = transforms[i];
                        Vector3 pos = tv.Position;

                        
                        ShipHullState hs = null;
                        float chopWeight = 0.50f;
                        float patchSpan = 6f;
                        if (partsInJob != null && i < partsInJob.Length)
                        {
                            ShipPart sp = partsInJob[i];
                            if ((object)sp != null && (UnityEngine.Object)sp != null && sp.parentUnit is Ship parentShip)
                            {
                                if (!ReferenceEquals(parentShip, cachedParentShip))
                                {
                                    cachedParentShip = parentShip;
                                    cachedHullState = ShipHullState.GetOrCreate(parentShip);
                                    WaveField.GetLocalWaterSurfaceY(parentShip.transform.position, 30f, out cachedShipIsInland);
                                    if (!cachedShipIsInland && cachedHullState.LivePhysicsFrame != physFrame)
                                    {
                                        cachedHullState.LiveSubmergedSum = 0f;
                                        cachedHullState.LiveWaveVelYSum = 0f;
                                        cachedHullState.LiveSlopeXSum = 0f;
                                        cachedHullState.LiveSlopeZSum = 0f;
                                        cachedHullState.LivePartSamples = 0;
                                        cachedHullState.LivePhysicsFrame = physFrame;
                                    }
                                }
                                if (cachedShipIsInland)
                                {
                                    continue;
                                }
                                hs = cachedHullState;
                                chopWeight = hs.ChopResponseWeight;
                                patchSpan = Mathf.Clamp(hs.HalfBeam * 0.75f, 3f, 14f);
                            }
                            else
                            {
                                WaveField.GetLocalWaterSurfaceY(pos, Mathf.Max(f.partHeight * 2f, 20f), out bool isInland);
                                if (isInland) continue;
                            }
                        }
                        else
                        {
                            WaveField.GetLocalWaterSurfaceY(pos, Mathf.Max(f.partHeight * 2f, 20f), out bool isInland);
                            if (isInland) continue;
                        }

                        float gx = pos.x - datumOrigin.x;
                        float gz = pos.z - datumOrigin.z;

                        
                        WaveField.SampleShipFootprintPhysics(
                            gx, gz, patchSpan, chopWeight,
                            out float waveH, out float slopeX, out float slopeZ,
                            out float waveVelX, out float waveVelY, out float waveVelZ);

                        float partH = Mathf.Max(f.partHeight, 0.25f);
                        float baseRelY = pos.y - seaY;
                        float submerged = Mathf.Clamp01((partH * 0.5f - (baseRelY - waveH)) / partH);

                        if (hs != null)
                        {
                            hs.LiveSubmergedSum += submerged;
                            hs.LiveWaveVelYSum += waveVelY;
                            hs.LiveSlopeXSum += slopeX;
                            hs.LiveSlopeZSum += slopeZ;
                            hs.LivePartSamples++;
                        }

                        
                        float buoyMag = Mathf.Lerp(1.2f, 1000f, submerged) * 9.81f * f.displacement;
                        Vector3 force = new Vector3(0f, buoyMag, 0f);

                        if (submerged > 0.001f)
                        {
                            
                            
                            float depthBelowWave = Mathf.Max(0f, (seaY + waveH) - pos.y);
                            float depthAtten = 1f / (1f + 0.16f * depthBelowWave);
                            float effWaveVelY = (waveVelY >= 0f ? waveVelY * SwWaveVelFactorRising : waveVelY * SwWaveVelFactorFalling) * depthAtten;
                            float effWaveVelX = waveVelX * 0.48f * depthAtten;
                            float effWaveVelZ = waveVelZ * 0.48f * depthAtten;

                            Vector3 relVel = new Vector3(
                                f.velocity.x - effWaveVelX,
                                f.velocity.y - effWaveVelY,
                                f.velocity.z - effWaveVelZ);

                            Vector3 fwd = tv.Rotation * Vector3.forward;
                            Vector3 right = tv.Rotation * Vector3.right;
                            Vector3 up = tv.Rotation * Vector3.up;

                            float vf = Vector3.Dot(relVel, fwd);
                            float vr = Vector3.Dot(relVel, right);
                            float vu = Vector3.Dot(relVel, up);

                            
                            
                            
                            
                            float fwdAsym = vf >= 0f ? 1.00f : 1.32f;
                            float heaveQuadAsym = vu <= 0f ? 1.26f : 0.54f;
                            float heaveViscAsym = vu <= 0f ? 0.72f : 0.34f;

                            float df = vf * (Mathf.Abs(vf) * fwdAsym + 0.18f) * f.directionalDrag.z * f.mass * submerged;
                            float dr = vr * (Mathf.Abs(vr) * 1.08f + 0.62f) * f.directionalDrag.x * f.mass * submerged;
                            float du = vu * (Mathf.Abs(vu) * heaveQuadAsym + heaveViscAsym) * f.directionalDrag.y * f.mass * submerged;

                            Vector3 drag = Vector3.ClampMagnitude(fwd * (-df) + right * (-dr) + up * (-du), f.mass * 500f);
                            force += drag;

                            
                            
                            if (submerged > 0.04f && submerged < 0.78f)
                            {
                                float nx = -slopeX;
                                float nz = -slopeZ;
                                float invN = 1f / Mathf.Sqrt(nx * nx + 1f + nz * nz);
                                Vector3 waveNormal = new Vector3(nx * invN, invN, nz * invN);

                                float vIntoWave = -(relVel.x * waveNormal.x + relVel.y * waveNormal.y + relVel.z * waveNormal.z);
                                if (vIntoWave > 1.20f)
                                {
                                    float surfaceWindow = 4f * submerged * (1f - submerged);
                                    float slamSpeed = vIntoWave - 1.20f;
                                    float slamMag = Mathf.Min(slamSpeed * slamSpeed * f.mass * 1.25f * surfaceWindow, f.mass * 26f);
                                    force += waveNormal * slamMag;
                                }
                            }
                        }

                        if (!float.IsFinite(force.x) || !float.IsFinite(force.y) || !float.IsFinite(force.z))
                        {
                            force = Vector3.zero;
                        }

                        f.forcePosition = pos;
                        f.force = force;
                        f.submergedAmount = submerged;
                    }
                }
                catch (Exception ex)
                {
                    NuclearOceanPlugin.Log?.LogError($"[WaterJobsFinishPatch] {ex}");
                }
            }
        }

        [HarmonyPatch(typeof(ShipPropulsion), "FixedUpdate")]
        private static class ShipPropulsionWaveSubmersionPatch
        {
            private static void Prefix(ShipPropulsion __instance, out bool __state)
            {
                __state = false;
                if (!NuclearOceanPlugin.IsPhysicsEnabled) return;
                try
                {
                    if (!PropUnderwaterRef(__instance)) return;
                    Transform tf = PropThrustTfRef(__instance);
                    if ((object)tf == null || (UnityEngine.Object)tf == null) return;

                    Vector3 pos = tf.position;
                    Vector3 datumOrigin = Datum.originPosition;
                    WaveField.GetLocalWaterSurfaceY(pos, 12f, out bool isInland);
                    if (isInland) return;

                    float waveH = WaveField.SampleHeight(pos.x - datumOrigin.x, pos.z - datumOrigin.z);

                    
                    
                    if (pos.y >= Datum.LocalSeaY && pos.y < Datum.LocalSeaY + waveH + 1.25f)
                    {
                        PropUnderwaterRef(__instance) = false;
                        __state = true;
                    }
                }
                catch { }
            }

            private static void Postfix(ShipPropulsion __instance, bool __state)
            {
                if (__state)
                {
                    PropUnderwaterRef(__instance) = true;
                }
                
            }
        }

        
        
        
        
        [HarmonyPatch(typeof(Ship), "UpdateParticles")]
        private static class ShipSuppressVanillaWakePatch
        {
            private static bool Prefix(Ship __instance)
            {
                if (!NuclearOceanPlugin.IsVisualEnabled || !NuclearOceanPlugin.IsSuppressVanillaOcean || NuclearOceanPlugin.OverlayFoamMaxAlphaValue <= 0.01f)
                {
                    return true;
                }

                if ((object)__instance != null && (UnityEngine.Object)__instance != null)
                {
                    WaveField.GetLocalWaterSurfaceY(__instance.transform.position, 20f, out bool isInland);
                    if (isInland)
                    {
                        return true;
                    }
                }

                try
                {
                    if ((object)__instance != null && (UnityEngine.Object)__instance != null)
                    {
                        ParticleSystem[] wakeSystems = ShipHullState.GetOrCreate(__instance).VanillaWakeSystems;
                        for (int i = 0; i < wakeSystems.Length; i++)
                        {
                            ParticleSystem ps = wakeSystems[i];
                            if ((object)ps != null && (UnityEngine.Object)ps != null && (ps.isPlaying || ps.particleCount > 0))
                            {
                                ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                            }
                        }
                    }
                    return false;
                }
                catch
                {
                    return true;
                }
            }
        }

        [HarmonyPatch(typeof(Ship), "ApplyJobResults")]
        private static class ShipApplyJobResultsPatch
        {
            private static void Postfix(Ship __instance)
            {
                if (!NuclearOceanPlugin.IsPhysicsEnabled && !NuclearOceanPlugin.IsVisualEnabled) return;
                try
                {
                    if ((object)__instance == null || (UnityEngine.Object)__instance == null || __instance.disabled) return;
                    Rigidbody rb = __instance.rb;
                    if ((object)rb == null || (UnityEngine.Object)rb == null || rb.isKinematic) return;

                    ShipHullState state = ShipHullState.GetOrCreate(__instance);
                    if (!NuclearOceanPlugin.IsPhysicsEnabled) return;
                    if (!state.BaseDragCaptured)
                    {
                        state.BaseDrag = rb.drag;
                        state.BaseAngularDrag = rb.angularDrag;
                        state.BaseDragCaptured = true;
                    }

                    
                    rb.drag = state.BaseDrag;
                    rb.angularDrag = state.BaseAngularDrag;

                    Transform tf = __instance.transform;
                    Vector3 pos = tf.position;
                    WaveField.GetLocalWaterSurfaceY(pos, 30f, out bool isInland);
                    if (isInland)
                    {
                        return;
                    }

                    Vector3 datumOrigin = Datum.originPosition;
                    float seaY = Datum.LocalSeaY;
                    float mass = Mathf.Max(rb.mass, 5000f);

                    
                    float subFrac;
                    float meanWaveVelY = 0f;
                    float meanSlopeX = 0f;
                    float meanSlopeZ = 0f;
                    if (state.LivePhysicsFrame == Time.frameCount && state.LivePartSamples > 0)
                    {
                        float invSamples = 1f / state.LivePartSamples;
                        subFrac = Mathf.Clamp01(state.LiveSubmergedSum * invSamples * 1.45f);
                        meanWaveVelY = state.LiveWaveVelYSum * invSamples;
                        meanSlopeX = state.LiveSlopeXSum * invSamples;
                        meanSlopeZ = state.LiveSlopeZSum * invSamples;
                    }
                    else
                    {
                        int subCount = 0;
                        int totalParts = __instance.parts != null ? __instance.parts.Count : 0;
                        for (int i = 0; i < totalParts; i++)
                        {
                            ShipPart p = __instance.parts[i];
                            if ((object)p != null && !p.IsDetached() && p.JobFields.IsCreated && p.JobFields.Ref().submergedAmount > 0.08f)
                            {
                                subCount++;
                            }
                        }
                        subFrac = totalParts > 0 ? Mathf.Clamp01((float)subCount / totalParts) : 0f;
                    }

                    if (subFrac <= 0.05f)
                    {
                        rb.angularDrag = state.BaseAngularDrag;
                        return;
                    }

                    float dt = Time.fixedDeltaTime;
                    float heaveY = pos.y - seaY;
                    if (state.HasLastHeave && dt > 1e-4f)
                    {
                        float instHeaveVel = (heaveY - state.LastHeaveY) / dt;
                        state.SmoothedHeaveVel = Mathf.Lerp(state.SmoothedHeaveVel, instHeaveVel, 0.15f);
                    }
                    state.LastHeaveY = heaveY;
                    state.HasLastHeave = true;

                    
                    Vector3 bowWorld = tf.TransformPoint(new Vector3(state.HullCenterLocalX, 0f, state.HullCenterLocalZ + state.HalfLength * 0.85f));
                    Vector3 sternWorld = tf.TransformPoint(new Vector3(state.HullCenterLocalX, 0f, state.HullCenterLocalZ - state.HalfLength * 0.85f));

                    float bowWaveH = WaveField.SampleHeight(bowWorld.x - datumOrigin.x, bowWorld.z - datumOrigin.z);
                    float sternWaveH = WaveField.SampleHeight(sternWorld.x - datumOrigin.x, sternWorld.z - datumOrigin.z);

                    Vector3 bowVel = rb.GetPointVelocity(bowWorld);
                    float bowWaterDepth = (seaY + bowWaveH) - bowWorld.y;
                    float bowPlungeTarget = (bowVel.y < -0.5f && bowWaterDepth > -state.Draft * 0.65f)
                        ? Mathf.Clamp((-bowVel.y * 0.22f + Mathf.Max(0f, bowWaterDepth) * 0.14f) * state.DisplacementScale, 0f, 1.35f)
                        : 0f;
                    state.SmoothedBowPlunge = Mathf.Lerp(state.SmoothedBowPlunge, bowPlungeTarget, bowPlungeTarget > state.SmoothedBowPlunge ? 0.40f : 0.07f);

                    
                    float fwdSpeed = Mathf.Max(0f, Vector3.Dot(rb.velocity, tf.forward));
                    if (bowWaterDepth > 0.6f && fwdSpeed > 3f)
                    {
                        float slamFactor = Mathf.Clamp01((bowWaterDepth - 0.6f) / Mathf.Max(state.Draft, 3f));
                        float slamDrag = slamFactor * fwdSpeed * fwdSpeed * mass * 0.00055f;
                        rb.AddForce(-tf.forward * slamDrag, ForceMode.Force);
                    }

                    
                    float yawRate = Vector3.Dot(rb.angularVelocity, Vector3.up);
                    float tiltScale = NuclearOceanPlugin.TiltFactorValue * 0.5f;
                    if (tiltScale > 0.001f)
                    {
                        float turnHeelTorque = yawRate * fwdSpeed * 0.0038f * mass * state.HalfBeam * subFrac * tiltScale;
                        rb.AddTorque(tf.forward * turnHeelTorque, ForceMode.Force);
                    }

                    float pitchFactor = NuclearOceanPlugin.PitchFactorValue;
                    if (Mathf.Abs(pitchFactor) > 0.001f)
                    {
                        float speedTrim = Mathf.Clamp01(fwdSpeed / 18f) * (-pitchFactor * 0.004f);
                        float pitchTorqueMag = -speedTrim * mass * state.HalfLength * 0.30f * subFrac;
                        rb.AddTorque(tf.right * pitchTorqueMag, ForceMode.Force);
                    }

                    Vector3 shipFwdFlat = tf.forward; shipFwdFlat.y = 0f;
                    if (shipFwdFlat.sqrMagnitude > 1e-4f) shipFwdFlat.Normalize();
                    Vector3 shipRightFlat = tf.right; shipRightFlat.y = 0f;
                    if (shipRightFlat.sqrMagnitude > 1e-4f) shipRightFlat.Normalize();

                    
                    
                    float heaveDampScale = NuclearOceanPlugin.SubmergedDragValue / 25.0f;
                    float angDampScale = heaveDampScale * (NuclearOceanPlugin.AngularDampingMultValue * 0.5f);
                    if (heaveDampScale > 0.001f && subFrac > 0.05f)
                    {
                        
                        float relVy = rb.velocity.y - meanWaveVelY * state.SwellResponseFactor;
                        float rawHeaveDamp = -relVy * mass * (1.65f + 1.55f * subFrac) * heaveDampScale;
                        float maxSafeHeave = (dt > 1e-4f) ? (0.28f * mass * Mathf.Abs(relVy) / dt) : float.MaxValue;
                        float heaveDamp = Mathf.Clamp(rawHeaveDamp, -maxSafeHeave, maxSafeHeave);
                        rb.AddForce(new Vector3(0f, heaveDamp, 0f), ForceMode.Force);

                        
                        float latVel = Vector3.Dot(rb.velocity, shipRightFlat);
                        if (Mathf.Abs(latVel) > 0.05f)
                        {
                            float keelFlow = Mathf.Clamp(fwdSpeed * 0.14f + 0.55f, 0.55f, 2.6f);
                            float rawLatForce = -latVel * keelFlow * mass * 0.32f * subFrac * heaveDampScale;
                            float maxSafeLat = (dt > 1e-4f) ? (0.22f * mass * Mathf.Abs(latVel) / dt) : float.MaxValue;
                            rb.AddForce(shipRightFlat * Mathf.Clamp(rawLatForce, -maxSafeLat, maxSafeLat), ForceMode.Force);
                        }

                        
                        float pitchSpan = Mathf.Max(state.HalfLength * 1.70f, 12f);
                        float targetPitchSlope = Mathf.Clamp((bowWaveH - sternWaveH) / pitchSpan, -0.38f, 0.38f);
                        float targetRollSlope = Mathf.Clamp(meanSlopeX * shipRightFlat.x + meanSlopeZ * shipRightFlat.z, -0.42f, 0.42f);

                        float keelRespRate = Mathf.Clamp(6.2f / (0.65f + 0.85f * state.DisplacementScale), 1.8f, 6.5f);
                        float slopeAlpha = 1f - Mathf.Exp(-Mathf.Max(dt, 0.005f) * keelRespRate);
                        state.SmoothedWavePitchSlope = Mathf.Lerp(state.SmoothedWavePitchSlope, targetPitchSlope, slopeAlpha);
                        state.SmoothedWaveRollSlope = Mathf.Lerp(state.SmoothedWaveRollSlope, targetRollSlope, slopeAlpha);

                        Vector3 waveTargetUp = (Vector3.up
                            - shipFwdFlat * (state.SmoothedWavePitchSlope * 0.88f)
                            - shipRightFlat * (state.SmoothedWaveRollSlope * 0.88f)).normalized;
                        Vector3 localTargetUp = tf.InverseTransformDirection(waveTargetUp);
                        Vector3 localAngVel = tf.InverseTransformDirection(rb.angularVelocity);

                        float rollErr = Mathf.Clamp(localTargetUp.x, -0.8f, 0.8f);
                        float pitchErr = Mathf.Clamp(-localTargetUp.z, -0.8f, 0.8f);

                        
                        float swSubDamp = 0.05f + 0.92f * subFrac;
                        float stabilityGain = state.MetacentricFactor * swSubDamp * angDampScale;
                        float rollStab = (-localAngVel.z * 2.45f - rollErr * 1.40f) * mass * state.HalfBeam * state.HalfBeam * 0.055f * stabilityGain;
                        float pitchStab = (-localAngVel.x * 2.15f - pitchErr * 1.18f) * mass * state.HalfLength * state.HalfLength * 0.015f * stabilityGain;
                        rb.AddTorque(tf.forward * rollStab + tf.right * pitchStab, ForceMode.Force);
                    }

                    
                    if (NuclearOceanPlugin.IsSeaStateSpeedPenalty && WaveField.CurrentSeaState > 4f && fwdSpeed > 3f)
                    {
                        float rough = Mathf.Clamp01((WaveField.CurrentSeaState - 4f) / 7f);
                        Vector2 wDir = WaveField.WindDirectionXZ;
                        Vector3 fwd = tf.forward;
                        float headSea = Mathf.Clamp01(-(fwd.x * wDir.x + fwd.z * wDir.y) * 0.5f + 0.5f);
                        float coeff = rough * rough * (0.008f + 0.018f * headSea) * subFrac;
                        rb.AddForce(-fwd * (fwdSpeed * fwdSpeed * mass * coeff * 0.01f), ForceMode.Force);
                    }
                }
                catch (Exception ex)
                {
                    NuclearOceanPlugin.Log?.LogError($"[ShipApplyJobResultsPatch] {ex}");
                }
            }
        }

        [HarmonyPatch(typeof(Ship), "CheckShipBuoyancy")]
        private static class ShipCheckBuoyancyPatch
        {
            private static bool Prefix(Ship __instance)
            {
                if (!NuclearOceanPlugin.IsPhysicsEnabled || !NuclearOceanPlugin.IsProtectWaveCapsizing)
                {
                    return true;
                }

                try
                {
                    if (__instance.disabled || GameManager.gameState == GameState.Encyclopedia)
                    {
                        return false;
                    }

                    Transform tf = __instance.transform;
                    Vector3 pos = tf.position;
                    WaveField.GetLocalWaterSurfaceY(pos, 30f, out bool isInland);
                    if (isInland)
                    {
                        return true;
                    }

                    Vector3 datumOrigin = Datum.originPosition;
                    float waveH = WaveField.SampleHeight(pos.x - datumOrigin.x, pos.z - datumOrigin.z);

                    float sinkY = Datum.LocalSeaY + waveH - __instance.definition.spawnOffset.y - 2.2f;
                    bool tooDeep = pos.y < sinkY;

                    float minUpDot = WaveField.CurrentSeaState >= 5f ? 0.42f : (WaveField.CurrentSeaState >= 2f ? 0.58f : 0.70f);
                    float maxPitchDot = WaveField.CurrentSeaState >= 5f ? 0.55f : (WaveField.CurrentSeaState >= 2f ? 0.45f : 0.25f);

                    bool capsized = Vector3.Dot(tf.up, Vector3.up) < minUpDot;
                    bool pitchedOut = Vector3.Dot(tf.forward, Vector3.up) > maxPitchDot;

                    if (tooDeep || capsized || pitchedOut)
                    {
                        __instance.Networkdisabled = true;
                        __instance.ReportKilled();
                    }

                    return false;
                }
                catch (Exception ex)
                {
                    NuclearOceanPlugin.Log?.LogError($"[ShipCheckBuoyancyPatch] {ex}");
                    return true;
                }
            }
        }

        
        
        

        [HarmonyPatch(typeof(DamageEffects), nameof(DamageEffects.BlastFrag))]
        private static class BlastFragExplosionWavePatch
        {
            private static readonly Collider[] ShipHitBuf = new Collider[4];

            private static void Postfix(float blastYield, Vector3 blastPosition)
            {
                try
                {
                    
                    Vector3 dirNormal = Vector3.zero;
                    int hitCount = Physics.OverlapSphereNonAlloc(blastPosition, 16f, ShipHitBuf, PhysicsLayers.ShipsMask);
                    if (hitCount > 0 && ShipHitBuf[0] != null)
                    {
                        dirNormal = blastPosition - ShipHitBuf[0].bounds.center;
                        dirNormal.y = 0f;
                        ShipHitBuf[0] = null;
                    }
                    NuclearOceanOverlaySystem.SpawnExplosion(blastPosition, blastYield, isNuclear: false, directionalNormal: dirNormal);
                }
                catch (Exception ex)
                {
                    NuclearOceanPlugin.Log?.LogError($"[BlastFragExplosionWavePatch] {ex}");
                }
            }
        }

        [HarmonyPatch(typeof(Shockwave), "Start")]
        private static class NuclearShockwaveWavePatch
        {
            private static void Postfix(Shockwave __instance)
            {
                try
                {
                    if ((object)__instance == null || (UnityEngine.Object)__instance == null) return;
                    float yieldKt = ShockwaveYieldRef(__instance);
                    if (yieldKt > 0f)
                    {
                        NuclearOceanOverlaySystem.SpawnExplosion(__instance.transform.position, yieldKt, isNuclear: true);
                    }
                }
                catch (Exception ex)
                {
                    NuclearOceanPlugin.Log?.LogError($"[NuclearShockwaveWavePatch] {ex}");
                }
            }
        }

        [HarmonyPatch(typeof(Downwash), "Update")]
        private static class RotorDownwashWaterPatch
        {
            private static void Postfix(Downwash __instance)
            {
                if (!NuclearOceanPlugin.IsVisualEnabled || !NuclearOceanPlugin.IsDownwashOverlayEnabled) return;
                try
                {
                    if (!DownwashWaterPlayingRef(__instance)) return;
                    Transform sprayTf = DownwashWaterTfRef(__instance);
                    Unit ac = DownwashAircraftRef(__instance);
                    if ((object)sprayTf == null || (UnityEngine.Object)sprayTf == null ||
                        (object)ac == null || (UnityEngine.Object)ac == null) return;

                    float range = Mathf.Max(DownwashRangeRef(__instance), 20f);
                    float waterBaseY = WaveField.GetLocalWaterSurfaceY(ac.transform.position, range + 10f, out _);
                    float alt = Mathf.Max(ac.transform.position.y - waterBaseY, 1f);
                    float altFactor = Mathf.Clamp01(1f - alt / range);
                    if (altFactor <= 0.02f) return;

                    float radius = Mathf.Lerp(10f, 26f, alt / range);
                    float strength = 0.45f + 1.15f * altFactor * altFactor;
                    NuclearOceanOverlaySystem.RecordDownwash(__instance.GetInstanceID(), sprayTf.position, radius, strength);
                }
                catch (Exception ex)
                {
                    NuclearOceanPlugin.Log?.LogError($"[RotorDownwashWaterPatch] {ex}");
                }
            }
        }

        [HarmonyPatch(typeof(DownwashEffect), "Update")]
        private static class JetDownwashWaterPatch
        {
            private static void Postfix(DownwashEffect __instance)
            {
                if (!NuclearOceanPlugin.IsVisualEnabled || !NuclearOceanPlugin.IsDownwashOverlayEnabled) return;
                try
                {
                    ParticleSystem[] waterSys = DownwashEffectWaterSysRef(__instance);
                    if (waterSys == null || waterSys.Length == 0 ||
                        (object)waterSys[0] == null || (UnityEngine.Object)waterSys[0] == null ||
                        !waterSys[0].isPlaying) return;

                    Aircraft ac = DownwashEffectAircraftRef(__instance);
                    if ((object)ac == null || (UnityEngine.Object)ac == null) return;

                    float range = Mathf.Max(DownwashEffectRangeRef(__instance), 15f);
                    float waterBaseY = WaveField.GetLocalWaterSurfaceY(ac.transform.position, range + 10f, out _);
                    float alt = Mathf.Max(ac.transform.position.y - waterBaseY, 1f);
                    float altFactor = Mathf.Clamp01(1f - alt / range);
                    if (altFactor <= 0.02f) return;

                    float radius = Mathf.Lerp(12f, 32f, alt / range);
                    float strength = (0.35f + 0.95f * altFactor) * Mathf.Clamp(ac.speed / 120f, 0.5f, 1.5f);
                    NuclearOceanOverlaySystem.RecordDownwash(__instance.GetInstanceID(), __instance.transform.position, radius, strength);
                }
                catch (Exception ex)
                {
                    NuclearOceanPlugin.Log?.LogError($"[JetDownwashWaterPatch] {ex}");
                }
            }
        }

        
        [HarmonyPatch(typeof(ParticleEffectManager.PrefabEffect), MethodType.Constructor,
            new[] { typeof(GameObject), typeof(UnityEngine.Pool.IObjectPool<ParticleEffectManager.PrefabEffect>) })]
        private static class PrefabEffectCtorSplashPatch
        {
            private static void Postfix(ParticleEffectManager.PrefabEffect __instance, GameObject prefab)
            {
                try
                {
                    if ((object)prefab == null || GameAssets.i == null) return;
                    if (ReferenceEquals(prefab, GameAssets.i.splash_large))
                    {
                        RegisterTypedSplash(__instance, 18f);
                    }
                }
                catch { }
            }
        }

        
        [HarmonyPatch(typeof(BulletSim), nameof(BulletSim.Create))]
        private static class BulletSimCreateSplashPatch
        {
            private static void Postfix(BulletSim __result)
            {
                try
                {
                    if ((object)__result == null) return;
                    ParticleEffectManager.PrefabEffect[] effects = BulletSimEffectsRef(__result);
                    if (effects != null && effects.Length > 2 && effects[2] != null)
                    {
                        WeaponInfo info = BulletSimWeaponInfoRef(__result);
                        float size = info != null ? Mathf.Clamp(5f + info.blastDamage * 0.2f, 5f, 15f) : 7f;
                        RegisterTypedSplash(effects[2], size);
                    }
                }
                catch { }
            }
        }

        
        
        [HarmonyPatch(typeof(ParticleEffectManager.PrefabEffect), nameof(ParticleEffectManager.PrefabEffect.Play))]
        private static class PrefabEffectPlaySplashPatch
        {
            private static bool Prefix(ParticleEffectManager.PrefabEffect __instance, Vector3 position)
            {
                if (!NuclearOceanPlugin.IsVisualEnabled || !NuclearOceanPlugin.IsSplashOverlaysEnabled) return true;
                if (TypedSplashEffects.TryGetValue(__instance, out SplashEffectInfo info))
                {
                    NuclearOceanOverlaySystem.SpawnSplash(position, info.SizeMeters);
                    if (NuclearOceanPlugin.IsSuppressVanillaOcean && info.SizeMeters >= 14f)
                    {
                        return false;
                    }
                }
                return true;
            }
        }

        
        [HarmonyPatch(typeof(ShipPart), nameof(ShipPart.ApplyJobFields))]
        private static class ShipPartSuppressVanillaSinkEffectPatch
        {
            private static void Prefix(ShipPart __instance, out int __state)
            {
                __state = ((object)__instance != null && (UnityEngine.Object)__instance != null && __instance.xform != null)
                    ? __instance.xform.childCount
                    : -1;
            }

            private static void Postfix(ShipPart __instance, int __state)
            {
                if (__state < 0 || !NuclearOceanPlugin.IsVisualEnabled || !NuclearOceanPlugin.IsSuppressVanillaOcean) return;
                Transform xf = __instance.xform;
                if ((object)xf == null || (UnityEngine.Object)xf == null) return;
                if (xf.childCount > __state)
                {
                    for (int i = xf.childCount - 1; i >= __state; i--)
                    {
                        Transform child = xf.GetChild(i);
                        if ((object)child != null && (UnityEngine.Object)child != null)
                        {
                            UnityEngine.Object.Destroy(child.gameObject);
                        }
                    }
                    NuclearOceanOverlaySystem.SpawnSplash(xf.position, 22f);
                }
            }
        }

        
        [HarmonyPatch(typeof(Aircraft), "FixedUpdate")]
        private static class AircraftSupersonicAndThrustWavePatch
        {
            private static void Postfix(Aircraft __instance)
            {
                if (!NuclearOceanPlugin.IsVisualEnabled || !NuclearOceanPlugin.IsDownwashOverlayEnabled) return;
                if ((object)__instance == null || (UnityEngine.Object)__instance == null || __instance.disabled) return;

                float speed = __instance.speed;
                if (speed < 95f) return;

                Vector3 pos = __instance.transform.position;
                float alt = pos.y - Datum.LocalSeaY;
                if (alt <= 0.5f || alt > 140f) return;

                if (speed >= 325f)
                {
                    float machFactor = Mathf.Clamp((speed - 315f) / 160f, 0.35f, 2.2f);
                    float altFactor = Mathf.Clamp01(1f - alt / 140f);
                    NuclearOceanOverlaySystem.RecordDownwash(
                        __instance.GetInstanceID(),
                        pos,
                        Mathf.Lerp(18f, 48f, alt / 140f),
                        machFactor * altFactor * 2.2f,
                        isSupersonic: true);
                }
                else if (alt < 55f)
                {
                    float altFactor = Mathf.Clamp01(1f - alt / 55f);
                    float spdFactor = Mathf.Clamp01((speed - 95f) / 220f);
                    NuclearOceanOverlaySystem.RecordDownwash(
                        __instance.GetInstanceID(),
                        pos,
                        Mathf.Lerp(12f, 28f, alt / 55f),
                        (0.55f + 1.10f * spdFactor) * altFactor,
                        isSupersonic: false);
                }
            }
        }

        
        [HarmonyPatch(typeof(VLSBooster), nameof(VLSBooster.Splash))]
        private static class VlsBoosterSplashPatch
        {
            private static void Postfix(VLSBooster __instance)
            {
                if (!NuclearOceanPlugin.IsVisualEnabled || !NuclearOceanPlugin.IsSplashOverlaysEnabled) return;
                if ((object)__instance == null || (UnityEngine.Object)__instance == null) return;
                NuclearOceanOverlaySystem.SpawnSplash(__instance.transform.position, 10f);
            }
        }

        
        
        

        [HarmonyPatch(typeof(WaterManager), nameof(WaterManager.GetPositionOnWater))]
        private static class WaterManagerGetPositionOnWaterPatch
        {
            private static void Postfix(Vector3 position, ref Vector3 __result)
            {
                if (!NuclearOceanPlugin.IsPhysicsEnabled) return;
                float seaY = Datum.LocalSeaY;
                
                if (Mathf.Abs(__result.y - seaY) > 0.25f) return;
                
                if (Mathf.Abs(position.y - seaY) > 65f) return;

                WaveField.EnsureUpdatedForFixedStep();
                Vector3 d = Datum.originPosition;
                __result.y = seaY + WaveField.SampleHeight(position.x - d.x, position.z - d.z);
            }
        }

        [HarmonyPatch(typeof(Container), "FixedUpdate")]
        private static class ContainerWaveFloatingPatch
        {
            private static void Postfix(Container __instance)
            {
                if (!NuclearOceanPlugin.IsPhysicsEnabled) return;
                try
                {
                    if ((object)__instance == null || (UnityEngine.Object)__instance == null) return;
                    if (!__instance.IsServer) return;

                    float distSub = ContainerDistSubmergedRef(__instance);
                    if (distSub <= 0.02f) return;

                    Rigidbody rb = __instance.rb;
                    if ((object)rb == null || (UnityEngine.Object)rb == null || rb.isKinematic) return;

                    Vector3 pos = __instance.transform.position;
                    WaveField.GetLocalWaterSurfaceY(pos, 15f, out bool isInland);
                    if (isInland) return;

                    Vector3 d = Datum.originPosition;
                    float h = Mathf.Max(ContainerHeightRef(__instance), 1.0f);
                    float subFrac = Mathf.Clamp01(distSub / h);
                    WaveField.SampleShipFootprintPhysics(
                        pos.x - d.x, pos.z - d.z, h * 0.6f, 0.85f,
                        out _, out float sx, out float sz,
                        out float vx, out float vy, out float vz);

                    
                    Vector3 orbTarget = new Vector3(vx * 0.55f, vy * 0.35f, vz * 0.55f);
                    Vector3 driftForce = (orbTarget - rb.velocity) * (rb.mass * 1.15f * subFrac);
                    driftForce.y = Mathf.Clamp(driftForce.y, -rb.mass * 6f, rb.mass * 8f);
                    rb.AddForce(driftForce, ForceMode.Force);

                    Vector3 waveNormal = new Vector3(-sx * 0.8f, 1f, -sz * 0.8f).normalized;
                    Vector3 tiltTorque = Vector3.Cross(__instance.transform.up, waveNormal) * (rb.mass * 4.5f * subFrac);
                    rb.AddTorque(tiltTorque, ForceMode.Force);
                }
                catch { }
            }
        }
    }
}
