using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using UnityEngine;
namespace NuclearOcean;
internal sealed class ShipHullState
{
	private const int MaxTrackPoints = 48;
	private const int MaxHulls = 3;
	private const int MaxVisibleTracks = 16;
	private const float TrackViewRange = 4200f, StampViewRange = 3600f;
	internal struct TrackPoint
	{
		public float GlobalX, GlobalZ, Time, BowAmp, SpreadSpeed, SpeedNorm;
	}
	internal struct VisibleWakeTrack
	{
		public TrackPoint[] Points; 
		public int Count;
		public float HalfBeam, Duration, MinGX, MaxGX, MinGZ, MaxGZ;
	}
	internal struct ShipWaveStamp
	{
		public Ship ShipRef;
		public float HullCenterLocalX, HullCenterLocalZ, GlobalX, GlobalZ, FwdX, FwdZ, RightX, RightZ, HalfLength, HalfBeam;
		public float ForwardSpeed, SpeedNorm, DisplacementScale, BowCrestAmp, TroughDepth, BowPlungeAmp;
		public float MeanWaveY, BowImmersion, MidImmersion, SternImmersion, HullRollRate, HeaveVel, MaxRadiusSq;
		public int BowCount;
		public float BowX0, BowX1, BowX2;
	}
	private static readonly ConditionalWeakTable<Ship, ShipHullState> Table = new ConditionalWeakTable<Ship, ShipHullState>();
	private static readonly List<Ship> ActiveShips = new List<Ship>(32);
	private static readonly HashSet<Ship> ActiveSet = new HashSet<Ship>();
	private static readonly List<ShipHullState> RetiredStates = new List<ShipHullState>(16);
	private static readonly FieldInfo WakeParticlesField = typeof(Ship).GetField("wakeParticles", BindingFlags.Instance | BindingFlags.NonPublic);
	private static readonly FieldInfo WakeSystemField = WakeParticlesField?.FieldType.GetElementType()?.GetField("system", BindingFlags.Instance | BindingFlags.NonPublic);
	internal static readonly VisibleWakeTrack[] VisibleTracks = new VisibleWakeTrack[MaxVisibleTracks];
	internal static int VisibleTrackCount;
	internal float HalfLength = 45f, HalfBeam = 8f, Draft = 4.5f;
	internal float HullCenterLocalX, HullCenterLocalZ;
	internal float DisplacementScale, MetacentricFactor, SwellResponseFactor, ChopResponseWeight;
	internal float BaseDrag, BaseAngularDrag;
	internal bool BaseDragCaptured;
	internal float SmoothedBowPlunge, SmoothedHeaveVel, SmoothedWavePitchSlope, SmoothedWaveRollSlope, LastHeaveY;
	internal bool HasLastHeave;
	internal float LiveSubmergedSum, LiveWaveVelYSum, LiveSlopeXSum, LiveSlopeZSum;
	internal int LivePartSamples, LivePhysicsFrame = -1;
	internal ParticleSystem[] VanillaWakeSystems = Array.Empty<ParticleSystem>();
	internal readonly Vector3[] BowLocalOffsets = new Vector3[MaxHulls];
	internal readonly Vector3[] SternLocalOffsets = new Vector3[MaxHulls];
	internal int BowCount, SternCount;
	private readonly TrackPoint[][] _trackRings = new TrackPoint[MaxHulls][];
	private readonly int[] _trackHeads = new int[MaxHulls];
	private readonly int[] _trackCounts = new int[MaxHulls];
	private float _trackDuration = 38f;
	static ShipHullState()
	{
		for (int i = 0; i < MaxVisibleTracks; i++) VisibleTracks[i].Points = new TrackPoint[MaxTrackPoints];
	}
	private ShipHullState(Ship ship)
	{
		for (int b = 0; b < MaxHulls; b++) _trackRings[b] = new TrackPoint[MaxTrackPoints];
		if (ship.definition != null)
		{
			HalfLength = Mathf.Max(ship.definition.length, 16f) * 0.5f;
			HalfBeam = Mathf.Max(ship.definition.width, 4f) * 0.5f;
			Draft = Mathf.Clamp(Mathf.Max(ship.definition.height, 4f) * 0.28f, 1.5f, 12f);
		}
		MeasureHull(ship);
		FindWakeEmitters(ship);
		float volume = HalfLength * 2f * (HalfBeam * 2f) * Draft * 0.56f;
		if (ship.rb != null && ship.rb.mass > 100f) volume = Mathf.Max(volume, ship.rb.mass / 1025f);
		DisplacementScale = Mathf.Clamp(Mathf.Pow(Mathf.Clamp(volume, 120f, 180000f) / 4000f, 0.3333f), 0.45f, 2.6f);
		MetacentricFactor = Mathf.Clamp(Mathf.Sqrt(HalfBeam * HalfBeam / Mathf.Max(Draft * HalfLength * 0.15f, 1f)), 0.70f, 1.80f);
		SwellResponseFactor = Mathf.Clamp(0.62f / (0.65f + 0.85f * DisplacementScale), 0.14f, 0.72f);
		ChopResponseWeight = Mathf.Clamp(1f / (1f + Mathf.Pow(HalfLength / 22f, 1.85f)), 0.03f, 0.65f);
	}
	internal static ShipHullState GetOrCreate(Ship ship)
	{
		if (!Table.TryGetValue(ship, out ShipHullState state)) Table.Add(ship, state = new ShipHullState(ship));
		if (ActiveSet.Add(ship)) ActiveShips.Add(ship);
		return state;
	}
	internal static void ClearActiveRegistry()
	{
		ActiveShips.Clear();
		ActiveSet.Clear();
		RetiredStates.Clear();
		VisibleTrackCount = 0;
	}
	internal static void BuildVisibleWakeTracks(float simTime, Vector3 camPos, Vector3 datum)
	{
		VisibleTrackCount = 0;
		float camGX = camPos.x - datum.x, camGZ = camPos.z - datum.z;
		for (int i = 0; i < ActiveShips.Count && VisibleTrackCount < MaxVisibleTracks; i++)
			if (ActiveShips[i] != null && Table.TryGetValue(ActiveShips[i], out ShipHullState state)) state.AppendTracks(simTime, camGX, camGZ);
		for (int i = RetiredStates.Count - 1; i >= 0; i--)
			if (!RetiredStates[i].AppendTracks(simTime, camGX, camGZ)) RetiredStates.RemoveAt(i);
	}
	private bool AppendTracks(float simTime, float camGX, float camGZ)
	{
		bool alive = false;
		float halfBeam = HalfBeam / BowCount;
		for (int b = 0; b < BowCount; b++)
		{
			int count = _trackCounts[b], head = _trackHeads[b];
			if (count < 2) continue;
			TrackPoint[] ring = _trackRings[b];
			float headAge = simTime - ring[head].Time;
			if (headAge < 0f || headAge > _trackDuration) continue;
			alive = true;
			if (VisibleTrackCount >= MaxVisibleTracks) continue;
			float dx = ring[head].GlobalX - camGX, dz = ring[head].GlobalZ - camGZ;
			if (dx * dx + dz * dz > TrackViewRange * TrackViewRange) continue;
			ref VisibleWakeTrack track = ref VisibleTracks[VisibleTrackCount];
			int n = 0;
			float minX = float.MaxValue, maxX = float.MinValue, minZ = float.MaxValue, maxZ = float.MinValue, pad = 0f;
			for (int k = 0; k < count; k++)
			{
				TrackPoint p = ring[(head - k + MaxTrackPoints) % MaxTrackPoints];
				float age = simTime - p.Time;
				if (age < 0f || age > _trackDuration) break;
				track.Points[n++] = p;
				minX = Mathf.Min(minX, p.GlobalX);
				maxX = Mathf.Max(maxX, p.GlobalX);
				minZ = Mathf.Min(minZ, p.GlobalZ);
				maxZ = Mathf.Max(maxZ, p.GlobalZ);
				pad = Mathf.Max(pad, p.SpreadSpeed * age + Mathf.Clamp(halfBeam * 0.35f + age * 0.65f, 3f, 20f) * 3.0f);
			}
			if (n < 2) continue;
			track.Count = n;
			track.HalfBeam = halfBeam;
			track.Duration = _trackDuration;
			track.MinGX = minX - pad;
			track.MaxGX = maxX + pad;
			track.MinGZ = minZ - pad;
			track.MaxGZ = maxZ + pad;
			VisibleTrackCount++;
		}
		return alive;
	}
	private void PushTrackPoint(int b, in TrackPoint p, float segStep)
	{
		TrackPoint[] ring = _trackRings[b];
		int head = _trackHeads[b], count = _trackCounts[b];
		if (count > 0)
		{
			float moved = Distance(in ring[head], in p);
			if (moved >= 180f) count = 0; 
			else if (count == 1)
			{
				if (moved < 1.5f) return;
			}
			else if (Distance(in ring[(head - 1 + MaxTrackPoints) % MaxTrackPoints], in p) < segStep)
			{
				ring[head] = p;
				return;
			}
		}
		_trackHeads[b] = head = (head + 1) % MaxTrackPoints;
		ring[head] = p;
		_trackCounts[b] = Mathf.Min(count + 1, MaxTrackPoints);
	}
	private static float Distance(in TrackPoint a, in TrackPoint b)
	{
		float dx = b.GlobalX - a.GlobalX, dz = b.GlobalZ - a.GlobalZ;
		return Mathf.Sqrt(dx * dx + dz * dz);
	}
	private static Vector3 Corner(Vector3 min, Vector3 max, int i) =>
		new Vector3((i & 4) == 0 ? min.x : max.x, (i & 2) == 0 ? min.y : max.y, (i & 1) == 0 ? min.z : max.z);
	private void MeasureHull(Ship ship)
	{
		Matrix4x4 worldToShip = ship.transform.worldToLocalMatrix;
		List<Vector3> points = new List<Vector3>(256);
		foreach (MeshFilter filter in ship.GetComponentsInChildren<MeshFilter>(false))
		{
			Mesh mesh = filter.sharedMesh;
			if (mesh == null) continue;
			Matrix4x4 toShip = worldToShip * filter.transform.localToWorldMatrix;
			Bounds bounds = mesh.bounds;
			if (toShip.MultiplyPoint3x4(bounds.center).y > 12f) continue; 
			if (mesh.isReadable && mesh.vertexCount > 0)
			{
				Vector3[] verts = mesh.vertices;
				int stride = Mathf.Max(1, verts.Length / 1024);
				for (int v = 0; v < verts.Length; v += stride)
				{
					Vector3 p = toShip.MultiplyPoint3x4(verts[v]);
					if (p.y >= -12f && p.y <= 5.5f) points.Add(p);
				}
				continue;
			}
			Vector3 size = toShip.MultiplyVector(bounds.size);
			if (Mathf.Max(Mathf.Abs(size.x), Mathf.Abs(size.z)) < 4f) continue; 
			for (int i = 0; i < 8; i++)
			{
				Vector3 p = toShip.MultiplyPoint3x4(Corner(bounds.min, bounds.max, i));
				if (p.y >= -12f && p.y <= 6.5f) points.Add(p);
			}
		}
		float buoyMinZ = float.MaxValue, buoyMaxZ = float.MinValue, buoyBeam = 0f;
		int buoyant = 0;
		for (int i = 0; ship.parts != null && i < ship.parts.Count; i++)
		{
			ShipPart part = ship.parts[i];
			if (part == null) continue;
			bool isHull = part.originalDisplacement > 0.1f;
			foreach (Collider col in part.GetComponentsInChildren<Collider>(false))
			{
				if (col.isTrigger) continue;
				Bounds bounds;
				if (col is BoxCollider box) bounds = new Bounds(box.center, box.size);
				else if (col is MeshCollider meshCol && meshCol.sharedMesh != null) bounds = meshCol.sharedMesh.bounds;
				else continue;
				Matrix4x4 toShip = worldToShip * col.transform.localToWorldMatrix;
				if (!isHull && toShip.MultiplyPoint3x4(bounds.center).y > 5.0f) continue;
				for (int k = 0; k < 8; k++)
				{
					Vector3 p = toShip.MultiplyPoint3x4(Corner(bounds.min, bounds.max, k));
					if (isHull)
					{
						buoyMinZ = Mathf.Min(buoyMinZ, p.z);
						buoyMaxZ = Mathf.Max(buoyMaxZ, p.z);
						buoyBeam = Mathf.Max(buoyBeam, Mathf.Abs(p.x));
						buoyant++;
					}
					if (p.y >= -12f && p.y <= 5.5f) points.Add(p);
				}
			}
		}
		bool hasBuoyantLength = buoyant >= 4 && buoyMaxZ > buoyMinZ + 6f;
		if (points.Count < 4)
		{
			if (hasBuoyantLength) SetHull(0f, buoyMinZ, buoyMaxZ, buoyBeam);
			return;
		}
		float minZ = float.MaxValue, maxZ = float.MinValue;
		foreach (Vector3 p in points)
		{
			minZ = Mathf.Min(minZ, p.z);
			maxZ = Mathf.Max(maxZ, p.z);
		}
		if (hasBuoyantLength)
		{
			minZ = Mathf.Min(minZ, buoyMinZ);
			maxZ = Mathf.Max(maxZ, buoyMaxZ);
		}
		if (maxZ - minZ < 6f) return;
		float bowSliceZ = maxZ - (maxZ - minZ) * 0.10f, bowMinX = float.MaxValue, bowMaxX = float.MinValue;
		foreach (Vector3 p in points)
		{
			if (p.z < bowSliceZ) continue;
			bowMinX = Mathf.Min(bowMinX, p.x);
			bowMaxX = Mathf.Max(bowMaxX, p.x);
		}
		float centreX = bowMinX <= bowMaxX ? (bowMinX + bowMaxX) * 0.5f : 0f;
		float beam = buoyant >= 4 && buoyBeam > 1.5f ? buoyBeam : 0f;
		if (beam <= 1.5f)
		{
			int low = 0;
			float anyBeam = 0f;
			foreach (Vector3 p in points)
			{
				float x = Mathf.Abs(p.x - centreX);
				anyBeam = Mathf.Max(anyBeam, x);
				if (p.y > 3.5f) continue;
				beam = Mathf.Max(beam, x);
				low++;
			}
			if (low < 4) beam = anyBeam;
		}
		SetHull(centreX, minZ, maxZ, beam);
		if (NuclearOceanPlugin.IsDebugLogging)
			NuclearOceanPlugin.Log?.LogInfo($"[ShipHullState] {ship.name}: bow=({centreX:F2}, {maxZ:F2}) stern={minZ:F2} halfLength={HalfLength:F2} halfBeam={HalfBeam:F2} points={points.Count} buoyant={buoyant}");
	}
	private void SetHull(float centreX, float minZ, float maxZ, float beam)
	{
		HullCenterLocalX = centreX;
		HullCenterLocalZ = (minZ + maxZ) * 0.5f;
		HalfLength = Mathf.Clamp((maxZ - minZ) * 0.5f, HalfLength * 0.65f, HalfLength * 1.25f);
		if (beam > 1.5f) HalfBeam = Mathf.Clamp(beam, HalfBeam * 0.45f, HalfBeam * 1.15f);
	}
	private void FindWakeEmitters(Ship ship)
	{
		if (WakeSystemField != null && WakeParticlesField.GetValue(ship) is Array wakes)
		{
			List<ParticleSystem> found = new List<ParticleSystem>(wakes.Length);
			foreach (object wake in wakes)
			{
				ParticleSystem system = wake == null ? null : WakeSystemField.GetValue(wake) as ParticleSystem;
				if (system == null) continue;
				found.Add(system);
				Vector3 local = ship.transform.InverseTransformPoint(system.transform.position);
				if (local.z >= HullCenterLocalZ) AddEmitter(BowLocalOffsets, ref BowCount, local, 1f);
				else AddEmitter(SternLocalOffsets, ref SternCount, local, -1f);
			}
			VanillaWakeSystems = found.ToArray();
		}
		if (BowCount == 0) BowLocalOffsets[BowCount++] = new Vector3(HullCenterLocalX, 0f, HullCenterLocalZ + HalfLength);
		if (SternCount > 0) return;
		for (int b = 0; b < BowCount; b++) SternLocalOffsets[b] = new Vector3(BowLocalOffsets[b].x, 0f, HullCenterLocalZ - HalfLength * 0.88f);
		SternCount = BowCount;
	}
	private static void AddEmitter(Vector3[] offsets, ref int count, Vector3 local, float outward)
	{
		local.y = 0f;
		for (int i = 0; i < count; i++)
		{
			if (Mathf.Abs(offsets[i].x - local.x) >= 2.0f) continue;
			if ((local.z - offsets[i].z) * outward > 0f) offsets[i] = local; 
			return;
		}
		if (count < MaxHulls) offsets[count++] = local;
	}
	internal static int CollectWaveStamps(Vector3 camPos, Vector3 datum, ShipWaveStamp[] stamps)
	{
		int count = 0;
		float seaY = Datum.LocalSeaY, simTime = WaveField.SimTime;
		float roughScale = 1f - 0.32f * Mathf.Clamp01((WaveField.CurrentSeaState - 5f) / 5f);
		for (int i = ActiveShips.Count - 1; i >= 0; i--)
		{
			Ship ship = ActiveShips[i];
			bool known = Table.TryGetValue(ship, out ShipHullState st);
			if (ship == null || ship.disabled || !ship.gameObject.activeInHierarchy)
			{
				if (known && !RetiredStates.Contains(st)) RetiredStates.Add(st);
				ActiveSet.Remove(ship);
				ActiveShips.RemoveAt(i);
				continue;
			}
			if (!known) continue;
			Transform tf = ship.transform;
			Vector3 pos = tf.position, fwd = tf.forward;
			WaveField.GetLocalWaterSurfaceY(pos, 30f, out bool isInland);
			if (isInland) continue;
			float flat = Mathf.Sqrt(fwd.x * fwd.x + fwd.z * fwd.z);
			if (flat < 1e-4f) continue;
			Rigidbody rb = ship.rb;
			float speed = rb != null ? Mathf.Max(0f, Vector3.Dot(rb.velocity, fwd)) : ship.speed;
			float speedNorm = Mathf.Clamp01((speed - 1.5f) / 11.5f); 
			float speedCurve = speedNorm * speedNorm * (3f - 2f * speedNorm);
			float bowAmp = 1.45f * speedCurve * Mathf.Clamp(st.DisplacementScale, 0.65f, 2.4f) * roughScale;
			st._trackDuration = Mathf.Lerp(28f, 52f, speedNorm);
			bool isSunk = ship.definition != null && pos.y < seaY - ship.definition.spawnOffset.y;
			if (speedNorm > 0.02f && !isSunk)
			{
				float segStep = Mathf.Clamp(st.HalfBeam * 1.6f, 12f, 26f);
				for (int b = 0; b < st.BowCount; b++)
				{
					Vector3 tip = tf.TransformPoint(st.BowLocalOffsets[b]);
					st.PushTrackPoint(b, new TrackPoint
					{
						GlobalX = tip.x - datum.x,
						GlobalZ = tip.z - datum.z,
						Time = simTime,
						BowAmp = st.BowCount > 1 ? bowAmp * 0.78f : bowAmp,
						SpreadSpeed = speed * 0.19f,
						SpeedNorm = speedNorm
					}, segStep);
				}
			}
			if (count >= stamps.Length) continue;
			float camDx = pos.x - camPos.x, camDz = pos.z - camPos.z;
			if (camDx * camDx + camDz * camDz > StampViewRange * StampViewRange) continue;
			float cx = st.HullCenterLocalX, cz = st.HullCenterLocalZ, reach = st.HalfLength * 0.88f;
			Vector3 centre = tf.TransformPoint(new Vector3(cx, 0f, cz));
			float meanWaveY = WaveField.SampleHeight(centre.x - datum.x, centre.z - datum.z);
			float draft = Mathf.Max(st.Draft, 2.5f), maxRadius = st.HalfLength * 4.2f + 120f;
			stamps[count++] = new ShipWaveStamp
			{
				ShipRef = ship,
				HullCenterLocalX = cx,
				HullCenterLocalZ = cz,
				GlobalX = centre.x - datum.x,
				GlobalZ = centre.z - datum.z,
				FwdX = fwd.x / flat,
				FwdZ = fwd.z / flat,
				RightX = fwd.z / flat,
				RightZ = -fwd.x / flat,
				HalfLength = st.HalfLength,
				HalfBeam = st.HalfBeam,
				ForwardSpeed = speed,
				SpeedNorm = speedNorm,
				DisplacementScale = st.DisplacementScale,
				BowCrestAmp = bowAmp,
				TroughDepth = 0.60f * speedCurve * Mathf.Clamp(st.DisplacementScale, 0.65f, 2.2f) * roughScale,
				BowPlungeAmp = st.SmoothedBowPlunge * roughScale,
				MeanWaveY = meanWaveY,
				BowImmersion = Immersion(tf.TransformPoint(new Vector3(cx, 0f, cz + reach)), datum, seaY, draft, 1.85f),
				MidImmersion = Mathf.Clamp((seaY + meanWaveY + draft * 0.90f - centre.y) / (draft * 0.95f), 0f, 1.65f),
				SternImmersion = Immersion(tf.TransformPoint(new Vector3(cx, 0f, cz - reach)), datum, seaY, draft, 1.65f),
				HullRollRate = rb != null ? Vector3.Dot(rb.angularVelocity, tf.forward) : 0f,
				HeaveVel = st.SmoothedHeaveVel,
				MaxRadiusSq = maxRadius * maxRadius,
				BowCount = st.BowCount,
				BowX0 = st.BowLocalOffsets[0].x - cx,
				BowX1 = st.BowLocalOffsets[1].x - cx,
				BowX2 = st.BowLocalOffsets[2].x - cx
			};
		}
		return count;
	}
	private static float Immersion(Vector3 p, Vector3 datum, float seaY, float draft, float max) =>
		Mathf.Clamp((seaY + WaveField.SampleHeight(p.x - datum.x, p.z - datum.z) + draft * 0.85f - p.y) / (draft * 0.95f), 0f, max);
}