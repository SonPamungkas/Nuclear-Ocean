using System;
using System.Runtime.CompilerServices;
using UnityEngine;
namespace NuclearOcean;
internal static class ShallowDepthField
{
	private const int GridSize = 96;
	private const float DefaultHalfSpanMeters = 1000.0f;
	private const float RebuildCooldownSec = 0.25f;
	private const float RayTopOffset = 2500.0f;
	private const float MaxProbeDepthMeters = 45.0f;
	private const float ContactFoamDepthMeters = 2.20f;
	private const int TimeSliceRowsPerStep = 24;
	private static float[] _depthMeters, _dryLandMask, _edgeFoam, _shoreDirX, _shoreDirZ;
	private static float _cellMeters = DefaultHalfSpanMeters * 2f / (GridSize - 1);
	private static float _invCellMeters = (GridSize - 1) / (DefaultHalfSpanMeters * 2f);
	private static float _halfSpanMeters = DefaultHalfSpanMeters;
	private static float _coreRadiusMeters = DefaultHalfSpanMeters * 0.80f;
	private static float _fadeEndMeters = DefaultHalfSpanMeters * 0.98f;
	private static float _originGX, _originGZ, _centerGX, _centerGZ;
	private static bool _valid, _hasSeabed;
	private static float[] _workDepth, _workDryLand, _prevDryLand, _smoothDepth;
	private static float[] _workEdgeFoam, _workEdgeTmp, _workDirX, _workDirZ, _prevDepth;
	private static float _prevCellMeters, _prevOriginGX, _prevOriginGZ;
	private static bool _hasPrev;
	private static bool _sliceInProgress;
	private static int _sliceNextRow, _sliceSeabedCount;
	private static float _sliceCellMeters, _sliceHalfSpanMeters, _sliceOriginGX, _sliceOriginGZ, _sliceSeaY;
	private static Vector3 _sliceDatumOrigin;
	private static float _nextRebuildTime, _forceRefreshAtTime;
	internal static void Reset()
	{
		_valid = _hasSeabed = _hasPrev = _sliceInProgress = false;
		_nextRebuildTime = _forceRefreshAtTime = 0f;
	}
	internal static void NotifyMapLoaded()
	{
		Reset();
		_forceRefreshAtTime = Time.time + 1.5f;
	}
	internal static void EnsureSynced(Vector3 camPos, Vector3 datumOrigin, float seaY, float targetRadiusMeters)
	{
		float targetHalfSpan = Mathf.Clamp(targetRadiusMeters, 600f, 15000f);
		if (camPos.y - seaY > targetHalfSpan + 4500f) return;
		if (_sliceInProgress)
		{
			StepTimeSlicedBuild();
			return;
		}
		float now = Time.time;
		float camGX = camPos.x - datumOrigin.x, camGZ = camPos.z - datumOrigin.z;
		bool forceRefresh = _forceRefreshAtTime > 0f && now >= _forceRefreshAtTime;
		bool rangeChanged = _valid && Mathf.Abs(targetHalfSpan - _halfSpanMeters) > Mathf.Max(_halfSpanMeters * 0.10f, 80f);
		if (!_valid)
		{
			if (forceRefresh) _forceRefreshAtTime = 0f;
			_nextRebuildTime = now + RebuildCooldownSec;
			RebuildOrScroll(camGX, camGZ, datumOrigin, seaY, targetHalfSpan, allowScroll: false, timeSlice: false);
			return;
		}
		if (forceRefresh || rangeChanged)
		{
			if (forceRefresh) _forceRefreshAtTime = 0f;
			_nextRebuildTime = now + RebuildCooldownSec;
			RebuildOrScroll(camGX, camGZ, datumOrigin, seaY, targetHalfSpan, allowScroll: false, timeSlice: true);
			return;
		}
		if (now < _nextRebuildTime) return;
		float moveThresh = _cellMeters * 10f;
		float dgx = camGX - _centerGX, dgz = camGZ - _centerGZ;
		if (dgx * dgx + dgz * dgz >= moveThresh * moveThresh)
		{
			_nextRebuildTime = now + RebuildCooldownSec;
			RebuildOrScroll(camGX, camGZ, datumOrigin, seaY, targetHalfSpan, allowScroll: true, timeSlice: true);
		}
	}
	private static void EnsureBuffers()
	{
		const int total = GridSize * GridSize;
		if (_depthMeters != null && _depthMeters.Length == total) return;
		_depthMeters = new float[total];
		_dryLandMask = new float[total];
		_edgeFoam = new float[total];
		_shoreDirX = new float[total];
		_shoreDirZ = new float[total];
		_workDepth = new float[total];
		_workDryLand = new float[total];
		_prevDryLand = new float[total];
		_smoothDepth = new float[total];
		_workEdgeFoam = new float[total];
		_workEdgeTmp = new float[total];
		_workDirX = new float[total];
		_workDirZ = new float[total];
		_prevDepth = new float[total];
		_hasPrev = false;
	}
	private static void RebuildOrScroll(float camGX, float camGZ, Vector3 datumOrigin, float seaY, float targetHalfSpan, bool allowScroll, bool timeSlice)
	{
		EnsureBuffers();
		float cellM = targetHalfSpan * 2f / (GridSize - 1);
		float invCell = 1f / cellM;
		float newOriginGX = Mathf.Floor((camGX - targetHalfSpan) * invCell) * cellM;
		float newOriginGZ = Mathf.Floor((camGZ - targetHalfSpan) * invCell) * cellM;
		if (allowScroll && _hasPrev && Mathf.Abs(cellM - _prevCellMeters) < 0.05f)
		{
			int shiftX = Mathf.RoundToInt((newOriginGX - _prevOriginGX) * invCell);
			int shiftZ = Mathf.RoundToInt((newOriginGZ - _prevOriginGZ) * invCell);
			if (shiftX == 0 && shiftZ == 0) return;
			if (Mathf.Abs(shiftX) <= 36 && Mathf.Abs(shiftZ) <= 36)
			{
				ScrollAndProbeExposed(newOriginGX, newOriginGZ, shiftX, shiftZ, datumOrigin, seaY, cellM, targetHalfSpan);
				return;
			}
		}
		_sliceCellMeters = cellM;
		_sliceHalfSpanMeters = targetHalfSpan;
		_sliceOriginGX = newOriginGX;
		_sliceOriginGZ = newOriginGZ;
		_sliceDatumOrigin = datumOrigin;
		_sliceSeaY = seaY;
		_sliceNextRow = 0;
		_sliceSeabedCount = 0;
		_sliceInProgress = true;
		if (!timeSlice) { while (_sliceInProgress) StepTimeSlicedBuild(); }
		else StepTimeSlicedBuild();
	}
	private static void ScrollAndProbeExposed(float newOriginGX, float newOriginGZ, int shiftX, int shiftZ, Vector3 datumOrigin, float seaY, float cellM, float halfSpanM)
	{
		const int n = GridSize, tileStep = 4;
		const float rayDist = RayTopOffset + MaxProbeDepthMeters;
		float tileHalfSpan = tileStep * cellM * 0.5f + 4f;
		float tileCenterOffset = (tileStep - 1) * cellM * 0.5f;
		float rayY = seaY + RayTopOffset;
		float checkCenterY = seaY + (RayTopOffset - MaxProbeDepthMeters) * 0.5f;
		Vector3 checkHalf = new Vector3(tileHalfSpan, (RayTopOffset + MaxProbeDepthMeters) * 0.5f, tileHalfSpan);
		int mask = PhysicsLayers.StaticsMask;
		int seabedCount = 0;
		for (int tz = 0; tz < n; tz += tileStep)
		{
			int tzEnd = Mathf.Min(tz + tileStep, n);
			for (int tx = 0; tx < n; tx += tileStep)
			{
				int txEnd = Mathf.Min(tx + tileStep, n);
				if (tx + shiftX >= 0 && txEnd - 1 + shiftX < n && tz + shiftZ >= 0 && tzEnd - 1 + shiftZ < n)
				{
					for (int iz = tz; iz < tzEnd; iz++)
					{
						int dstRow = iz * n, srcRow = (iz + shiftZ) * n;
						for (int ix = tx; ix < txEnd; ix++)
						{
							float d = _prevDepth[srcRow + ix + shiftX];
							_workDepth[dstRow + ix] = d;
							_workDryLand[dstRow + ix] = _prevDryLand[srcRow + ix + shiftX];
							if (d < MaxProbeDepthMeters) seabedCount++;
						}
					}
					continue;
				}
				float tcx = newOriginGX + tx * cellM + tileCenterOffset + datumOrigin.x;
				float tcz = newOriginGZ + tz * cellM + tileCenterOffset + datumOrigin.z;
				bool hasHit = Physics.CheckBox(new Vector3(tcx, checkCenterY, tcz), checkHalf, Quaternion.identity, mask, QueryTriggerInteraction.Ignore);
				for (int iz = tz; iz < tzEnd; iz++)
				{
					int dstRow = iz * n, srcZ = iz + shiftZ;
					float wz = newOriginGZ + iz * cellM + datumOrigin.z;
					for (int ix = tx; ix < txEnd; ix++)
					{
						int srcX = ix + shiftX;
						if ((uint)srcX < n && (uint)srcZ < n)
						{
							float d = _prevDepth[srcZ * n + srcX];
							_workDepth[dstRow + ix] = d;
							_workDryLand[dstRow + ix] = _prevDryLand[srcZ * n + srcX];
							if (d < MaxProbeDepthMeters) seabedCount++;
							continue;
						}
						if (!hasHit)
						{
							_workDepth[dstRow + ix] = MaxProbeDepthMeters;
							_workDryLand[dstRow + ix] = 0f;
							continue;
						}
						float wx = newOriginGX + ix * cellM + datumOrigin.x;
						if (Physics.Raycast(new Vector3(wx, rayY, wz), Vector3.down, out RaycastHit hit, rayDist, mask, QueryTriggerInteraction.Ignore))
						{
							float d = Mathf.Clamp(seaY - hit.point.y, 0f, MaxProbeDepthMeters);
							_workDepth[dstRow + ix] = d;
							_workDryLand[dstRow + ix] = hit.point.y > seaY + 0.02f ? 1f : 0f;
							if (d < MaxProbeDepthMeters) seabedCount++;
						}
						else
						{
							_workDepth[dstRow + ix] = MaxProbeDepthMeters;
							_workDryLand[dstRow + ix] = 0f;
						}
					}
				}
			}
		}
		Publish(newOriginGX, newOriginGZ, cellM, halfSpanM, seabedCount);
	}
	private static void StepTimeSlicedBuild()
	{
		const int n = GridSize, tileStep = 4;
		const float rayDist = RayTopOffset + MaxProbeDepthMeters;
		int rowStart = _sliceNextRow;
		int rowEnd = Mathf.Min(rowStart + TimeSliceRowsPerStep, n);
		float cellM = _sliceCellMeters;
		float tileHalfSpan = tileStep * cellM * 0.5f + 4f;
		float tileCenterOffset = (tileStep - 1) * cellM * 0.5f;
		float seaY = _sliceSeaY;
		Vector3 datumOrigin = _sliceDatumOrigin;
		float rayY = seaY + RayTopOffset;
		float checkCenterY = seaY + (RayTopOffset - MaxProbeDepthMeters) * 0.5f;
		Vector3 checkHalf = new Vector3(tileHalfSpan, (RayTopOffset + MaxProbeDepthMeters) * 0.5f, tileHalfSpan);
		int mask = PhysicsLayers.StaticsMask;
		for (int tz = rowStart; tz < rowEnd; tz += tileStep)
		{
			int tzEnd = Mathf.Min(tz + tileStep, rowEnd);
			float tcz = _sliceOriginGZ + tz * cellM + tileCenterOffset + datumOrigin.z;
			for (int tx = 0; tx < n; tx += tileStep)
			{
				int txEnd = Mathf.Min(tx + tileStep, n);
				float tcx = _sliceOriginGX + tx * cellM + tileCenterOffset + datumOrigin.x;
				if (!Physics.CheckBox(new Vector3(tcx, checkCenterY, tcz), checkHalf, Quaternion.identity, mask, QueryTriggerInteraction.Ignore))
				{
					for (int iz = tz; iz < tzEnd; iz++)
					{
						int row = iz * n;
						for (int ix = tx; ix < txEnd; ix++)
						{
							_workDepth[row + ix] = MaxProbeDepthMeters;
							_workDryLand[row + ix] = 0f;
						}
					}
					continue;
				}
				for (int iz = tz; iz < tzEnd; iz++)
				{
					float wz = _sliceOriginGZ + iz * cellM + datumOrigin.z;
					int row = iz * n;
					for (int ix = tx; ix < txEnd; ix++)
					{
						float wx = _sliceOriginGX + ix * cellM + datumOrigin.x;
						if (Physics.Raycast(new Vector3(wx, rayY, wz), Vector3.down, out RaycastHit hit, rayDist, mask, QueryTriggerInteraction.Ignore))
						{
							float d = Mathf.Clamp(seaY - hit.point.y, 0f, MaxProbeDepthMeters);
							_workDepth[row + ix] = d;
							_workDryLand[row + ix] = hit.point.y > seaY + 0.02f ? 1f : 0f;
							if (d < MaxProbeDepthMeters) _sliceSeabedCount++;
						}
						else
						{
							_workDepth[row + ix] = MaxProbeDepthMeters;
							_workDryLand[row + ix] = 0f;
						}
					}
				}
			}
		}
		_sliceNextRow = rowEnd;
		if (_sliceNextRow >= n)
		{
			_sliceInProgress = false;
			Publish(_sliceOriginGX, _sliceOriginGZ, cellM, _sliceHalfSpanMeters, _sliceSeabedCount);
		}
	}
	private static void Smooth3x3(float[] src, float[] dst)
	{
		for (int y = 0; y < GridSize; y++)
		{
			int r0 = (y > 0 ? y - 1 : 0) * GridSize;
			int r1 = y * GridSize;
			int r2 = (y + 1 < GridSize ? y + 1 : GridSize - 1) * GridSize;
			for (int x = 0; x < GridSize; x++)
			{
				int xm = x > 0 ? x - 1 : 0;
				int xp = x + 1 < GridSize ? x + 1 : GridSize - 1;
				dst[r1 + x] = (
					src[r0 + xm] + 2f * src[r0 + x] + src[r0 + xp]
					+ 2f * src[r1 + xm] + 4f * src[r1 + x] + 2f * src[r1 + xp]
					+ src[r2 + xm] + 2f * src[r2 + x] + src[r2 + xp]) * 0.0625f;
			}
		}
	}
	private static void Publish(float newOriginGX, float newOriginGZ, float cellM, float halfSpanM, int seabedCount)
	{
		const int total = GridSize * GridSize;
		Array.Copy(_workDepth, _prevDepth, total);
		Array.Copy(_workDryLand, _prevDryLand, total);
		_prevOriginGX = newOriginGX;
		_prevOriginGZ = newOriginGZ;
		_prevCellMeters = cellM;
		_hasPrev = true;
		for (int i = 0; i < total; i++)
		{
			float rawD = _workDepth[i];
			if (rawD <= 0.05f) _workEdgeTmp[i] = 1.0f;
			else if (rawD < ContactFoamDepthMeters) { float f = rawD * (1f / ContactFoamDepthMeters); _workEdgeTmp[i] = 1f - f * f; }
			else _workEdgeTmp[i] = 0f;
		}
		Smooth3x3(_workEdgeTmp, _workEdgeFoam);
		for (int i = 0; i < total; i++)
		{
			float v = _workEdgeFoam[i] * 1.45f;
			_workEdgeFoam[i] = v > 1f ? 1f : v;
		}
		Smooth3x3(_workDepth, _smoothDepth);
		Smooth3x3(_smoothDepth, _workDepth);
		float inv2Cell = 0.5f / Mathf.Max(cellM, 1e-3f);
		for (int y = 0; y < GridSize; y++)
		{
			int r0 = (y > 0 ? y - 1 : 0) * GridSize;
			int r1 = y * GridSize;
			int r2 = (y + 1 < GridSize ? y + 1 : GridSize - 1) * GridSize;
			for (int x = 0; x < GridSize; x++)
			{
				int xm = x > 0 ? x - 1 : 0;
				int xp = x + 1 < GridSize ? x + 1 : GridSize - 1;
				float gx = (_workDepth[r1 + xp] - _workDepth[r1 + xm]) * inv2Cell;
				float gz = (_workDepth[r2 + x] - _workDepth[r0 + x]) * inv2Cell;
				float len = Mathf.Sqrt(gx * gx + gz * gz);
				if (len > 1e-4f) { _workDirX[r1 + x] = -gx / len; _workDirZ[r1 + x] = -gz / len; }
				else { _workDirX[r1 + x] = 0f; _workDirZ[r1 + x] = 0f; }
				int idx = r1 + x;
				if (_prevDryLand[idx] < 0.5f)
				{
					_workDryLand[idx] = 0f;
					continue;
				}
				bool hasOpenNeighbor =
					_prevDryLand[r0 + xm] < 0.5f || _prevDryLand[r0 + x] < 0.5f || _prevDryLand[r0 + xp] < 0.5f
					|| _prevDryLand[r1 + xm] < 0.5f || _prevDryLand[r1 + xp] < 0.5f
					|| _prevDryLand[r2 + xm] < 0.5f || _prevDryLand[r2 + x] < 0.5f || _prevDryLand[r2 + xp] < 0.5f;
				_workDryLand[idx] = hasOpenNeighbor ? 0f : 1f;
			}
		}
		(_depthMeters, _workDepth) = (_workDepth, _depthMeters);
		(_dryLandMask, _workDryLand) = (_workDryLand, _dryLandMask);
		(_edgeFoam, _workEdgeFoam) = (_workEdgeFoam, _edgeFoam);
		(_shoreDirX, _workDirX) = (_workDirX, _shoreDirX);
		(_shoreDirZ, _workDirZ) = (_workDirZ, _shoreDirZ);
		_cellMeters = cellM;
		_invCellMeters = 1f / cellM;
		_halfSpanMeters = halfSpanM;
		_coreRadiusMeters = halfSpanM * 0.80f;
		_fadeEndMeters = halfSpanM * 0.98f;
		_originGX = newOriginGX;
		_originGZ = newOriginGZ;
		_centerGX = newOriginGX + halfSpanM;
		_centerGZ = newOriginGZ + halfSpanM;
		_hasSeabed = seabedCount > 0;
		_valid = true;
	}
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	private static void SampleGrid(float gx, float gz, out float d, out float dryLand, out float edgeFoam, out float dirX, out float dirZ)
	{
		if (!_valid || !_hasSeabed)
		{
			d = MaxProbeDepthMeters;
			dryLand = edgeFoam = dirX = dirZ = 0f;
			return;
		}
		float rdx = gx - _centerGX, rdz = gz - _centerGZ;
		float radSq = rdx * rdx + rdz * rdz;
		float fadeEnd = _fadeEndMeters;
		if (radSq >= fadeEnd * fadeEnd)
		{
			d = MaxProbeDepthMeters;
			dryLand = edgeFoam = dirX = dirZ = 0f;
			return;
		}
		float fx = (gx - _originGX) * _invCellMeters;
		float fz = (gz - _originGZ) * _invCellMeters;
		const float maxIdx = GridSize - 1.0001f;
		if (fx < 0f) fx = 0f; else if (fx > maxIdx) fx = maxIdx;
		if (fz < 0f) fz = 0f; else if (fz > maxIdx) fz = maxIdx;
		int x0 = (int)fx, z0 = (int)fz;
		int x1 = x0 + 1 < GridSize ? x0 + 1 : x0;
		int z1 = z0 + 1 < GridSize ? z0 + 1 : z0;
		float tx = fx - x0, tz = fz - z0;
		float omx = 1f - tx, omz = 1f - tz;
		float w00 = omx * omz, w10 = tx * omz, w01 = omx * tz, w11 = tx * tz;
		int r0 = z0 * GridSize, r1 = z1 * GridSize;
		int p00 = r0 + x0, p10 = r0 + x1, p01 = r1 + x0, p11 = r1 + x1;
		float[] dArr = _depthMeters, dryArr = _dryLandMask, fArr = _edgeFoam, dxArr = _shoreDirX, dzArr = _shoreDirZ;
		d = dArr[p00] * w00 + dArr[p10] * w10 + dArr[p01] * w01 + dArr[p11] * w11;
		dryLand = dryArr[p00] * w00 + dryArr[p10] * w10 + dryArr[p01] * w01 + dryArr[p11] * w11;
		edgeFoam = fArr[p00] * w00 + fArr[p10] * w10 + fArr[p01] * w01 + fArr[p11] * w11;
		dirX = dxArr[p00] * w00 + dxArr[p10] * w10 + dxArr[p01] * w01 + dxArr[p11] * w11;
		dirZ = dzArr[p00] * w00 + dzArr[p10] * w10 + dzArr[p01] * w01 + dzArr[p11] * w11;
		float coreRad = _coreRadiusMeters;
		if (radSq > coreRad * coreRad)
		{
			float t = (Mathf.Sqrt(radSq) - coreRad) / Mathf.Max(fadeEnd - coreRad, 1f);
			float tFade = t * t * (3f - 2f * t);
			d += (MaxProbeDepthMeters - d) * tFade;
			float omFade = 1f - tFade;
			dryLand *= omFade;
			edgeFoam *= omFade;
			dirX *= omFade;
			dirZ *= omFade;
		}
	}
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	internal static float SampleDepthMeters(float gx, float gz)
	{
		SampleGrid(gx, gz, out float d, out _, out _, out _, out _);
		return d;
	}
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	internal static void SampleShallow(float gx, float gz, out float waveScale, out float opacity, out float contactFoam) =>
		SampleShallow(gx, gz, out waveScale, out opacity, out contactFoam, out _, out _, out _);
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	internal static void SampleShallow(
		float gx, float gz,
		out float waveScale, out float opacity, out float contactFoam,
		out float depthM, out float shoreDirX, out float shoreDirZ)
	{
		SampleGrid(gx, gz, out depthM, out float dryLand, out float edgeFoam, out shoreDirX, out shoreDirZ);
		if (depthM >= MaxProbeDepthMeters && edgeFoam <= 0.002f && dryLand <= 0.001f)
		{
			waveScale = opacity = 1f;
			contactFoam = 0f;
			return;
		}
		if (depthM <= 30f)
		{
			waveScale = 0.20f + 0.02f * depthM;
		}
		else if (depthM < MaxProbeDepthMeters)
		{
			float t = (depthM - 30f) * (1f / (MaxProbeDepthMeters - 30f));
			waveScale = 0.80f + 0.20f * (t * t * (3f - 2f * t));
		}
		else
		{
			waveScale = 1f;
		}
		if (dryLand > 0.001f)
		{
			float currentSS = WaveField.CurrentSeaState > 0.01f ? WaveField.CurrentSeaState : 0.01f;
			float ss2Cap = 2.0f / currentSS;
			float interiorScale = waveScale * 0.50f;
			if (interiorScale > ss2Cap) interiorScale = ss2Cap;
			waveScale += (interiorScale - waveScale) * Mathf.Clamp01(dryLand);
		}
		opacity = depthM >= 1f ? 1f : 0.50f + 0.50f * depthM;
		contactFoam = edgeFoam * 0.92f * (1f - Mathf.Clamp01((dryLand - 0.5f) * 2f));
	}
}