using System;
using System.Collections.Generic;
using UnityEngine;
namespace NuclearOcean;
internal static class NuclearOceanOverlaySystem
{
	private const float RingGrowthExponent = 0.4f;
	private const float RingCenter = 0.80f, RingSigma = 0.06f;
	private const float TroughCenter = 0.66f, TroughSigma = 0.08f, TroughDepthRatio = 0.60f;
	private const float DownwashDuration = 5.5f;
	private const float Pi = 3.14159265f;
	private const float LethalInundationM = 2.0f;
	internal const int MaxExplosions = 32;
	private const int MaxDownwash = 64;
	private const int MaxSplashes = 48;
	internal struct ExplosionRing
	{
		public bool Active, IsDirectional, IsTsunami;
		public float GlobalX, GlobalZ, SpawnTime, Duration, MaxRadius, PeakHeight, PeakFoam, DirX, DirZ, WaveSpeed, PhaseK;
		public float CurRadius, CurHeight, CurFoam, NormAge, InnerSq, OuterSq; 
	}
	internal struct DownwashStamp
	{
		public bool Active, IsSupersonic;
		public int SourceId;
		public float GlobalX, GlobalZ, Radius, Strength, LastSeenTime;
	}
	internal struct SplashRing
	{
		public bool Active;
		public float GlobalX, GlobalZ, SpawnTime, Duration, MaxRadius, PeakHeight, PeakFoam;
		public float CurRadius, CurHeight, CurFoam, NormAge; 
	}
	private static readonly ExplosionRing[] Explosions = new ExplosionRing[MaxExplosions];
	private static readonly DownwashStamp[] Downwashes = new DownwashStamp[MaxDownwash];
	private static readonly SplashRing[] Splashes = new SplashRing[MaxSplashes];
	private static readonly List<Unit> TsunamiUnits = new List<Unit>(128);
	private static readonly Collider[] TsunamiColliders = new Collider[256];
	private static int _explosionCursor, _splashCursor, _tsunamiScanPhase;
	private static float _simTime, _nextTsunamiDamageTime;
	internal static int ActiveExplosionCount { get; private set; }
	internal static int ActiveDownwashCount { get; private set; }
	internal static int ActiveSplashCount { get; private set; }
	internal static float MaxActiveWaveHeight { get; private set; }
	internal static bool HasActiveWaves { get; private set; }
	internal static void Clear()
	{
		Array.Clear(Explosions, 0, MaxExplosions);
		Array.Clear(Downwashes, 0, MaxDownwash);
		Array.Clear(Splashes, 0, MaxSplashes);
		ActiveExplosionCount = ActiveDownwashCount = ActiveSplashCount = 0;
		HasActiveWaves = false;
		_explosionCursor = _splashCursor = 0;
		MaxActiveWaveHeight = _simTime = _nextTsunamiDamageTime = 0f;
	}
	internal static void Update(float simTime)
	{
		_simTime = simTime;
		int explosions = 0, downwashes = 0, splashes = 0;
		float maxHeight = 0f;
		for (int i = 0; i < MaxExplosions; i++)
		{
			ref ExplosionRing r = ref Explosions[i];
			if (!r.Active) continue;
			float age = simTime - r.SpawnTime;
			if (age < 0f || age >= r.Duration)
			{
				r.Active = false;
				continue;
			}
			float norm = age / r.Duration, left = 1f - norm;
			r.NormAge = norm;
			float inner, outer;
			if (r.IsTsunami)
			{
				r.CurRadius = 35f + age * r.WaveSpeed;
				r.CurHeight = r.PeakHeight * Mathf.Pow(left, 0.72f);
				r.CurFoam = r.PeakFoam * Mathf.Pow(left, 0.55f);
				float band = Pi / r.PhaseK;
				inner = Mathf.Max(0f, r.CurRadius - band);
				outer = r.CurRadius + band;
			}
			else
			{
				r.CurRadius = r.MaxRadius * Mathf.Pow(Mathf.Max(norm, 0.002f), RingGrowthExponent);
				r.CurHeight = r.PeakHeight * left * left;
				r.CurFoam = r.PeakFoam * left;
				inner = r.CurRadius * 0.35f;
				outer = r.CurRadius * 1.15f;
			}
			r.InnerSq = inner * inner;
			r.OuterSq = outer * outer;
			maxHeight = Mathf.Max(maxHeight, r.CurHeight);
			explosions++;
		}
		for (int i = 0; i < MaxDownwash; i++)
		{
			ref DownwashStamp dw = ref Downwashes[i];
			if (!dw.Active) continue;
			if (simTime - dw.LastSeenTime > DownwashDuration) dw.Active = false;
			else downwashes++;
		}
		for (int i = 0; i < MaxSplashes; i++)
		{
			ref SplashRing s = ref Splashes[i];
			if (!s.Active) continue;
			float age = simTime - s.SpawnTime;
			if (age < 0f || age >= s.Duration)
			{
				s.Active = false;
				continue;
			}
			float norm = age / s.Duration;
			s.NormAge = norm;
			s.CurRadius = s.MaxRadius * Mathf.Pow(Mathf.Max(norm, 0.005f), 0.55f);
			s.CurHeight = s.PeakHeight * Mathf.Pow(1f - norm, 1.4f);
			s.CurFoam = s.PeakFoam * Mathf.Pow(1f - norm, 1.1f);
			splashes++;
		}
		ActiveExplosionCount = explosions;
		ActiveDownwashCount = downwashes;
		ActiveSplashCount = splashes;
		MaxActiveWaveHeight = maxHeight;
		HasActiveWaves = explosions + downwashes + splashes > 0;
		if (maxHeight >= 3.0f && simTime >= _nextTsunamiDamageTime)
		{
			_nextTsunamiDamageTime = simTime + 0.25f;
			if (NuclearOceanPlugin.IsTsunamiEnabled) StepTsunamiDamage();
		}
	}
	internal static bool TryGetTsunami(int index, out float globalX, out float globalZ, out float radius, out float height, out float speed, out float lead)
	{
		ref ExplosionRing r = ref Explosions[index];
		speed = r.WaveSpeed;
		lead = 2f / r.PhaseK; 
		globalX = r.GlobalX;
		globalZ = r.GlobalZ;
		radius = r.CurRadius;
		height = r.CurHeight;
		return r.Active && r.IsTsunami;
	}
	private static bool IsProtected(Unit unit) =>
		unit is Ship || unit is Missile || unit is Observer || (unit is Building && IsExplosiveBuilding(unit));
	private static bool IsExplosiveBuilding(Unit unit) =>
		unit.GetComponentInChildren<FuelTank>(true) != null
		|| unit.GetComponentInChildren<Refueler>(true) != null
		|| unit.GetComponentInChildren<WarheadStorage>(true) != null
		|| unit.GetComponentInChildren<Rearmer>(true) != null;
	private static float TsunamiHeightAt(in ExplosionRing r, Vector3 pos, Vector3 datum)
	{
		float dx = pos.x - datum.x - r.GlobalX, dz = pos.z - datum.z - r.GlobalZ;
		float dSq = dx * dx + dz * dz;
		if (dSq > r.OuterSq || dSq < r.InnerSq) return 0f;
		float phase = (Mathf.Sqrt(dSq) - r.CurRadius) * r.PhaseK;
		if (phase < -Pi || phase > Pi) return 0f;
		return (1.0f / (phase * phase + 1.0f) - 0.10f) * (0.5f + 0.5f * Mathf.Cos(phase)) * r.CurHeight;
	}
	private static void StepTsunamiDamage()
	{
		bool unlimited = NuclearOceanPlugin.IsUnlimitedTsunamiDestruction;
		int unitsLeft = unlimited ? int.MaxValue : 5, sceneryLeft = unlimited ? int.MaxValue : 12;
		float seaY = Datum.LocalSeaY;
		Vector3 datum = Datum.originPosition;
		float phaseAngle = (_tsunamiScanPhase++ & 3) * (2f * Pi / 48f);
		for (int i = 0; i < MaxExplosions; i++)
		{
			ref ExplosionRing r = ref Explosions[i];
			if (!r.Active || !r.IsTsunami || r.CurHeight < 3.0f) continue;
			if (unitsLeft > 0) FloodUnits(in r, seaY, datum, ref unitsLeft);
			if (sceneryLeft > 0 && r.CurRadius > 20f) FloodScenery(in r, seaY, datum, phaseAngle, ref sceneryLeft);
		}
	}
	private static void FloodUnits(in ExplosionRing r, float seaY, Vector3 datum, ref int left)
	{
		TsunamiUnits.Clear();
		BattlefieldGrid.GetUnitsInRangeNonAlloc(new GlobalPosition(r.GlobalX, 0f, r.GlobalZ), r.CurRadius + Pi / r.PhaseK, TsunamiUnits);
		for (int i = 0; i < TsunamiUnits.Count && left > 0; i++)
		{
			Unit unit = TsunamiUnits[i];
			if (unit == null || unit.disabled || !unit.IsServer) continue;
			if (unit.definition == null || unit.definition.IgnoreSubmergeDamage) continue;
			Vector3 pos = unit.transform.position;
			float waveH = TsunamiHeightAt(in r, pos, datum);
			if (waveH <= 0.5f) continue;
			float killDepth = Mathf.Min(Mathf.Max(unit.definition.height, 0.75f), LethalInundationM);
			if (seaY + waveH - pos.y < killDepth || IsProtected(unit)) continue;
			try
			{
				if (unit is Building || unit is GroundVehicle || unit is Aircraft || unit is Container) unit.ReportKilled(KillCause.Flood);
				unit.DisableUnit();
				left--;
			}
			catch { }
		}
		TsunamiUnits.Clear();
	}
	private static void FloodScenery(in ExplosionRing r, float seaY, Vector3 datum, float angleOffset, ref int left)
	{
		const int probes = 12;
		float probeRadius = Mathf.Clamp(r.CurRadius * 0.28f, 90f, 240f);
		for (int p = 0; p < probes && left > 0; p++)
		{
			float angle = angleOffset + p * (2f * Pi / probes);
			Vector3 centre = new Vector3(
				r.GlobalX + Mathf.Cos(angle) * r.CurRadius + datum.x,
				seaY + r.CurHeight * 0.35f,
				r.GlobalZ + Mathf.Sin(angle) * r.CurRadius + datum.z);
			int hits = Physics.OverlapSphereNonAlloc(centre, probeRadius, TsunamiColliders, ~0, QueryTriggerInteraction.Ignore);
			for (int c = 0; c < hits && left > 0; c++)
			{
				Collider col = TsunamiColliders[c];
				TsunamiColliders[c] = null;
				if (col == null) continue;
				Bounds bounds = col.bounds;
				float waveH = TsunamiHeightAt(in r, bounds.center, datum);
				if (waveH <= 1.0f) continue;
				float depth = seaY + waveH - bounds.min.y;
				if (depth < 0.5f) continue;
				IDamageable damageable = col.gameObject.GetComponent<IDamageable>();
				if (damageable == null) continue;
				Unit unit = damageable.GetUnit();
				if (unit != null && (unit.disabled || !unit.IsServer || IsProtected(unit))) continue;
				float norm = depth / LethalInundationM;
				try
				{
					damageable.TakeDamage(0f, 2500f * norm * Mathf.Sqrt(norm), 1f, 0f, 0f, PersistentID.None);
					left--;
				}
				catch { }
			}
		}
	}
	internal static void SpawnExplosion(Vector3 localPos, float yieldVal, bool isNuclear, Vector3 directionalNormal = default)
	{
		bool allowTsunami = NuclearOceanPlugin.IsTsunamiEnabled;
		bool allowRing = NuclearOceanPlugin.IsVisualEnabled && NuclearOceanPlugin.IsShockwaveWaterRingEnabled;
		if (!allowTsunami && !allowRing) return;
		float power = isNuclear ? Mathf.Clamp(yieldVal * 1000f, 100f, 500000f) : Mathf.Max(yieldVal, 1f);
		float scale = Mathf.Pow(power / 100f, 1f / 3f);
		float seaY = Datum.LocalSeaY, alt = localPos.y - seaY;
		float maxAlt = isNuclear ? Mathf.Clamp(40f + 80f * scale, 250f, 2000f) : 40f + 80f * scale;
		if (alt > maxAlt || alt < -2f * maxAlt) return;
		bool isTsunami = isNuclear && alt <= 35.0f && !Physics.Raycast(
			new Vector3(localPos.x, seaY + 60f, localPos.z), Vector3.down, 59.5f, PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore);
		if (isTsunami ? !allowTsunami : !allowRing) return;
		Vector3 datum = Datum.originPosition;
		float altFactor = Mathf.Clamp01(1f - Mathf.Max(0f, alt) / Mathf.Max(maxAlt, 1f));
		ExplosionRing r = new ExplosionRing
		{
			Active = true,
			IsTsunami = isTsunami,
			GlobalX = localPos.x - datum.x,
			GlobalZ = localPos.z - datum.z,
			SpawnTime = _simTime
		};
		if (isTsunami)
		{
			float yScale = Mathf.Pow(Mathf.Max(yieldVal, 0.25f), 0.36f);
			r.MaxRadius = Mathf.Clamp(1800f + 950f * yScale, 2000f, 8500f);
			r.WaveSpeed = Mathf.Clamp(48f + 12f * Mathf.Pow(Mathf.Max(yieldVal, 0.25f), 0.25f), 50f, 110f);
			r.Duration = r.MaxRadius / r.WaveSpeed;
			r.PeakHeight = Mathf.Clamp(14.0f + 16.0f * yScale, 14.0f, 85.0f) * Mathf.Clamp01(altFactor * 1.15f);
			r.PeakFoam = Mathf.Clamp(1.35f + 0.35f * yScale, 1.35f, 2.5f) * altFactor;
			r.PhaseK = Mathf.Clamp(0.022f / Mathf.Pow(Mathf.Max(yieldVal, 1f), 0.14f), 0.0085f, 0.024f);
		}
		else
		{
			r.MaxRadius = Mathf.Clamp(300f * scale, 85f, 1300f);
			r.Duration = 4f + r.MaxRadius / 115f;
			r.WaveSpeed = r.MaxRadius / r.Duration;
			r.PeakHeight = Mathf.Clamp(2.2f * scale, 0.6f, 8.5f) * altFactor;
			r.PeakFoam = Mathf.Clamp(1.25f * scale, 0.65f, 2.2f) * altFactor;
			r.PhaseK = 0.04f;
			float dirLen = Mathf.Sqrt(directionalNormal.x * directionalNormal.x + directionalNormal.z * directionalNormal.z);
			if (dirLen > 0.01f && directionalNormal.sqrMagnitude > 0.01f)
			{
				r.IsDirectional = true;
				r.DirX = directionalNormal.x / dirLen;
				r.DirZ = directionalNormal.z / dirLen;
				r.PeakHeight *= 0.6f;
				r.PeakFoam *= 0.7f;
			}
		}
		Explosions[_explosionCursor++ % MaxExplosions] = r;
	}
	internal static void RecordDownwash(int sourceId, Vector3 localPos, float radius, float strength, bool isSupersonic = false)
	{
		if (!NuclearOceanPlugin.IsVisualEnabled || !NuclearOceanPlugin.IsDownwashOverlayEnabled) return;
		Vector3 datum = Datum.originPosition;
		float gx = localPos.x - datum.x, gz = localPos.z - datum.z;
		int free = -1, oldest = 0, newest = -1;
		float oldestTime = float.MaxValue, newestTime = -1f;
		for (int i = 0; i < MaxDownwash; i++)
		{
			ref DownwashStamp dw = ref Downwashes[i];
			if (!dw.Active)
			{
				if (free < 0) free = i;
			}
			else if (dw.SourceId == sourceId && dw.LastSeenTime > newestTime)
			{
				newestTime = dw.LastSeenTime;
				newest = i;
			}
			if (dw.LastSeenTime < oldestTime)
			{
				oldestTime = dw.LastSeenTime;
				oldest = i;
			}
		}
		if (newest >= 0)
		{
			ref DownwashStamp prev = ref Downwashes[newest];
			float dx = gx - prev.GlobalX, dz = gz - prev.GlobalZ;
			float minStep = Mathf.Max(radius * 0.45f, isSupersonic ? 16f : 4.5f);
			if (dx * dx + dz * dz < minStep * minStep && _simTime - prev.LastSeenTime < (isSupersonic ? 0.10f : 0.22f))
			{
				prev.Strength = Mathf.Max(prev.Strength, strength);
				prev.Radius = Mathf.Max(prev.Radius, radius);
				return;
			}
		}
		Downwashes[free >= 0 ? free : oldest] = new DownwashStamp
		{
			Active = true,
			IsSupersonic = isSupersonic,
			SourceId = sourceId,
			GlobalX = gx,
			GlobalZ = gz,
			Radius = radius,
			Strength = strength,
			LastSeenTime = _simTime
		};
	}
	internal static void SpawnSplash(Vector3 localPos, float sizeMeters)
	{
		if (!NuclearOceanPlugin.IsVisualEnabled || !NuclearOceanPlugin.IsSplashOverlaysEnabled) return;
		float size = Mathf.Clamp(sizeMeters, 4f, 45f);
		Vector3 datum = Datum.originPosition;
		Splashes[_splashCursor++ % MaxSplashes] = new SplashRing
		{
			Active = true,
			GlobalX = localPos.x - datum.x,
			GlobalZ = localPos.z - datum.z,
			SpawnTime = _simTime,
			Duration = Mathf.Clamp(1.8f + size * 0.14f, 1.8f, 6.5f),
			MaxRadius = size * 2.2f,
			PeakHeight = Mathf.Clamp(size * 0.045f, 0.18f, 1.6f),
			PeakFoam = Mathf.Clamp01(0.45f + size * 0.025f)
		};
	}
	internal static void SampleHeightAndSlopes(float gx, float gz, ref float height, ref float slopeX, ref float slopeZ, ref float foam)
	{
		float vx = 0f, vy = 0f, vz = 0f;
		SampleHeightSlopesAndVel(gx, gz, ref height, ref slopeX, ref slopeZ, ref vx, ref vy, ref vz, ref foam);
	}
	internal static void SampleHeightSlopesAndVel(
		float gx, float gz,
		ref float height, ref float slopeX, ref float slopeZ,
		ref float velX, ref float velY, ref float velZ, ref float foam)
	{
		for (int i = 0; ActiveExplosionCount > 0 && i < MaxExplosions; i++)
		{
			ref ExplosionRing r = ref Explosions[i];
			if (!r.Active || r.CurRadius < 1f) continue;
			float dx = gx - r.GlobalX, dz = gz - r.GlobalZ, dSq = dx * dx + dz * dz;
			if (dSq > r.OuterSq || dSq < r.InnerSq) continue;
			float dist = Mathf.Sqrt(dSq), h, dHdR, surge, lift, ringFoam;
			if (r.IsTsunami)
			{
				float phase = (dist - r.CurRadius) * r.PhaseK;
				if (phase < -Pi || phase > Pi) continue;
				float denom = phase * phase + 1.0f, curve = 1.0f / denom - 0.10f, taper = 0.5f + 0.5f * Mathf.Cos(phase);
				h = curve * taper * r.CurHeight;
				dHdR = (-2f * phase / (denom * denom) * taper - curve * 0.5f * Mathf.Sin(phase)) * r.CurHeight * r.PhaseK;
				surge = Mathf.Clamp(h * 0.85f, -12f, 45f);
				lift = Mathf.Clamp(-dHdR * r.WaveSpeed, -30f, 38f);
				ringFoam = Mathf.Clamp01(Mathf.Max(0f, curve) * taper * r.CurFoam + Mathf.Max(0f, h) * (1f / 26f));
			}
			else
			{
				float weight = r.IsDirectional && dist > 0.5f
					? Mathf.Clamp01((dx * r.DirX + dz * r.DirZ) / dist * 0.65f + 0.35f)
					: 1f;
				float u = dist / r.CurRadius;
				float uCrest = (u - RingCenter) / RingSigma, uTrough = (u - TroughCenter) / TroughSigma;
				float crest = Mathf.Exp(-0.5f * uCrest * uCrest);
				float trough = Mathf.Exp(-0.5f * uTrough * uTrough) * TroughDepthRatio;
				h = (crest - trough) * r.CurHeight * weight;
				dHdR = (uTrough / TroughSigma * trough - uCrest / RingSigma * crest) * r.CurHeight * weight / r.CurRadius;
				surge = Mathf.Clamp(h * 0.70f, -6f, 12f);
				lift = Mathf.Clamp(-dHdR * r.WaveSpeed * 0.5f, -10f, 12f);
				ringFoam = crest * r.CurFoam * weight;
			}
			height += h;
			if (dist > 0.5f)
			{
				float nx = dx / dist, nz = dz / dist;
				slopeX += dHdR * nx;
				slopeZ += dHdR * nz;
				velX += nx * surge;
				velZ += nz * surge;
				velY += lift;
			}
			if (ringFoam > foam) foam = ringFoam;
		}
		for (int i = 0; ActiveDownwashCount > 0 && i < MaxDownwash; i++)
		{
			ref DownwashStamp dw = ref Downwashes[i];
			if (!dw.Active) continue;
			float age = _simTime - dw.LastSeenTime;
			if (age < 0f || age >= DownwashDuration) continue;
			float radius = dw.Radius + age * (dw.IsSupersonic ? 11.5f : 4.6f), outer = radius * 2.1f;
			float dx = gx - dw.GlobalX, dz = gz - dw.GlobalZ, dSq = dx * dx + dz * dz;
			if (dSq > outer * outer) continue;
			float left = 1f - age / DownwashDuration;
			float strength = dw.Strength * left * Mathf.Sqrt(left);
			float dist = Mathf.Sqrt(dSq), u = dist / Mathf.Max(radius, 1f);
			float uRim = (u - 1.02f) / 0.36f;
			float bowl = Mathf.Exp(-u * u * 1.4f) * Mathf.Clamp01(1f - age * (dw.IsSupersonic ? 0.55f : 0.72f));
			float rim = Mathf.Exp(-uRim * uRim);
			float ripple = Mathf.Sin(dist * 0.65f - age * 7.5f) * Mathf.Exp(-u * 0.85f) * 0.18f;
			float bowlDepth = dw.IsSupersonic ? 1.15f : 0.62f, rimHeight = dw.IsSupersonic ? 0.78f : 0.38f;
			height += (rimHeight * rim - bowlDepth * bowl + ripple) * strength;
			if (dist > 0.5f)
			{
				float nx = dx / dist, nz = dz / dist;
				float dHdR = (bowlDepth * 2.8f * u * bowl - rimHeight * 2f * uRim / 0.36f * rim) * strength / Mathf.Max(radius, 1f);
				float wash = (rim * 1.8f + bowl * 1.2f) * strength;
				slopeX += dHdR * nx;
				slopeZ += dHdR * nz;
				velX += nx * wash;
				velZ += nz * wash;
			}
			foam = Mathf.Max(foam, Mathf.Clamp01((0.60f * bowl + 0.82f * rim) * strength));
		}
		for (int i = 0; ActiveSplashCount > 0 && i < MaxSplashes; i++)
		{
			ref SplashRing s = ref Splashes[i];
			if (!s.Active || s.CurRadius < 0.5f) continue;
			float dx = gx - s.GlobalX, dz = gz - s.GlobalZ, dSq = dx * dx + dz * dz, outer = s.CurRadius * 1.45f;
			if (dSq > outer * outer) continue;
			float dist = Mathf.Sqrt(dSq), u = dist / s.CurRadius, uRing = (u - 0.85f) / 0.22f;
			float ring = Mathf.Exp(-uRing * uRing);
			float dip = Mathf.Exp(-u * u * 3.5f) * 0.4f * (1f - s.NormAge);
			height += (ring - dip) * s.CurHeight;
			if (dist > 0.4f)
			{
				float dHdR = -2f * uRing / 0.22f * ring * s.CurHeight / s.CurRadius;
				slopeX += dHdR * (dx / dist);
				slopeZ += dHdR * (dz / dist);
			}
			foam = Mathf.Max(foam, Mathf.Clamp01((ring * 0.85f + dip * 1.1f) * s.CurFoam));
		}
	}
	internal static int CopyActiveDownwashes(DownwashStamp[] dst)
	{
		int count = 0;
		for (int i = 0; i < MaxDownwash && count < dst.Length; i++)
			if (Downwashes[i].Active) dst[count++] = Downwashes[i];
		return count;
	}
	internal static int CopyActiveExplosions(ExplosionRing[] dst)
	{
		int count = 0;
		for (int i = 0; i < MaxExplosions && count < dst.Length; i++)
			if (Explosions[i].Active) dst[count++] = Explosions[i];
		return count;
	}
	internal static int CopyActiveSplashes(SplashRing[] dst)
	{
		int count = 0;
		for (int i = 0; i < MaxSplashes && count < dst.Length; i++)
			if (Splashes[i].Active) dst[count++] = Splashes[i];
		return count;
	}
}