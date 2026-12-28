using UnityEngine;
namespace NuclearOcean;
internal static class ShipWaves
{
	private const float MaxRaise = 3.6f;
	internal const float DefaultPeak = 1.10f;
	internal static void ApplyHulls(
		ShipHullState.ShipWaveStamp[] stamps, int stampCount,
		float gx, float gz, float normalStrength, float roughRelax,
		float windDirX, float windDirZ, float seaState,
		ref float dx, ref float dy, ref float dz,
		ref float slopeX, ref float slopeZ, ref float foam,
		ref float raise, ref float peak, ref float snowGain)
	{
		for (int i = 0; i < stampCount; i++)
		{
			ref ShipHullState.ShipWaveStamp st = ref stamps[i];
			float rx = gx - st.GlobalX, rz = gz - st.GlobalZ;
			float dSq = rx * rx + rz * rz;
			if (dSq > st.MaxRadiusSq) continue;
			float lz = rx * st.FwdX + rz * st.FwdZ;
			float lx = rx * st.RightX + rz * st.RightZ;
			float halfLen = st.HalfLength, beam = st.HalfBeam;
			if (st.BowCount > 1)
			{
				float bestBx = st.BowX0, bestDist = Mathf.Abs(lx - bestBx);
				float d1 = Mathf.Abs(lx - st.BowX1);
				if (d1 < bestDist) { bestDist = d1; bestBx = st.BowX1; }
				if (st.BowCount > 2 && Mathf.Abs(lx - st.BowX2) < bestDist) bestBx = st.BowX2;
				lx -= bestBx;
				beam = st.HalfBeam / (st.BowCount * 1.45f);
			}
			float absX = Mathf.Abs(lx), absZ = Mathf.Abs(lz);
			float signX = lx >= 0f ? 1f : -1f;
			float distFade = Mathf.Clamp01(1f - Mathf.Sqrt(dSq / st.MaxRadiusSq));
			float hmRaise = 0f;
			float zNorm = Mathf.Clamp(lz / Mathf.Max(halfLen, 1f), -1f, 1f);
			float localImm = zNorm >= 0f
				? Mathf.Lerp(st.MidImmersion, st.BowImmersion, zNorm)
				: Mathf.Lerp(st.MidImmersion, st.SternImmersion, -zNorm);
			float localImm01 = Mathf.Clamp01(localImm);
			float bowImm = Mathf.Clamp(st.BowImmersion, 0f, 1.55f);
			float midImm = Mathf.Clamp01(st.MidImmersion);
			float sternImm = Mathf.Clamp01(st.SternImmersion);
			if (localImm > 0.02f && absX < beam * 1.9f && lz > -halfLen * 1.45f && lz < halfLen * 1.35f)
			{
				bool bluff = beam >= 14f || beam / Mathf.Max(halfLen, 1f) >= 0.17f;
				float u = lx / (beam * 3.8f) + 0.5f, v = lz / (halfLen * 2.8f) + 0.52f;
				float texMask = bluff ? NuclearOceanAssetLoader.SampleTankerMask(u, v) : NuclearOceanAssetLoader.SampleBowWaveMask(u, v);
				float envX = Mathf.Clamp01(1f - absX / (beam * 1.45f));
				float envZ = Mathf.Clamp01(1f - absZ / (halfLen * 1.15f));
				float part = Mathf.Clamp01(Mathf.Max(texMask * 0.85f, envX * envX * envZ)) * localImm01;
				float dyDamp = 1f - part * (0.38f + 0.20f * st.SpeedNorm) * (1f - 0.58f * roughRelax);
				float chopDamp = 1f - part * 0.24f * (1f - 0.52f * roughRelax);
				dx *= chopDamp;
				dz *= chopDamp;
				dy = st.MeanWaveY + (dy - st.MeanWaveY) * dyDamp;
				slopeX *= dyDamp;
				slopeZ *= dyDamp;
				if (st.SpeedNorm > 0.06f && bowImm > 0.05f)
				{
					float hm = bluff ? NuclearOceanAssetLoader.SampleTankerHm(u, v)
						: halfLen < 36f ? NuclearOceanAssetLoader.SampleSubHm(u, v)
						: NuclearOceanAssetLoader.SampleBowWaveHm(u, v);
					if (hm > 0.01f)
					{
						hmRaise = hm * st.BowCrestAmp * 0.45f * bowImm * distFade;
						dy += hmRaise;
					}
				}
			}
			float h = 0f, dHx = 0f, dHz = 0f, hullFoam = 0f;
			if (st.BowCrestAmp > 0.01f && lz < halfLen + beam * 0.45f && lz > -halfLen * 1.80f)
			{
				float behindBow = halfLen - lz;
				if (bowImm > 0.05f && behindBow > -beam * 0.22f && behindBow < beam * 0.95f && absX < beam * 1.15f)
				{
					float wx = Mathf.Max(beam * 0.65f, 2.5f), wz = Mathf.Max(beam * 0.55f, 2.5f);
					float bx = absX / wx, bz = (behindBow - beam * 0.22f) / wz;
					float arg = bx * bx + bz * bz;
					if (arg < 4f)
					{
						float mound = Mathf.Exp(-arg);
						float amp = st.BowCrestAmp * 0.65f * st.SpeedNorm * bowImm * distFade;
						h += amp * mound;
						dHx += amp * (-2f * bx / wx) * mound * signX;
						dHz += amp * (2f * bz / wz) * mound;
					}
				}
				if (localImm > 0.05f && lz < halfLen && lz > -halfLen * 1.75f && absX < beam * 2.4f)
				{
					float fwdT = Mathf.Clamp01((halfLen - lz) / Mathf.Max(halfLen * 0.45f, 8f));
					float converge = 1f - Mathf.Clamp01((-halfLen * 0.78f - lz) / Mathf.Max(halfLen * 0.72f, 12f));
					float bandW = Mathf.Clamp(beam * 0.48f + (1f - converge) * beam * 0.55f, 3.0f, 14f);
					float u = (absX - beam * 0.92f * fwdT * converge) / bandW;
					if (u > -2.2f && u < 2.2f)
					{
						float tailFade = Mathf.Clamp01((lz + halfLen * 1.75f) / Mathf.Max(halfLen * 0.55f, 10f));
						float crest = Mathf.Exp(-u * u * 1.25f) * fwdT * tailFade;
						float amp = st.BowCrestAmp * 0.44f * st.SpeedNorm * localImm01 * distFade;
						h += amp * crest;
						dHx += amp * (-2.50f * u / bandW) * crest * signX;
					}
				}
			}
			if (st.TroughDepth > 0.01f && lz > -halfLen * 1.65f && lz < halfLen * 0.70f)
			{
				if (midImm > 0.05f)
				{
					float w = Mathf.Max(beam * 0.75f, 5.5f);
					float fx = (absX - beam * 1.15f) / w, fz = lz / (halfLen * 0.70f);
					float arg = fx * fx + fz * fz * 0.75f;
					if (arg < 4.5f)
					{
						float e = Mathf.Exp(-arg);
						float amp = st.TroughDepth * midImm * distFade;
						h -= amp * e;
						dHx += amp * e * (2f * fx / w) * signX;
					}
				}
				if (sternImm > 0.05f && lz < -halfLen * 0.75f && absX < beam * 1.35f)
				{
					float sx = absX / Mathf.Max(beam * 0.75f, 3.5f);
					float sz = (lz + halfLen * 1.15f) / Mathf.Max(halfLen * 0.45f, 12f);
					float arg = sx * sx + sz * sz;
					if (arg < 4f) h -= st.TroughDepth * 0.70f * sternImm * Mathf.Exp(-arg) * distFade;
				}
			}
			if (localImm > 0.08f && lz > -halfLen * 1.05f && lz < halfLen * 1.05f && absX < beam * 3.6f)
			{
				float bandW = Mathf.Max(beam * 0.65f, 4.5f);
				float u = (absX - beam * 0.98f) / bandW;
				if (u > -1.2f && u < 2.8f)
				{
					float zq = absZ / (halfLen * 1.05f);
					zq *= zq;
					float sideEnv = Mathf.Exp(-u * u * 1.15f) * Mathf.Clamp01(1f - zq * zq) * localImm01 * distFade;
					float rough = Mathf.Clamp01((seaState - 1.5f) / 5.0f);
					if (rough > 0.02f)
					{
						float windOnSide = -(windDirX * st.RightX + windDirZ * st.RightZ) * signX;
						if (windOnSide > 0.05f)
						{
							float incident = Mathf.Clamp((dy - st.MeanWaveY + 0.6f) * 0.55f, 0f, 2.2f);
							float amp = incident * windOnSide * rough * 0.68f * sideEnv;
							h += amp;
							dHx += amp * (-2.30f * u / bandW) * signX;
							if (amp > 0.12f) hullFoam = Mathf.Clamp01((amp - 0.10f) * 1.25f);
						}
						else if (windOnSide < -0.05f && absX > beam * 0.85f)
						{
							float keep = 1f + windOnSide * sideEnv * rough * 0.42f;
							dy = st.MeanWaveY + (dy - st.MeanWaveY) * keep;
							slopeX *= keep;
							slopeZ *= keep;
						}
					}
					float sideDownVel = -st.HeaveVel - st.HullRollRate * lx;
					if (Mathf.Abs(sideDownVel) > 0.25f)
					{
						float disp = Mathf.Clamp(sideDownVel * 0.16f, -0.85f, 1.15f) * sideEnv;
						h += disp;
						dHx += disp * (-2.30f * u / bandW) * signX;
						if (disp > 0.18f) hullFoam = Mathf.Max(hullFoam, Mathf.Clamp01((disp - 0.15f) * 1.1f));
					}
				}
			}
			if (st.BowPlungeAmp > 0.01f && bowImm > 0.10f)
			{
				float bDz = lz - halfLen * 0.82f;
				float dBow = Mathf.Sqrt(lx * lx + bDz * bDz);
				float ringW = 9f + beam * 0.5f;
				float u = (dBow - (beam * 1.35f + 10f)) / ringW;
				if (u > -2.5f && u < 2.5f)
				{
					float e = Mathf.Exp(-u * u);
					float amp = st.BowPlungeAmp * Mathf.Clamp01(bowImm) * distFade;
					h += amp * e;
					float ringFoam = e * Mathf.Clamp01(amp * 0.85f);
					if (ringFoam > foam) foam = ringFoam;
					if (dBow > 0.5f)
					{
						float dHdR = amp * (-2f * u / ringW) * e;
						dHx += dHdR * (lx / dBow);
						dHz += dHdR * (bDz / dBow);
					}
				}
			}
			float snow = st.SpeedNorm * 1.35f;
			if (h != 0f || dHx != 0f || dHz != 0f)
			{
				h = Mathf.Clamp(h, -2.4f, 3.2f);
				dy += h;
				float sx = Mathf.Clamp(dHx, -1.25f, 1.25f) * normalStrength;
				float sz = Mathf.Clamp(dHz, -1.25f, 1.25f) * normalStrength;
				slopeX += sx * st.RightX + sz * st.FwdX;
				slopeZ += sx * st.RightZ + sz * st.FwdZ;
				if (h > 0f) hmRaise += h;
				snow += st.BowPlungeAmp * 0.65f + hullFoam;
			}
			if (hmRaise > 0.05f)
				Raise(hmRaise, st.BowCrestAmp * 1.18f, Mathf.Clamp01(snow), ref raise, ref peak, ref snowGain);
		}
	}
	internal static void ApplyKelvinTracks(
		float gx, float gz, float simTime, float normalStrength,
		ref float dy, ref float slopeX, ref float slopeZ,
		ref float raise, ref float peak, ref float snowGain)
	{
		int trackCount = ShipHullState.VisibleTrackCount;
		ShipHullState.VisibleWakeTrack[] tracks = ShipHullState.VisibleTracks;
		for (int t = 0; t < trackCount; t++)
		{
			ref ShipHullState.VisibleWakeTrack tr = ref tracks[t];
			if (tr.Count < 2 || gx < tr.MinGX || gx > tr.MaxGX || gz < tr.MinGZ || gz > tr.MaxGZ) continue;
			ShipHullState.TrackPoint[] pts = tr.Points;
			int last = tr.Count - 1, seg = -1;
			float bestSq = float.MaxValue, segT = 0f, perpX = 0f, perpZ = 0f;
			float ax = pts[0].GlobalX, az = pts[0].GlobalZ;
			for (int i = 0; i < last; i++)
			{
				float bx = pts[i + 1].GlobalX, bz = pts[i + 1].GlobalZ;
				float abx = bx - ax, abz = bz - az, lenSq = abx * abx + abz * abz;
				if (lenSq >= 1e-4f)
				{
					float s = ((gx - ax) * abx + (gz - az) * abz) / lenSq;
					if (s < 0f) s = 0f; else if (s > 1f) s = 1f;
					float px = gx - (ax + abx * s), pz = gz - (az + abz * s);
					float dSq = px * px + pz * pz;
					if (dSq < bestSq)
					{
						bestSq = dSq;
						seg = i;
						segT = s;
						perpX = px;
						perpZ = pz;
					}
				}
				ax = bx;
				az = bz;
			}
			if (seg < 0) continue;
			if (seg == 0 && segT <= 0.0001f
				&& perpX * (pts[0].GlobalX - pts[1].GlobalX) + perpZ * (pts[0].GlobalZ - pts[1].GlobalZ) > 0.5f) continue;
			if (seg == last - 1 && segT >= 0.999f) continue;
			ref ShipHullState.TrackPoint a = ref pts[seg];
			ref ShipHullState.TrackPoint b = ref pts[seg + 1];
			float age = simTime - (a.Time + (b.Time - a.Time) * segT);
			if (age < 0f || age >= tr.Duration) continue;
			float bowAmp = a.BowAmp + (b.BowAmp - a.BowAmp) * segT;
			if (bowAmp <= 0.01f) continue;
			float armOffset = (a.SpreadSpeed + (b.SpreadSpeed - a.SpreadSpeed) * segT) * age;
			float armWidth = Mathf.Clamp(tr.HalfBeam * 0.34f + age * 0.62f, 3.0f, 18f);
			float perp = Mathf.Sqrt(bestSq);
			float u = (perp - armOffset) / armWidth;
			if (u < -2.4f || u > 3.2f) continue;
			float speedNorm = a.SpeedNorm + (b.SpeedNorm - a.SpeedNorm) * segT;
			float fade = Mathf.Clamp01(age / 0.25f);
			fade = fade * fade * (3f - 2f * fade) * Mathf.Pow(1f - age / tr.Duration, 1.25f);
			float amp = bowAmp * fade;
			float uTrough = u - 1.35f, uOuter = u - 2.40f;
			float crest = Mathf.Exp(-u * u * 1.15f);
			float trough = -0.38f * Mathf.Exp(-uTrough * uTrough * 1.30f) * speedNorm;
			float outer = 0.24f * Mathf.Exp(-uOuter * uOuter * 1.40f) * speedNorm;
			dy += Mathf.Clamp(amp * (crest + trough + outer), -1.8f, 2.8f);
			if (perp > 0.25f)
			{
				float dHdU = amp * (-2.30f * u * crest - 2.60f * uTrough * trough - 2.80f * uOuter * outer) / armWidth;
				float slope = Mathf.Clamp(dHdU, -1.15f, 1.15f) * normalStrength / perp;
				slopeX += slope * perpX;
				slopeZ += slope * perpZ;
			}
			float crestRaise = amp * crest;
			if (crestRaise > 0.04f) Raise(crestRaise, bowAmp * 1.15f, speedNorm * fade, ref raise, ref peak, ref snowGain);
		}
	}
	private static void Raise(float amount, float crestPeak, float gain, ref float raise, ref float peak, ref float snowGain)
	{
		raise = Mathf.Min(raise + amount, MaxRaise);
		if (crestPeak > peak) peak = crestPeak;
		if (gain > snowGain) snowGain = gain;
	}
}