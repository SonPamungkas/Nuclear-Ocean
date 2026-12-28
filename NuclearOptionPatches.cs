using System;
using System.Runtime.CompilerServices;
using HarmonyLib;
using NuclearOption.Jobs;
using Unity.Collections;
using Unity.Jobs;
using UnityEngine;
using UnityEngine.Pool;
using PrefabEffect = ParticleEffectManager.PrefabEffect;
namespace NuclearOcean;
internal static class NuclearOptionPatches
{
	private static readonly AccessTools.FieldRef<LevelInfo, Transform> WaterPlaneRef = AccessTools.FieldRefAccess<LevelInfo, Transform>("waterPlane");
	private static readonly AccessTools.FieldRef<LevelInfo, Material> WaterMaterialRef = AccessTools.FieldRefAccess<LevelInfo, Material>("waterMaterial");
	private static readonly AccessTools.FieldRef<ShipPropulsion, Transform> PropThrustRef = AccessTools.FieldRefAccess<ShipPropulsion, Transform>("thrustTransform");
	private static readonly AccessTools.FieldRef<ShipPropulsion, bool> PropUnderwaterRef = AccessTools.FieldRefAccess<ShipPropulsion, bool>("underwater");
	private static readonly AccessTools.FieldRef<Container, float> ContainerSubmergedRef = AccessTools.FieldRefAccess<Container, float>("distanceSubmerged");
	private static readonly AccessTools.FieldRef<Container, float> ContainerHeightRef = AccessTools.FieldRefAccess<Container, float>("height");
	private static readonly AccessTools.FieldRef<Shockwave, float> ShockwaveYieldRef = AccessTools.FieldRefAccess<Shockwave, float>("yieldKilotons");
	private static readonly AccessTools.FieldRef<Downwash, bool> RotorWaterPlayingRef = AccessTools.FieldRefAccess<Downwash, bool>("waterEffectPlaying");
	private static readonly AccessTools.FieldRef<Downwash, Transform> RotorWaterRef = AccessTools.FieldRefAccess<Downwash, Transform>("waterSprayTransform");
	private static readonly AccessTools.FieldRef<Downwash, Unit> RotorAircraftRef = AccessTools.FieldRefAccess<Downwash, Unit>("aircraft");
	private static readonly AccessTools.FieldRef<Downwash, float> RotorRangeRef = AccessTools.FieldRefAccess<Downwash, float>("downwashRange");
	private static readonly AccessTools.FieldRef<DownwashEffect, ParticleSystem[]> JetWaterRef = AccessTools.FieldRefAccess<DownwashEffect, ParticleSystem[]>("waterEffects");
	private static readonly AccessTools.FieldRef<DownwashEffect, Aircraft> JetAircraftRef = AccessTools.FieldRefAccess<DownwashEffect, Aircraft>("aircraft");
	private static readonly AccessTools.FieldRef<DownwashEffect, float> JetRangeRef = AccessTools.FieldRefAccess<DownwashEffect, float>("range");
	private static readonly AccessTools.FieldRef<BulletSim, PrefabEffect[]> BulletEffectsRef = AccessTools.FieldRefAccess<BulletSim, PrefabEffect[]>("impactEffects");
	private static readonly AccessTools.FieldRef<BulletSim, WeaponInfo> BulletWeaponRef = AccessTools.FieldRefAccess<BulletSim, WeaponInfo>("weaponInfo");
	private static readonly AccessTools.FieldRef<WaterJobsSettings, int> JobCountRef = AccessTools.FieldRefAccess<WaterJobsSettings, int>("countInJob");
	private static readonly AccessTools.FieldRef<WaterJobsSettings, JobHandle> JobHandleRef = AccessTools.FieldRefAccess<WaterJobsSettings, JobHandle>("handleMath");
	private static readonly AccessTools.FieldRef<WaterJobsSettings, ShipPart[]> JobPartsRef = AccessTools.FieldRefAccess<WaterJobsSettings, ShipPart[]>("partsInJob");
	private static readonly ConditionalWeakTable<PrefabEffect, StrongBox<float>> SplashSizes = new ConditionalWeakTable<PrefabEffect, StrongBox<float>>();
	private static bool DownwashOn => NuclearOceanPlugin.IsVisualEnabled && NuclearOceanPlugin.IsDownwashOverlayEnabled;
	private static bool SplashesOn => NuclearOceanPlugin.IsVisualEnabled && NuclearOceanPlugin.IsSplashOverlaysEnabled;
	private static void LogError(string source, Exception ex) => NuclearOceanPlugin.Log?.LogError($"[{source}] {ex}");
	private static void RegisterSplash(PrefabEffect effect, float size)
	{
		if (!SplashSizes.TryGetValue(effect, out _)) SplashSizes.Add(effect, new StrongBox<float>(size));
	}
	private static bool IsInland(Vector3 pos, float maxHeightAbove)
	{
		WaveField.GetLocalWaterSurfaceY(pos, maxHeightAbove, out bool isInland);
		return isInland;
	}
	private static float WaveHeightAt(Vector3 pos, Vector3 datum) => WaveField.SampleHeight(pos.x - datum.x, pos.z - datum.z);
	private static Vector3 Flatten(Vector3 v)
	{
		v.y = 0f;
		return v.sqrMagnitude > 1e-4f ? v.normalized : v;
	}
	[HarmonyPatch(typeof(LevelInfo), nameof(LevelInfo.ApplyMapSettings))]
	private static class MapLoadedPatch
	{
		private static void Postfix()
		{
			WaveField.Reset();
			NuclearOceanRenderer.NotifyMapLoaded();
		}
	}
	[HarmonyPatch(typeof(MissionManager), nameof(MissionManager.StartMission))]
	private static class StartMissionPatch
	{
		private static void Postfix() => WaveField.Reset();
	}
	[HarmonyPatch(typeof(MissionManager), nameof(MissionManager.RestartMission))]
	private static class RestartMissionPatch
	{
		private static void Prefix() => WaveField.Reset();
	}
	[HarmonyPatch(typeof(LevelInfo), "UpdateWaterPlane")]
	private static class UpdateWaterPlanePatch
	{
		private static void Postfix(LevelInfo __instance, Camera mainCamera)
		{
			try
			{
				NuclearOceanRenderer.OnUpdateWaterPlane(WaterPlaneRef(__instance), __instance.ocean, WaterMaterialRef(__instance), mainCamera);
			}
			catch (Exception ex) { LogError(nameof(UpdateWaterPlanePatch), ex); }
		}
	}
	[HarmonyPatch(typeof(Dam), "Dam_OnUnitDestroyed")]
	private static class DamFloodPatch
	{
		private static void Postfix() => NuclearOceanRenderer.NotifyDamFloodStarted();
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
				int count = JobCountRef(__instance);
				if (count <= 0) return;
				JobHandleRef(__instance).Complete();
				NativeArray<Ptr<ShipPartFields>> fields = __instance.fields;
				NativeArray<JobTransformValues> transforms = __instance.transformValues;
				if (fields.IsCreated && transforms.IsCreated)
					ApplyWaves(fields, transforms, JobPartsRef(__instance), Mathf.Min(count, Mathf.Min(fields.Length, transforms.Length)));
			}
			catch (Exception ex) { LogError(nameof(WaterJobsFinishPatch), ex); }
		}
		private static void ApplyWaves(NativeArray<Ptr<ShipPartFields>> fields, NativeArray<JobTransformValues> transforms, ShipPart[] parts, int count)
		{
			float seaY = Datum.LocalSeaY;
			Vector3 datum = Datum.originPosition;
			int frame = Time.frameCount;
			Ship lastShip = null;
			ShipHullState lastHull = null;
			bool lastInland = false;
			for (int i = 0; i < count; i++)
			{
				ref ShipPartFields f = ref fields[i].Ref();
				JobTransformValues tv = transforms[i];
				Vector3 pos = tv.Position;
				ShipPart part = parts != null && i < parts.Length ? parts[i] : null;
				ShipHullState hull = null;
				float chopWeight = 0.50f, patchSpan = 6f;
				if (part != null && part.parentUnit is Ship ship)
				{
					if (!ReferenceEquals(ship, lastShip))
					{
						lastShip = ship;
						lastHull = ShipHullState.GetOrCreate(ship);
						lastInland = IsInland(ship.transform.position, 30f);
						if (!lastInland && lastHull.LivePhysicsFrame != frame)
						{
							lastHull.LiveSubmergedSum = lastHull.LiveWaveVelYSum = lastHull.LiveSlopeXSum = lastHull.LiveSlopeZSum = 0f;
							lastHull.LivePartSamples = 0;
							lastHull.LivePhysicsFrame = frame;
						}
					}
					if (lastInland) continue;
					hull = lastHull;
					chopWeight = hull.ChopResponseWeight;
					patchSpan = Mathf.Clamp(hull.HalfBeam * 0.75f, 3f, 14f);
				}
				else if (IsInland(pos, Mathf.Max(f.partHeight * 2f, 20f))) continue;
				WaveField.SampleShipFootprintPhysics(pos.x - datum.x, pos.z - datum.z, patchSpan, chopWeight,
					out float waveH, out float slopeX, out float slopeZ, out float velX, out float velY, out float velZ);
				float partHeight = Mathf.Max(f.partHeight, 0.25f);
				float submerged = Mathf.Clamp01((partHeight * 0.5f - (pos.y - seaY - waveH)) / partHeight);
				if (hull != null)
				{
					hull.LiveSubmergedSum += submerged;
					hull.LiveWaveVelYSum += velY;
					hull.LiveSlopeXSum += slopeX;
					hull.LiveSlopeZSum += slopeZ;
					hull.LivePartSamples++;
				}
				Vector3 force = new Vector3(0f, Mathf.Lerp(1.2f, 1000f, submerged) * 9.81f * f.displacement, 0f);
				if (submerged > 0.001f)
				{
					float depth = Mathf.Max(0f, seaY + waveH - pos.y);
					float atten = 1f / (1f + 0.16f * depth);
					Vector3 relVel = new Vector3(
						f.velocity.x - velX * 0.48f * atten,
						f.velocity.y - velY * (velY >= 0f ? 0.50f : 0.30f) * atten,
						f.velocity.z - velZ * 0.48f * atten);
					force += Drag(in f, tv.Rotation, relVel, submerged) + Slam(in f, relVel, slopeX, slopeZ, submerged);
				}
				if (!float.IsFinite(force.x) || !float.IsFinite(force.y) || !float.IsFinite(force.z)) force = Vector3.zero;
				f.forcePosition = pos;
				f.force = force;
				f.submergedAmount = submerged;
			}
		}
		private static Vector3 Drag(in ShipPartFields f, Quaternion rotation, Vector3 relVel, float submerged)
		{
			Vector3 fwd = rotation * Vector3.forward, right = rotation * Vector3.right, up = rotation * Vector3.up;
			float vf = Vector3.Dot(relVel, fwd), vr = Vector3.Dot(relVel, right), vu = Vector3.Dot(relVel, up);
			float wet = f.mass * submerged;
			float df = vf * (Mathf.Abs(vf) * (vf >= 0f ? 1.00f : 1.32f) + 0.18f) * f.directionalDrag.z * wet;
			float dr = vr * (Mathf.Abs(vr) * 1.08f + 0.62f) * f.directionalDrag.x * wet;
			float du = vu * (vu <= 0f ? Mathf.Abs(vu) * 1.26f + 0.72f : Mathf.Abs(vu) * 0.54f + 0.34f) * f.directionalDrag.y * wet;
			return Vector3.ClampMagnitude(fwd * -df + right * -dr + up * -du, f.mass * 500f);
		}
		private static Vector3 Slam(in ShipPartFields f, Vector3 relVel, float slopeX, float slopeZ, float submerged)
		{
			if (submerged <= 0.04f || submerged >= 0.78f) return Vector3.zero;
			Vector3 normal = new Vector3(-slopeX, 1f, -slopeZ) / Mathf.Sqrt(slopeX * slopeX + 1f + slopeZ * slopeZ);
			float speed = -Vector3.Dot(relVel, normal) - 1.20f;
			if (speed <= 0f) return Vector3.zero;
			return normal * Mathf.Min(speed * speed * f.mass * 1.25f * (4f * submerged * (1f - submerged)), f.mass * 26f);
		}
	}
	[HarmonyPatch(typeof(ShipPropulsion), "FixedUpdate")]
	private static class PropellerSubmersionPatch
	{
		private static void Prefix(ShipPropulsion __instance, out bool __state)
		{
			__state = false;
			if (!NuclearOceanPlugin.IsPhysicsEnabled) return;
			try
			{
				Transform thrust = PropThrustRef(__instance);
				if (!PropUnderwaterRef(__instance) || thrust == null) return;
				Vector3 pos = thrust.position;
				float seaY = Datum.LocalSeaY;
				if (pos.y < seaY || IsInland(pos, 12f) || pos.y >= seaY + WaveHeightAt(pos, Datum.originPosition) + 1.25f) return;
				PropUnderwaterRef(__instance) = false;
				__state = true;
			}
			catch { }
		}
		private static void Postfix(ShipPropulsion __instance, bool __state)
		{
			if (__state) PropUnderwaterRef(__instance) = true;
		}
	}
	[HarmonyPatch(typeof(Ship), "UpdateParticles")]
	private static class SuppressVanillaWakePatch
	{
		private static bool Prefix(Ship __instance)
		{
			if (!NuclearOceanPlugin.IsVisualEnabled || !NuclearOceanPlugin.IsSuppressVanillaOcean || NuclearOceanPlugin.OverlayFoamMaxAlphaValue <= 0.01f) return true;
			if (IsInland(__instance.transform.position, 20f)) return true;
			try
			{
				foreach (ParticleSystem wake in ShipHullState.GetOrCreate(__instance).VanillaWakeSystems)
					if (wake != null && (wake.isPlaying || wake.particleCount > 0)) wake.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
				return false;
			}
			catch { return true; }
		}
	}
	[HarmonyPatch(typeof(Ship), "ApplyJobResults")]
	private static class ShipMotionPatch
	{
		private static void Postfix(Ship __instance)
		{
			if (!NuclearOceanPlugin.IsPhysicsEnabled && !NuclearOceanPlugin.IsVisualEnabled) return;
			try
			{
				if (__instance == null || __instance.disabled) return;
				Rigidbody rb = __instance.rb;
				if (rb == null || rb.isKinematic) return;
				ShipHullState hull = ShipHullState.GetOrCreate(__instance); 
				if (NuclearOceanPlugin.IsPhysicsEnabled) ApplyMotion(__instance, rb, hull);
			}
			catch (Exception ex) { LogError(nameof(ShipMotionPatch), ex); }
		}
		private static void ApplyMotion(Ship ship, Rigidbody rb, ShipHullState hull)
		{
			if (!hull.BaseDragCaptured)
			{
				hull.BaseDrag = rb.drag;
				hull.BaseAngularDrag = rb.angularDrag;
				hull.BaseDragCaptured = true;
			}
			rb.drag = hull.BaseDrag;
			rb.angularDrag = hull.BaseAngularDrag;
			Transform tf = ship.transform;
			Vector3 pos = tf.position;
			if (IsInland(pos, 30f)) return;
			float submerged, waveVelY = 0f, slopeX = 0f, slopeZ = 0f;
			if (hull.LivePhysicsFrame == Time.frameCount && hull.LivePartSamples > 0)
			{
				float inv = 1f / hull.LivePartSamples;
				submerged = Mathf.Clamp01(hull.LiveSubmergedSum * inv * 1.45f);
				waveVelY = hull.LiveWaveVelYSum * inv;
				slopeX = hull.LiveSlopeXSum * inv;
				slopeZ = hull.LiveSlopeZSum * inv;
			}
			else submerged = SubmergedPartFraction(ship);
			if (submerged <= 0.05f) return;
			float seaY = Datum.LocalSeaY, dt = Time.fixedDeltaTime, mass = Mathf.Max(rb.mass, 5000f);
			Vector3 datum = Datum.originPosition, forward = tf.forward, right = tf.right;
			float heaveY = pos.y - seaY;
			if (hull.HasLastHeave && dt > 1e-4f) hull.SmoothedHeaveVel = Mathf.Lerp(hull.SmoothedHeaveVel, (heaveY - hull.LastHeaveY) / dt, 0.15f);
			hull.LastHeaveY = heaveY;
			hull.HasLastHeave = true;
			float reach = hull.HalfLength * 0.85f;
			Vector3 bow = tf.TransformPoint(new Vector3(hull.HullCenterLocalX, 0f, hull.HullCenterLocalZ + reach));
			Vector3 stern = tf.TransformPoint(new Vector3(hull.HullCenterLocalX, 0f, hull.HullCenterLocalZ - reach));
			float bowWave = WaveHeightAt(bow, datum), sternWave = WaveHeightAt(stern, datum);
			float bowVelY = rb.GetPointVelocity(bow).y, bowDepth = seaY + bowWave - bow.y;
			float plunge = bowVelY < -0.5f && bowDepth > -hull.Draft * 0.65f
				? Mathf.Clamp((-bowVelY * 0.22f + Mathf.Max(0f, bowDepth) * 0.14f) * hull.DisplacementScale, 0f, 1.35f)
				: 0f;
			hull.SmoothedBowPlunge = Mathf.Lerp(hull.SmoothedBowPlunge, plunge, plunge > hull.SmoothedBowPlunge ? 0.40f : 0.07f);
			float speed = Mathf.Max(0f, Vector3.Dot(rb.velocity, forward));
			if (bowDepth > 0.6f && speed > 3f)
				rb.AddForce(-forward * (Mathf.Clamp01((bowDepth - 0.6f) / Mathf.Max(hull.Draft, 3f)) * speed * speed * mass * 0.00055f), ForceMode.Force);
			float tilt = NuclearOceanPlugin.TiltFactorValue * 0.5f, pitch = NuclearOceanPlugin.PitchFactorValue;
			if (tilt > 0.001f) rb.AddTorque(forward * (rb.angularVelocity.y * speed * 0.0038f * mass * hull.HalfBeam * submerged * tilt), ForceMode.Force);
			if (Mathf.Abs(pitch) > 0.001f)
				rb.AddTorque(right * (Mathf.Clamp01(speed / 18f) * pitch * 0.004f * mass * hull.HalfLength * 0.30f * submerged), ForceMode.Force);
			float damping = NuclearOceanPlugin.SubmergedDragValue / 25.0f;
			if (damping > 0.001f)
			{
				Vector3 flatRight = Flatten(right);
				float relVy = rb.velocity.y - waveVelY * hull.SwellResponseFactor;
				float heave = -relVy * mass * (1.65f + 1.55f * submerged) * damping;
				rb.AddForce(new Vector3(0f, ClampToStep(heave, 0.28f, mass, relVy, dt), 0f), ForceMode.Force);
				float leeway = Vector3.Dot(rb.velocity, flatRight);
				if (Mathf.Abs(leeway) > 0.05f)
				{
					float grip = -leeway * Mathf.Clamp(speed * 0.14f + 0.55f, 0.55f, 2.6f) * mass * 0.32f * submerged * damping;
					rb.AddForce(flatRight * ClampToStep(grip, 0.22f, mass, leeway, dt), ForceMode.Force);
				}
				float alpha = 1f - Mathf.Exp(-Mathf.Max(dt, 0.005f) * Mathf.Clamp(6.2f / (0.65f + 0.85f * hull.DisplacementScale), 1.8f, 6.5f));
				float pitchSlope = Mathf.Clamp((bowWave - sternWave) / Mathf.Max(hull.HalfLength * 1.70f, 12f), -0.38f, 0.38f);
				float rollSlope = Mathf.Clamp(slopeX * flatRight.x + slopeZ * flatRight.z, -0.42f, 0.42f);
				hull.SmoothedWavePitchSlope = Mathf.Lerp(hull.SmoothedWavePitchSlope, pitchSlope, alpha);
				hull.SmoothedWaveRollSlope = Mathf.Lerp(hull.SmoothedWaveRollSlope, rollSlope, alpha);
				Vector3 waveUp = Vector3.up - Flatten(forward) * (hull.SmoothedWavePitchSlope * 0.88f) - flatRight * (hull.SmoothedWaveRollSlope * 0.88f);
				Vector3 localUp = tf.InverseTransformDirection(waveUp.normalized), localSpin = tf.InverseTransformDirection(rb.angularVelocity);
				float gain = hull.MetacentricFactor * (0.05f + 0.92f * submerged) * damping * (NuclearOceanPlugin.AngularDampingMultValue * 0.5f) * mass;
				float roll = (-localSpin.z * 2.45f - Mathf.Clamp(localUp.x, -0.8f, 0.8f) * 1.40f) * hull.HalfBeam * hull.HalfBeam * 0.055f * gain;
				float trim = (-localSpin.x * 2.15f - Mathf.Clamp(-localUp.z, -0.8f, 0.8f) * 1.18f) * hull.HalfLength * hull.HalfLength * 0.015f * gain;
				rb.AddTorque(forward * roll + right * trim, ForceMode.Force);
			}
			if (NuclearOceanPlugin.IsSeaStateSpeedPenalty && WaveField.CurrentSeaState > 4f && speed > 3f)
			{
				float rough = Mathf.Clamp01((WaveField.CurrentSeaState - 4f) / 7f);
				Vector2 wind = WaveField.WindDirectionXZ;
				float headSea = Mathf.Clamp01(0.5f - (forward.x * wind.x + forward.z * wind.y) * 0.5f);
				rb.AddForce(-forward * (speed * speed * mass * rough * rough * (0.008f + 0.018f * headSea) * submerged * 0.01f), ForceMode.Force);
			}
		}
		private static float ClampToStep(float force, float share, float mass, float speed, float dt)
		{
			float max = dt > 1e-4f ? share * mass * Mathf.Abs(speed) / dt : float.MaxValue;
			return Mathf.Clamp(force, -max, max);
		}
		private static float SubmergedPartFraction(Ship ship)
		{
			int total = ship.parts != null ? ship.parts.Count : 0, submerged = 0;
			for (int i = 0; i < total; i++)
			{
				ShipPart part = ship.parts[i];
				if (part is not null && !part.IsDetached() && part.JobFields.IsCreated && part.JobFields.Ref().submergedAmount > 0.08f) submerged++;
			}
			return total > 0 ? (float)submerged / total : 0f;
		}
	}
	[HarmonyPatch(typeof(Ship), "CheckShipBuoyancy")]
	private static class CheckBuoyancyPatch
	{
		private static bool Prefix(Ship __instance)
		{
			if (!NuclearOceanPlugin.IsPhysicsEnabled || !NuclearOceanPlugin.IsProtectWaveCapsizing) return true;
			try
			{
				if (__instance.disabled || GameManager.gameState == GameState.Encyclopedia) return false;
				Transform tf = __instance.transform;
				Vector3 pos = tf.position;
				if (IsInland(pos, 30f)) return true;
				float seaState = WaveField.CurrentSeaState;
				float minUp = seaState >= 5f ? 0.42f : seaState >= 2f ? 0.58f : 0.70f;
				float maxPitch = seaState >= 5f ? 0.55f : seaState >= 2f ? 0.45f : 0.25f;
				float sinkY = Datum.LocalSeaY + WaveHeightAt(pos, Datum.originPosition) - __instance.definition.spawnOffset.y - 2.2f;
				if (pos.y < sinkY || tf.up.y < minUp || tf.forward.y > maxPitch)
				{
					__instance.Networkdisabled = true;
					__instance.ReportKilled();
				}
				return false;
			}
			catch (Exception ex)
			{
				LogError(nameof(CheckBuoyancyPatch), ex);
				return true;
			}
		}
	}
	[HarmonyPatch(typeof(DamageEffects), nameof(DamageEffects.BlastFrag))]
	private static class ConventionalBlastPatch
	{
		private static readonly Collider[] ShipHits = new Collider[4];
		private static void Postfix(float blastYield, Vector3 blastPosition)
		{
			try
			{
				Vector3 direction = Vector3.zero;
				if (Physics.OverlapSphereNonAlloc(blastPosition, 16f, ShipHits, PhysicsLayers.ShipsMask) > 0 && ShipHits[0] != null)
				{
					direction = blastPosition - ShipHits[0].bounds.center;
					direction.y = 0f;
					ShipHits[0] = null;
				}
				NuclearOceanOverlaySystem.SpawnExplosion(blastPosition, blastYield, false, direction);
			}
			catch (Exception ex) { LogError(nameof(ConventionalBlastPatch), ex); }
		}
	}
	[HarmonyPatch(typeof(Shockwave), "Start")]
	private static class NuclearBlastPatch
	{
		private static void Postfix(Shockwave __instance)
		{
			try
			{
				float yieldKt = ShockwaveYieldRef(__instance);
				if (yieldKt >= 0.1f) NuclearOceanOverlaySystem.SpawnExplosion(__instance.transform.position, yieldKt, true);
			}
			catch (Exception ex) { LogError(nameof(NuclearBlastPatch), ex); }
		}
	}
	private static bool TryGetWashHeight(Unit aircraft, float range, out float alt, out float nearness)
	{
		Vector3 pos = aircraft.transform.position;
		alt = Mathf.Max(pos.y - WaveField.GetLocalWaterSurfaceY(pos, range + 10f, out _), 1f);
		nearness = Mathf.Clamp01(1f - alt / range);
		return nearness > 0.02f;
	}
	[HarmonyPatch(typeof(Downwash), "Update")]
	private static class RotorDownwashPatch
	{
		private static void Postfix(Downwash __instance)
		{
			if (!DownwashOn) return;
			try
			{
				if (!RotorWaterPlayingRef(__instance)) return;
				Transform spray = RotorWaterRef(__instance);
				Unit aircraft = RotorAircraftRef(__instance);
				if (spray == null || aircraft == null) return;
				float range = Mathf.Max(RotorRangeRef(__instance), 20f);
				if (!TryGetWashHeight(aircraft, range, out float alt, out float nearness)) return;
				NuclearOceanOverlaySystem.RecordDownwash(__instance.GetInstanceID(), spray.position, Mathf.Lerp(10f, 26f, alt / range), 0.45f + 1.15f * nearness * nearness);
			}
			catch (Exception ex) { LogError(nameof(RotorDownwashPatch), ex); }
		}
	}
	[HarmonyPatch(typeof(DownwashEffect), "Update")]
	private static class JetDownwashPatch
	{
		private static void Postfix(DownwashEffect __instance)
		{
			if (!DownwashOn) return;
			try
			{
				ParticleSystem[] water = JetWaterRef(__instance);
				if (water == null || water.Length == 0 || water[0] == null || !water[0].isPlaying) return;
				Aircraft aircraft = JetAircraftRef(__instance);
				if (aircraft == null) return;
				float range = Mathf.Max(JetRangeRef(__instance), 15f);
				if (!TryGetWashHeight(aircraft, range, out float alt, out float nearness)) return;
				NuclearOceanOverlaySystem.RecordDownwash(__instance.GetInstanceID(), __instance.transform.position, Mathf.Lerp(12f, 32f, alt / range),
					(0.35f + 0.95f * nearness) * Mathf.Clamp(aircraft.speed / 120f, 0.5f, 1.5f));
			}
			catch (Exception ex) { LogError(nameof(JetDownwashPatch), ex); }
		}
	}
	[HarmonyPatch(typeof(Aircraft), "FixedUpdate")]
	private static class LowPassPatch
	{
		private static void Postfix(Aircraft __instance)
		{
			float speed = __instance.speed;
			if (speed < 95f || !DownwashOn || __instance.disabled) return;
			Vector3 pos = __instance.transform.position;
			float alt = pos.y - Datum.LocalSeaY;
			if (alt <= 0.5f || alt > 140f) return;
			if (speed >= 325f)
				NuclearOceanOverlaySystem.RecordDownwash(__instance.GetInstanceID(), pos, Mathf.Lerp(18f, 48f, alt / 140f),
					Mathf.Clamp((speed - 315f) / 160f, 0.35f, 2.2f) * (1f - alt / 140f) * 2.2f, true);
			else if (alt < 55f)
				NuclearOceanOverlaySystem.RecordDownwash(__instance.GetInstanceID(), pos, Mathf.Lerp(12f, 28f, alt / 55f),
					(0.55f + 1.10f * Mathf.Clamp01((speed - 95f) / 220f)) * (1f - alt / 55f));
		}
	}
	[HarmonyPatch(typeof(PrefabEffect), MethodType.Constructor, new[] { typeof(GameObject), typeof(IObjectPool<PrefabEffect>) })]
	private static class LargeSplashPatch
	{
		private static void Postfix(PrefabEffect __instance, GameObject prefab)
		{
			if (prefab is not null && GameAssets.i != null && ReferenceEquals(prefab, GameAssets.i.splash_large)) RegisterSplash(__instance, 18f);
		}
	}
	[HarmonyPatch(typeof(BulletSim), nameof(BulletSim.Create))]
	private static class BulletSplashPatch
	{
		private static void Postfix(BulletSim __result)
		{
			try
			{
				PrefabEffect[] effects = BulletEffectsRef(__result);
				if (effects == null || effects.Length <= 2 || effects[2] == null) return; 
				WeaponInfo weapon = BulletWeaponRef(__result);
				RegisterSplash(effects[2], weapon != null ? Mathf.Clamp(5f + weapon.blastDamage * 0.2f, 5f, 15f) : 7f);
			}
			catch { }
		}
	}
	[HarmonyPatch(typeof(PrefabEffect), nameof(PrefabEffect.Play))]
	private static class PlaySplashPatch
	{
		private static bool Prefix(PrefabEffect __instance, Vector3 position)
		{
			if (!SplashesOn || !SplashSizes.TryGetValue(__instance, out StrongBox<float> size)) return true;
			NuclearOceanOverlaySystem.SpawnSplash(position, size.Value);
			return !NuclearOceanPlugin.IsSuppressVanillaOcean || size.Value < 14f;
		}
	}
	[HarmonyPatch(typeof(ShipPart), nameof(ShipPart.ApplyJobFields))]
	private static class SinkEffectPatch
	{
		private static void Prefix(ShipPart __instance, out int __state) =>
			__state = __instance != null && __instance.xform != null ? __instance.xform.childCount : -1;
		private static void Postfix(ShipPart __instance, int __state)
		{
			if (__state < 0 || !NuclearOceanPlugin.IsVisualEnabled || !NuclearOceanPlugin.IsSuppressVanillaOcean) return;
			Transform xform = __instance.xform;
			if (xform == null || xform.childCount <= __state) return;
			for (int i = xform.childCount - 1; i >= __state; i--) UnityEngine.Object.Destroy(xform.GetChild(i).gameObject);
			NuclearOceanOverlaySystem.SpawnSplash(xform.position, 22f);
		}
	}
	[HarmonyPatch(typeof(VLSBooster), nameof(VLSBooster.Splash))]
	private static class BoosterSplashPatch
	{
		private static void Postfix(VLSBooster __instance)
		{
			if (__instance != null) NuclearOceanOverlaySystem.SpawnSplash(__instance.transform.position, 10f);
		}
	}
	[HarmonyPatch(typeof(WaterManager), nameof(WaterManager.GetPositionOnWater))]
	private static class PositionOnWaterPatch
	{
		private static void Postfix(Vector3 position, ref Vector3 __result)
		{
			if (!NuclearOceanPlugin.IsPhysicsEnabled) return;
			float seaY = Datum.LocalSeaY;
			if (Mathf.Abs(__result.y - seaY) > 0.25f || Mathf.Abs(position.y - seaY) > 65f) return;
			WaveField.EnsureUpdatedForFixedStep();
			__result.y = seaY + WaveHeightAt(position, Datum.originPosition);
		}
	}
	[HarmonyPatch(typeof(Container), "FixedUpdate")]
	private static class ContainerFloatPatch
	{
		private static void Postfix(Container __instance)
		{
			if (!NuclearOceanPlugin.IsPhysicsEnabled) return;
			try
			{
				if (__instance == null || !__instance.IsServer) return;
				float depth = ContainerSubmergedRef(__instance);
				Rigidbody rb = __instance.rb;
				if (depth <= 0.02f || rb == null || rb.isKinematic) return;
				Vector3 pos = __instance.transform.position, datum = Datum.originPosition;
				if (IsInland(pos, 15f)) return;
				float height = Mathf.Max(ContainerHeightRef(__instance), 1.0f), submerged = Mathf.Clamp01(depth / height), mass = rb.mass;
				WaveField.SampleShipFootprintPhysics(pos.x - datum.x, pos.z - datum.z, height * 0.6f, 0.85f,
					out _, out float slopeX, out float slopeZ, out float velX, out float velY, out float velZ);
				Vector3 drift = (new Vector3(velX * 0.55f, velY * 0.35f, velZ * 0.55f) - rb.velocity) * (mass * 1.15f * submerged);
				drift.y = Mathf.Clamp(drift.y, -mass * 6f, mass * 8f);
				rb.AddForce(drift, ForceMode.Force);
				Vector3 normal = new Vector3(-slopeX * 0.8f, 1f, -slopeZ * 0.8f).normalized;
				rb.AddTorque(Vector3.Cross(__instance.transform.up, normal) * (mass * 4.5f * submerged), ForceMode.Force);
			}
			catch { }
		}
	}
}