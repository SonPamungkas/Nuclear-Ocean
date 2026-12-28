using System;
using System.Runtime.CompilerServices;
using UnityEngine;
namespace NuclearOcean;
internal readonly struct WaterSheet
{
	private const float SamePlaneM = 0.5f;
	private const float SameNormalDot = 0.99999f;
	internal readonly Vector3 Point, Normal;
	internal WaterSheet(Vector3 point, Vector3 normal)
	{
		Point = point;
		Normal = normal;
	}
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	internal float HeightAt(float x, float z) =>
		Point.y - (Normal.x * (x - Point.x) + Normal.z * (z - Point.z)) / Normal.y;
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	internal float Above(Vector3 p) =>
		(p.x - Point.x) * Normal.x + (p.y - Point.y) * Normal.y + (p.z - Point.z) * Normal.z;
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	internal bool Matches(in WaterSheet other) =>
		(Normal.x * other.Normal.x + Normal.y * other.Normal.y + Normal.z * other.Normal.z) >= SameNormalDot
		&& Mathf.Abs(Above(other.Point)) <= SamePlaneM;
}
internal sealed class WaterVisibility
{
	internal const int None = -2;
	internal const int Sea = -1;
	internal const int Slots = 4;
	private const int Columns = 32, Rows = 18, Rays = Columns * Rows;
	private const int RaysPerFrame = 96;
	private const float MaxDistanceM = 25000f;
	private const float SwitchRatio = 1.25f;
	private const int KeepSweeps = 10;
	private readonly Vector3[] _corners = new Vector3[4];
	private readonly int[] _hits = new int[Rays];
	private readonly int[] _targets = { None, None, None, None };
	private readonly int[] _counts = new int[Slots];
	private readonly int[] _missed = new int[Slots];
	private int[] _rawCounts = new int[64];
	private int[] _sheetCounts = new int[64];
	private int _next;
	internal int[] Targets => _targets;
	internal bool HasSea { get; private set; }
	internal void Update(Camera cam, float seaY, bool seaEnabled, InlandWaterSurface lakes)
	{
		cam.CalculateFrustumCorners(new Rect(0f, 0f, 1f, 1f), 1f, Camera.MonoOrStereoscopicEye.Mono, _corners);
		Transform camT = cam.transform;
		Vector3 origin = camT.position;
		Vector3 c0 = camT.TransformDirection(_corners[0]);
		Vector3 c1 = camT.TransformDirection(_corners[1]);
		Vector3 c2 = camT.TransformDirection(_corners[2]);
		Vector3 c3 = camT.TransformDirection(_corners[3]);
		const float invCols = 1f / Columns;
		const float invRows = 1f / Rows;
		for (int n = 0; n < RaysPerFrame && _next < Rays; n++, _next++)
		{
			float u = (_next % Columns + 0.5f) * invCols;
			float v = (_next / Columns + 0.5f) * invRows;
			float bx = c0.x + (c3.x - c0.x) * u, by = c0.y + (c3.y - c0.y) * u, bz = c0.z + (c3.z - c0.z) * u;
			float tx = c1.x + (c2.x - c1.x) * u, ty = c1.y + (c2.y - c1.y) * u, tz = c1.z + (c2.z - c1.z) * u;
			float dx = bx + (tx - bx) * v, dy = by + (ty - by) * v, dz = bz + (tz - bz) * v;
			float invLen = 1f / Mathf.Sqrt(dx * dx + dy * dy + dz * dz);
			_hits[_next] = Cast(origin, new Vector3(dx * invLen, dy * invLen, dz * invLen), seaY, seaEnabled, lakes);
		}
		if (_next < Rays) return;
		_next = 0;
		Pick(lakes);
	}
	private static int Cast(Vector3 origin, Vector3 dir, float seaY, bool seaEnabled, InlandWaterSurface lakes)
	{
		int water = None;
		float distance = MaxDistanceM;
		if (seaEnabled && origin.y > seaY && dir.y < -1e-4f)
		{
			float t = (seaY - origin.y) / dir.y;
			if (t < distance) { distance = t; water = Sea; }
		}
		if (lakes != null && lakes.TryHit(origin, dir, ref distance, out int lake)) water = lake;
		if ((water == Sea || (lakes != null && lakes.IsBuried(water)))
			&& Physics.Raycast(origin, dir, distance - 1f, PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore))
			return None;
		return water;
	}
	private void Pick(InlandWaterSurface lakes)
	{
		int lakeCount = lakes != null ? lakes.EntryCount : 0;
		if (_rawCounts.Length < lakeCount)
		{
			int cap = Mathf.Max(64, lakeCount * 2);
			_rawCounts = new int[cap];
			_sheetCounts = new int[cap];
		}
		if (lakeCount > 0)
		{
			Array.Clear(_rawCounts, 0, lakeCount);
			Array.Clear(_sheetCounts, 0, lakeCount);
		}
		int seaHits = 0;
		for (int i = 0; i < Rays; i++)
		{
			int h = _hits[i];
			if (h == Sea) seaHits++;
			else if ((uint)h < (uint)lakeCount) _rawCounts[h]++;
		}
		for (int i = 0; i < lakeCount; i++)
		{
			if (_rawCounts[i] == 0) continue;
			int total = _rawCounts[i];
			for (int j = 0; j < lakeCount; j++)
				if (j != i && _rawCounts[j] > 0 && lakes.SameSheet(i, j)) total += _rawCounts[j];
			_sheetCounts[i] = total;
		}
		for (int s = 0; s < Slots; s++)
		{
			int t = _targets[s];
			if (t == None) continue;
			int cnt = t == Sea ? seaHits : ((uint)t < (uint)lakeCount ? _sheetCounts[t] : 0);
			_counts[s] = cnt;
			if (cnt > 0) _missed[s] = 0;
			else if (++_missed[s] >= KeepSweeps) Set(s, None);
		}
		for (int pass = 0; pass < Slots; pass++)
		{
			int best = None, bestCount = 0;
			if (seaHits > 0 && !Covered(Sea, lakes))
			{
				best = Sea;
				bestCount = seaHits;
			}
			for (int i = 0; i < lakeCount; i++)
			{
				int cnt = _sheetCounts[i];
				if (cnt <= bestCount || Covered(i, lakes)) continue;
				best = i;
				bestCount = cnt;
			}
			if (best == None) break;
			int slot = 0;
			for (int s = 0; s < Slots; s++)
			{
				if (_targets[s] == None) { slot = s; break; }
				if (_counts[s] < _counts[slot]) slot = s;
			}
			if (_targets[slot] != None && bestCount <= _counts[slot] * SwitchRatio) break;
			Set(slot, best);
			_counts[slot] = bestCount;
			_missed[slot] = 0;
		}
		bool sea = false;
		for (int s = 0; s < Slots; s++)
			if (_targets[s] == Sea) { sea = true; break; }
		HasSea = sea;
	}
	private void Set(int slot, int water)
	{
		if (NuclearOceanPlugin.IsDebugLogging)
			NuclearOceanPlugin.Log?.LogInfo($"[WaterSwitch] frame={Time.frameCount} slot{slot} {_targets[slot]}->{water}");
		_targets[slot] = water;
	}
	private bool Covered(int water, InlandWaterSurface lakes)
	{
		for (int s = 0; s < Slots; s++)
		{
			int t = _targets[s];
			if (t == None) continue;
			if (t == water || (t >= 0 && water >= 0 && lakes != null && lakes.SameSheet(t, water)))
				return true;
		}
		return false;
	}
}