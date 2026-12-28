using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using UnityEngine;
namespace NuclearOcean;
internal static class NuclearOceanAssetLoader
{
	private struct SkyOceanLightingBand
	{
		public float MinSunAngle, MaxSunAngle, ReflectionIntensity;
		public Color ReflectionTint, FoamColor;
	}
	internal static Texture2D WaterBubbles { get; private set; }
	internal static Texture2D WaterFoam { get; private set; }
	internal static Texture2D CetoHullwakeSmooth { get; private set; }
	internal static Texture2D CetoPropwashMask { get; private set; }
	internal static Texture2D WakeLacyModulator { get; private set; }
	internal static Texture2D SeamlessWaterFoamTile { get; private set; }
	internal static Texture2D HeliHover { get; private set; }
	internal static Texture2D BlastAlphaCeto { get; private set; }
	internal static Texture2D WaterCircleCeto { get; private set; }
	internal static Texture2D SplashCeto { get; private set; }
	internal static Texture2D SplashWipe { get; private set; }
	internal static Texture2D WipeAlphaCeto { get; private set; }
	internal static Texture2D WaterSpike1 { get; private set; }
	internal static Texture2D WaterSpike2 { get; private set; }
	internal static Texture2D WaterSpike1Old { get; private set; }
	internal static Texture2D WaterSpike2Old { get; private set; }
	internal static Texture2D HdSplash1_9x9 { get; private set; }
	internal static Texture2D ImpactWaterCloud { get; private set; }
	internal static Texture2D ImpactWaterSplash { get; private set; }
	internal static Texture2D ImpactJetWater { get; private set; }
	internal static Texture2D DeepOceanAlbedo { get; private set; }
	private static float[] _propwashAlpha, _hullwakeAlpha;
	private static int _propwashW, _propwashH, _hullwakeW, _hullwakeH;
	private static float[] _bowWaveMask, _bowWaveHm, _tankerMask, _tankerHm, _subHm;
	private static int _bowWaveMaskW, _bowWaveMaskH, _bowWaveHmW, _bowWaveHmH;
	private static int _tankerMaskW, _tankerMaskH, _tankerHmW, _tankerHmH, _subHmW, _subHmH;
	private static readonly List<Texture2D> AllTextures = new List<Texture2D>(24);
	private static SkyOceanLightingBand[] _bands = Array.Empty<SkyOceanLightingBand>();
	private static bool _initialized;
	internal static int LoadedTextureCount => AllTextures.Count;
	internal static int LightingBandCount => _bands.Length;
	internal static void Initialize()
	{
		if (_initialized) return;
		_initialized = true;
		Assembly asm = Assembly.GetExecutingAssembly();
		string[] names = asm.GetManifestResourceNames();
		WaterBubbles = LoadTexture(asm, names, "WaterBubbles.sptex", TextureWrapMode.Repeat, linear: false, decodeCpuMip: true, 512, out float[] wbMap, out int wbW, out int wbH);
		WaterFoam = LoadTexture(asm, names, "WaterFoam.sptex", TextureWrapMode.Repeat, linear: false, decodeCpuMip: true, 512, out float[] wfMap, out int wfW, out int wfH);
		LoadCpuMapOnly(asm, names, "bowwave_hm.sptex", 64, out _bowWaveHm, out _bowWaveHmW, out _bowWaveHmH);
		LoadCpuMapOnly(asm, names, "bowwave_mask.sptex", 64, out _bowWaveMask, out _bowWaveMaskW, out _bowWaveMaskH);
		LoadCpuMapOnly(asm, names, "bowwave_tanker_hm.sptex", 64, out _tankerHm, out _tankerHmW, out _tankerHmH);
		LoadCpuMapOnly(asm, names, "bowwave_tanker_mask.sptex", 64, out _tankerMask, out _tankerMaskW, out _tankerMaskH);
		LoadCpuMapOnly(asm, names, "bowwave_nuclearsub_hm.sptex", 64, out _subHm, out _subHmW, out _subHmH);
		LoadCpuMapOnly(asm, names, "Ceto_Propwash.sptex", 64, out _propwashAlpha, out _propwashW, out _propwashH);
		LoadCpuMapOnly(asm, names, "Ceto_Hullwake.sptex", 64, out _hullwakeAlpha, out _hullwakeW, out _hullwakeH);
		HeliHover = LoadTexture(asm, names, "helihover.sptex", TextureWrapMode.Clamp, linear: false);
		BlastAlphaCeto = LoadTexture(asm, names, "blast_alpha_CETO.sptex", TextureWrapMode.Clamp, linear: false);
		WaterCircleCeto = LoadTexture(asm, names, "WaterCircle_CETO.sptex", TextureWrapMode.Clamp, linear: false);
		SplashCeto = LoadTexture(asm, names, "splash_CETO.sptex", TextureWrapMode.Clamp, linear: false);
		SplashWipe = LoadTexture(asm, names, "splash_wipe.sptex", TextureWrapMode.Clamp, linear: false);
		WipeAlphaCeto = LoadTexture(asm, names, "wipe_alpha_CETO.sptex", TextureWrapMode.Clamp, linear: false);
		WaterSpike1 = LoadTexture(asm, names, "Water_Spike_1.sptex", TextureWrapMode.Clamp, linear: false);
		WaterSpike2 = LoadTexture(asm, names, "Water_Spike_2.sptex", TextureWrapMode.Clamp, linear: false);
		WaterSpike1Old = LoadTexture(asm, names, "Water_Spike_1_old.sptex", TextureWrapMode.Clamp, linear: false);
		WaterSpike2Old = LoadTexture(asm, names, "Water_Spike_2_old.sptex", TextureWrapMode.Clamp, linear: false);
		HdSplash1_9x9 = LoadTexture(asm, names, "HD_Splash1_9x9.sptex", TextureWrapMode.Clamp, linear: false);
		ImpactWaterCloud = LoadTexture(asm, names, "ImpactWaterCloud.sptex", TextureWrapMode.Clamp, linear: false);
		ImpactWaterSplash = LoadTexture(asm, names, "ImpactWaterSplash.sptex", TextureWrapMode.Clamp, linear: false);
		ImpactJetWater = LoadTexture(asm, names, "ImpactJetWater.sptex", TextureWrapMode.Clamp, linear: false);
		DeepOceanAlbedo = CreateDeepOceanAlbedo();
		BuildHighResWakeTextures(wbMap, wbW, wbH, wfMap, wfW, wfH);
		LoadEnvironmentLighting(asm, names);
	}
	internal static void SampleOceanLighting(float sunElevationDeg, out Color reflTint, out float reflIntensity, out Color foamColor)
	{
		reflTint = Color.white;
		reflIntensity = 0.75f;
		foamColor = Color.white;
		int count = _bands.Length;
		if (count == 0) return;
		for (int i = 0; i < count; i++)
		{
			ref readonly SkyOceanLightingBand b = ref _bands[i];
			if (sunElevationDeg > b.MaxSunAngle && i < count - 1) continue;
			if (i > 0)
			{
				ref readonly SkyOceanLightingBand prev = ref _bands[i - 1];
				float t = Mathf.Clamp01((sunElevationDeg - b.MinSunAngle) / Mathf.Max(1f, b.MaxSunAngle - b.MinSunAngle));
				reflTint = Color.LerpUnclamped(prev.ReflectionTint, b.ReflectionTint, t);
				reflIntensity = Mathf.LerpUnclamped(prev.ReflectionIntensity, b.ReflectionIntensity, t);
				foamColor = Color.LerpUnclamped(prev.FoamColor, b.FoamColor, t);
			}
			else
			{
				reflTint = b.ReflectionTint;
				reflIntensity = b.ReflectionIntensity;
				foamColor = b.FoamColor;
			}
			return;
		}
	}
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	internal static float SampleBowWaveMask(float u, float v) => SampleCpuMap(_bowWaveMask, _bowWaveMaskW, _bowWaveMaskH, u, v);
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	internal static float SampleBowWaveHm(float u, float v) => SampleCpuMap(_bowWaveHm, _bowWaveHmW, _bowWaveHmH, u, v);
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	internal static float SampleTankerMask(float u, float v) => SampleCpuMap(_tankerMask, _tankerMaskW, _tankerMaskH, u, v);
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	internal static float SampleTankerHm(float u, float v) => SampleCpuMap(_tankerHm, _tankerHmW, _tankerHmH, u, v);
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	internal static float SampleSubHm(float u, float v) => SampleCpuMap(_subHm, _subHmW, _subHmH, u, v);
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	private static float SampleCpuMap(float[] map, int w, int h, float u, float v)
	{
		if (map == null || w <= 0 || h <= 0 || u <= 0f || u >= 1f || v <= 0f || v >= 1f) return 0f;
		float fx = u * (w - 1), fy = v * (h - 1);
		int x0 = (int)fx, y0 = (int)fy;
		int x1 = x0 + 1 < w ? x0 + 1 : x0;
		int y1 = y0 + 1 < h ? y0 + 1 : y0;
		float tx = fx - x0, ty = fy - y0;
		float omx = 1f - tx, omy = 1f - ty;
		int r0 = y0 * w, r1 = y1 * w;
		return map[r0 + x0] * (omx * omy)
			+ map[r0 + x1] * (tx * omy)
			+ map[r1 + x0] * (omx * ty)
			+ map[r1 + x1] * (tx * ty);
	}
	private static void LoadCpuMapOnly(Assembly asm, string[] resourceNames, string suffix, int maxCpuMipDim, out float[] decoded, out int w, out int h)
	{
		decoded = null;
		w = h = 0;
		if (!TryReadSptx(asm, resourceNames, suffix, out int width, out int height, out TextureFormat fmt, out int mipCount, out byte[] raw))
			return;
		DecodeCpuMip(raw, width, height, fmt, mipCount, maxCpuMipDim, out decoded, out w, out h);
	}
	private static Texture2D LoadTexture(Assembly asm, string[] resourceNames, string suffix, TextureWrapMode wrap, bool linear) =>
		LoadTexture(asm, resourceNames, suffix, wrap, linear, decodeCpuMip: false, 64, out _, out _, out _);
	private static Texture2D LoadTexture(
		Assembly asm, string[] resourceNames, string suffix, TextureWrapMode wrap, bool linear,
		bool decodeCpuMip, int maxCpuMipDim,
		out float[] decodedCpuAlpha, out int decodedW, out int decodedH)
	{
		decodedCpuAlpha = null;
		decodedW = decodedH = 0;
		if (!TryReadSptx(asm, resourceNames, suffix, out int width, out int height, out TextureFormat fmt, out int mipCount, out byte[] raw))
			return null;
		if (decodeCpuMip)
			DecodeCpuMip(raw, width, height, fmt, mipCount, maxCpuMipDim, out decodedCpuAlpha, out decodedW, out decodedH);
		try
		{
			Texture2D tex = new Texture2D(width, height, fmt, mipCount > 1, linear)
			{
				name = "SP_" + Path.GetFileNameWithoutExtension(suffix),
				wrapMode = wrap,
				filterMode = FilterMode.Trilinear,
				anisoLevel = wrap == TextureWrapMode.Repeat ? 8 : 4,
				hideFlags = HideFlags.HideAndDontSave
			};
			tex.LoadRawTextureData(raw);
			tex.Apply(updateMipmaps: false, makeNoLongerReadable: true);
			AllTextures.Add(tex);
			return tex;
		}
		catch (Exception ex)
		{
			NuclearOceanPlugin.Log?.LogError($"[NuclearOceanAssetLoader] Failed loading {suffix}: {ex.Message}");
			return null;
		}
	}
	private static bool TryReadSptx(Assembly asm, string[] resourceNames, string suffix,
		out int width, out int height, out TextureFormat fmt, out int mipCount, out byte[] raw)
	{
		width = height = mipCount = 0;
		fmt = TextureFormat.RGBA32;
		raw = null;
		string match = null;
		for (int i = 0; i < resourceNames.Length; i++)
			if (resourceNames[i].EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) { match = resourceNames[i]; break; }
		if (match == null) return false;
		try
		{
			using Stream stream = asm.GetManifestResourceStream(match);
			if (stream == null) return false;
			using BinaryReader br = new BinaryReader(stream);
			byte[] magic = br.ReadBytes(4);
			if (magic.Length < 4 || magic[0] != (byte)'S' || magic[1] != (byte)'P' || magic[2] != (byte)'T' || magic[3] != (byte)'X')
				return false;
			width = br.ReadInt32();
			height = br.ReadInt32();
			fmt = (TextureFormat)br.ReadInt32();
			mipCount = br.ReadInt32();
			int dataLen = br.ReadInt32();
			raw = br.ReadBytes(dataLen);
			return true;
		}
		catch (Exception ex)
		{
			NuclearOceanPlugin.Log?.LogError($"[NuclearOceanAssetLoader] Failed reading {suffix}: {ex.Message}");
			return false;
		}
	}
	private static void DecodeCpuMip(byte[] raw, int width, int height, TextureFormat fmt, int mipCount, int maxCpuMipDim,
		out float[] decoded, out int decodedW, out int decodedH)
	{
		decoded = null;
		decodedW = decodedH = 0;
		if (fmt == TextureFormat.DXT5)
		{
			int mw = width, mh = height, byteOff = 0, mipIdx = 0;
			while ((mw > maxCpuMipDim || mh > maxCpuMipDim) && mipIdx + 1 < mipCount)
			{
				byteOff += Mathf.Max(1, mw / 4) * Mathf.Max(1, mh / 4) * 16;
				mw = Mathf.Max(4, mw / 2);
				mh = Mathf.Max(4, mh / 2);
				mipIdx++;
			}
			if (mw <= maxCpuMipDim * 2 && mh <= maxCpuMipDim * 2)
			{
				decoded = DecodeDxt5AlphaAndLum(raw, byteOff, mw, mh);
				decodedW = mw;
				decodedH = mh;
			}
		}
		else if (fmt == TextureFormat.RGBA32 && raw.Length >= width * height * 4)
		{
			const int dstSize = 64;
			float[] map = new float[dstSize * dstSize];
			int stepX = Mathf.Max(1, width / dstSize), stepY = Mathf.Max(1, height / dstSize);
			for (int y = 0; y < dstSize; y++)
			{
				int sy = Mathf.Min(y * stepY, height - 1);
				for (int x = 0; x < dstSize; x++)
				{
					int off = (sy * width + Mathf.Min(x * stepX, width - 1)) * 4;
					float lum = (raw[off] + raw[off + 1] + raw[off + 2]) * (1f / (3f * 255f));
					float a = raw[off + 3] * (1f / 255f);
					map[y * dstSize + x] = Mathf.Clamp01(Mathf.Max(a, lum * a));
				}
			}
			decoded = map;
			decodedW = decodedH = dstSize;
		}
	}
	private static float[] DecodeDxt5AlphaAndLum(byte[] raw, int startOffset, int width, int height)
	{
		int bxCount = width >> 2, byCount = height >> 2;
		if (startOffset + bxCount * byCount * 16 > raw.Length) return null;
		float[] result = new float[width * height];
		Span<byte> aTable = stackalloc byte[8];
		Span<float> lTable = stackalloc float[4];
		for (int by = 0; by < byCount; by++)
		{
			for (int bx = 0; bx < bxCount; bx++)
			{
				int off = startOffset + (by * bxCount + bx) * 16;
				byte a0 = raw[off], a1 = raw[off + 1];
				aTable[0] = a0;
				aTable[1] = a1;
				if (a0 > a1)
				{
					aTable[2] = (byte)((6 * a0 + 1 * a1) / 7);
					aTable[3] = (byte)((5 * a0 + 2 * a1) / 7);
					aTable[4] = (byte)((4 * a0 + 3 * a1) / 7);
					aTable[5] = (byte)((3 * a0 + 4 * a1) / 7);
					aTable[6] = (byte)((2 * a0 + 5 * a1) / 7);
					aTable[7] = (byte)((1 * a0 + 6 * a1) / 7);
				}
				else
				{
					aTable[2] = (byte)((4 * a0 + 1 * a1) / 5);
					aTable[3] = (byte)((3 * a0 + 2 * a1) / 5);
					aTable[4] = (byte)((2 * a0 + 3 * a1) / 5);
					aTable[5] = (byte)((1 * a0 + 4 * a1) / 5);
					aTable[6] = 0;
					aTable[7] = 255;
				}
				ulong aBits = 0;
				for (int k = 0; k < 6; k++) aBits |= (ulong)raw[off + 2 + k] << (8 * k);
				ushort c0 = (ushort)(raw[off + 8] | (raw[off + 9] << 8));
				ushort c1 = (ushort)(raw[off + 10] | (raw[off + 11] << 8));
				float l0 = (((c0 >> 11) & 31) * 8.225f + ((c0 >> 5) & 63) * 4.047f + (c0 & 31) * 8.225f) * (1f / (3f * 255f));
				float l1 = (((c1 >> 11) & 31) * 8.225f + ((c1 >> 5) & 63) * 4.047f + (c1 & 31) * 8.225f) * (1f / (3f * 255f));
				lTable[0] = l0;
				lTable[1] = l1;
				lTable[2] = (2f * l0 + l1) * (1f / 3f);
				lTable[3] = (l0 + 2f * l1) * (1f / 3f);
				uint cBits = (uint)(raw[off + 12] | (raw[off + 13] << 8) | (raw[off + 14] << 16) | (raw[off + 15] << 24));
				for (int py = 0; py < 4; py++)
				{
					int row = (by * 4 + py) * width;
					for (int px = 0; px < 4; px++)
					{
						int pIdx = py * 4 + px;
						float alpha = aTable[(int)((aBits >> (3 * pIdx)) & 7UL)] * (1f / 255f);
						float lum = lTable[(int)((cBits >> (2 * pIdx)) & 3U)];
						result[row + bx * 4 + px] = Mathf.Clamp01(Mathf.Max(alpha, lum * alpha * 1.15f));
					}
				}
			}
		}
		return result;
	}
	private static void BuildHighResWakeTextures(float[] wbMap, int wbW, int wbH, float[] wfMap, int wfW, int wfH)
	{
		const int modSize = 512;
		const float invMod = 1f / modSize;
		Color32[] modPixels = new Color32[modSize * modSize];
		for (int y = 0; y < modSize; y++)
		{
			float v = y * invMod;
			for (int x = 0; x < modSize; x++)
			{
				float u = x * invMod;
				float wb = SampleTileRepeat(wbMap, wbW, wbH, u * 2f, v * 2f);
				float wf = SampleTileRepeat(wfMap, wfW, wfH, u, v);
				float rawTex = (wb + wf) * 0.5f;
				float wbCell = Mathf.Clamp01((wb - 0.24f) * (1f / 0.72f));
				float wfCell = Mathf.Clamp01((wf - 0.36f) * (1f / 0.62f));
				float f = Mathf.Clamp01(rawTex * 0.55f + (wbCell * 0.65f + wfCell * 0.35f) * 0.45f);
				float inv = 1f - f;
				modPixels[y * modSize + x] = new Color32(
					(byte)Mathf.Clamp(Mathf.RoundToInt(Mathf.Exp(-inv * 0.45f) * f * 255f), 0, 255),
					(byte)Mathf.Clamp(Mathf.RoundToInt(Mathf.Exp(-inv * 0.029f) * f * 255f), 0, 255),
					(byte)Mathf.Clamp(Mathf.RoundToInt(Mathf.Exp(-inv * 0.018f) * f * 255f), 0, 255),
					(byte)Mathf.Clamp(Mathf.RoundToInt(f * 255f), 0, 255));
			}
		}
		WakeLacyModulator = new Texture2D(modSize, modSize, TextureFormat.RGBA32, mipChain: true, linear: false)
		{
			name = "SP_WakeLacyModulator",
			wrapMode = TextureWrapMode.Repeat,
			filterMode = FilterMode.Trilinear,
			anisoLevel = 8,
			hideFlags = HideFlags.HideAndDontSave
		};
		WakeLacyModulator.SetPixels32(modPixels);
		WakeLacyModulator.Apply(updateMipmaps: true, makeNoLongerReadable: true);
		AllTextures.Add(WakeLacyModulator);
		const int foamTileSize = 1024;
		const float invTileSz = 1f / foamTileSize;
		Color32[] foamTilePixels = new Color32[foamTileSize * foamTileSize];
		for (int y = 0; y < foamTileSize; y++)
		{
			float v = y * invTileSz;
			for (int x = 0; x < foamTileSize; x++)
			{
				float u = x * invTileSz;
				float cUltra = Mathf.Clamp01((SampleTileRepeat(wbMap, wbW, wbH, u * 8f, v * 8f) - 0.24f) * (1f / 0.70f));
				float cMed = Mathf.Clamp01((SampleTileRepeat(wbMap, wbW, wbH, u * 3f + 0.37f, v * 3f + 0.61f) - 0.26f) * (1f / 0.68f));
				float cBroad = Mathf.Clamp01((SampleTileRepeat(wfMap, wfW, wfH, u, v) - 0.28f) * (1f / 0.66f));
				float grain = Mathf.Clamp01(cUltra * 0.45f + cMed * 0.33f + cBroad * 0.22f);
				float tileAlpha = Mathf.Lerp(0.10f, 1.00f, grain * grain * (3f - 2f * grain));
				foamTilePixels[y * foamTileSize + x] = new Color32(255, 255, 255, (byte)Mathf.Clamp(Mathf.RoundToInt(tileAlpha * 255f), 0, 255));
			}
		}
		SeamlessWaterFoamTile = new Texture2D(foamTileSize, foamTileSize, TextureFormat.RGBA32, mipChain: true, linear: false)
		{
			name = "SP_SeamlessWaterFoamTile",
			wrapMode = TextureWrapMode.Repeat,
			filterMode = FilterMode.Trilinear,
			anisoLevel = 16,
			mipMapBias = -0.85f,
			hideFlags = HideFlags.HideAndDontSave
		};
		SeamlessWaterFoamTile.SetPixels32(foamTilePixels);
		SeamlessWaterFoamTile.Apply(updateMipmaps: true, makeNoLongerReadable: true);
		AllTextures.Add(SeamlessWaterFoamTile);
		if (_hullwakeAlpha != null && _hullwakeW > 0 && _hullwakeH > 0)
		{
			const int hwSize = 64;
			const float invHw = 1f / (hwSize - 1);
			Color32[] hwPixels = new Color32[hwSize * hwSize];
			for (int y = 0; y < hwSize; y++)
			{
				float v = y * invHw;
				float edgeV = Mathf.Clamp01(Mathf.Min(v, 1f - v) * 8f);
				for (int x = 0; x < hwSize; x++)
				{
					float u = x * invHw;
					float edgeU = Mathf.Clamp01(Mathf.Min(u, 1f - u) * 10f);
					float m = (SampleCpuMap(_hullwakeAlpha, _hullwakeW, _hullwakeH, u, v) * 0.40f
						+ SampleCpuMap(_hullwakeAlpha, _hullwakeW, _hullwakeH, u, Mathf.Clamp01(v - 0.08f)) * 0.22f
						+ SampleCpuMap(_hullwakeAlpha, _hullwakeW, _hullwakeH, u, Mathf.Clamp01(v + 0.08f)) * 0.22f
						+ SampleCpuMap(_hullwakeAlpha, _hullwakeW, _hullwakeH, u, Mathf.Clamp01(v - 0.16f)) * 0.08f
						+ SampleCpuMap(_hullwakeAlpha, _hullwakeW, _hullwakeH, u, Mathf.Clamp01(v + 0.16f)) * 0.08f) * edgeU * edgeV;
					hwPixels[y * hwSize + x] = new Color32(255, 255, 255, (byte)Mathf.Clamp(Mathf.RoundToInt(m * 255f), 0, 255));
				}
			}
			CetoHullwakeSmooth = new Texture2D(hwSize, hwSize, TextureFormat.RGBA32, mipChain: true, linear: false)
			{
				name = "SP_CetoHullwakeSmooth",
				wrapMode = TextureWrapMode.Clamp,
				filterMode = FilterMode.Bilinear,
				hideFlags = HideFlags.HideAndDontSave
			};
			CetoHullwakeSmooth.SetPixels32(hwPixels);
			CetoHullwakeSmooth.Apply(updateMipmaps: true, makeNoLongerReadable: true);
			AllTextures.Add(CetoHullwakeSmooth);
		}
		if (_propwashAlpha != null && _propwashW > 0 && _propwashH > 0)
		{
			const int pwSize = 64;
			const float invPw = 1f / (pwSize - 1);
			Color32[] pwPixels = new Color32[pwSize * pwSize];
			for (int y = 0; y < pwSize; y++)
			{
				float v = y * invPw;
				float dv = (v - 0.5f) * 2f;
				for (int x = 0; x < pwSize; x++)
				{
					float u = x * invPw;
					float du = (u - 0.5f) * 2f;
					float r = Mathf.Clamp01(1f - Mathf.Sqrt(du * du + dv * dv));
					float m = SampleCpuMap(_propwashAlpha, _propwashW, _propwashH, u, v) * Mathf.Clamp01(r * r * (3f - 2f * r) * 2.2f);
					pwPixels[y * pwSize + x] = new Color32(255, 255, 255, (byte)Mathf.Clamp(Mathf.RoundToInt(m * 255f), 0, 255));
				}
			}
			CetoPropwashMask = new Texture2D(pwSize, pwSize, TextureFormat.RGBA32, mipChain: true, linear: false)
			{
				name = "SP_CetoPropwashMask",
				wrapMode = TextureWrapMode.Clamp,
				filterMode = FilterMode.Bilinear,
				hideFlags = HideFlags.HideAndDontSave
			};
			CetoPropwashMask.SetPixels32(pwPixels);
			CetoPropwashMask.Apply(updateMipmaps: true, makeNoLongerReadable: true);
			AllTextures.Add(CetoPropwashMask);
		}
	}
	private static float SampleTileRepeat(float[] map, int w, int h, float u, float v)
	{
		if (map == null || w <= 0 || h <= 0) return 0.5f;
		u -= Mathf.Floor(u);
		v -= Mathf.Floor(v);
		float fx = u * w, fy = v * h;
		int x0 = ((int)fx) % w, y0 = ((int)fy) % h;
		int x1 = (x0 + 1) % w, y1 = (y0 + 1) % h;
		float tx = fx - Mathf.Floor(fx), ty = fy - Mathf.Floor(fy);
		float omx = 1f - tx, omy = 1f - ty;
		int r0 = y0 * w, r1 = y1 * w;
		return map[r0 + x0] * (omx * omy)
			+ map[r0 + x1] * (tx * omy)
			+ map[r1 + x0] * (omx * ty)
			+ map[r1 + x1] * (tx * ty);
	}
	private static Texture2D CreateDeepOceanAlbedo()
	{
		const int size = 128;
		Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, mipChain: true, linear: false)
		{
			name = "SP_DeepOceanAlbedo",
			wrapMode = TextureWrapMode.Repeat,
			filterMode = FilterMode.Trilinear,
			anisoLevel = 4,
			hideFlags = HideFlags.HideAndDontSave
		};
		Color32[] pixels = new Color32[size * size];
		const float baseR = 0.004f, baseG = 0.07451f, baseB = 0.11765f;
		const float twoPi = Mathf.PI * 2f;
		for (int y = 0; y < size; y++)
		{
			float v = (float)y / size;
			for (int x = 0; x < size; x++)
			{
				float u = (float)x / size;
				float n = 0.5f + 0.25f * Mathf.Sin(u * twoPi * 2f + v * twoPi)
					+ 0.15f * Mathf.Cos(u * twoPi * 3f - v * twoPi * 4f)
					+ 0.10f * Mathf.Sin(u * twoPi * 7f + v * twoPi * 5f);
				float mod = 0.90f + 0.20f * n;
				pixels[y * size + x] = new Color32(
					(byte)Mathf.Clamp(Mathf.RoundToInt(baseR * mod * 255f), 0, 255),
					(byte)Mathf.Clamp(Mathf.RoundToInt(baseG * mod * 255f), 0, 255),
					(byte)Mathf.Clamp(Mathf.RoundToInt(baseB * mod * 255f), 0, 255),
					255);
			}
		}
		tex.SetPixels32(pixels);
		tex.Apply(updateMipmaps: true, makeNoLongerReadable: true);
		AllTextures.Add(tex);
		return tex;
	}
	private static void LoadEnvironmentLighting(Assembly asm, string[] resourceNames)
	{
		string match = null;
		for (int i = 0; i < resourceNames.Length; i++)
			if (resourceNames[i].EndsWith("environment_water.ini", StringComparison.OrdinalIgnoreCase)) { match = resourceNames[i]; break; }
		if (match == null) return;
		try
		{
			using Stream stream = asm.GetManifestResourceStream(match);
			if (stream == null) return;
			using StreamReader sr = new StreamReader(stream, Encoding.UTF8);
			var list = new List<SkyOceanLightingBand>(8);
			SkyOceanLightingBand current = default;
			bool inBand = false;
			string line;
			while ((line = sr.ReadLine()) != null)
			{
				string t = line.Trim();
				int commentIdx = t.IndexOf("\u002F\u002F", StringComparison.Ordinal);
				if (commentIdx >= 0) t = t.Substring(0, commentIdx).Trim();
				if (t.Length == 0 || t[0] == '#') continue;
				if (t[0] == '[' && t[t.Length - 1] == ']')
				{
					if (inBand) list.Add(current);
					string sec = t.Substring(1, t.Length - 2).Trim();
					inBand = !string.Equals(sec, "Ocean", StringComparison.OrdinalIgnoreCase);
					current = new SkyOceanLightingBand
					{
						MinSunAngle = -60f,
						MaxSunAngle = 90f,
						ReflectionTint = Color.white,
						ReflectionIntensity = 0.75f,
						FoamColor = Color.white
					};
					continue;
				}
				if (!inBand) continue;
				int eq = t.IndexOf('=');
				if (eq <= 0) continue;
				string key = t.Substring(0, eq).Trim();
				string val = t.Substring(eq + 1).Trim();
				if (key.Equals("MinSunAngle", StringComparison.OrdinalIgnoreCase))
					float.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out current.MinSunAngle);
				else if (key.Equals("MaxSunAngle", StringComparison.OrdinalIgnoreCase))
					float.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out current.MaxSunAngle);
				else if (key.Equals("ReflectionIntensity", StringComparison.OrdinalIgnoreCase))
					float.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out current.ReflectionIntensity);
				else if (key.Equals("ReflectionTint", StringComparison.OrdinalIgnoreCase))
					current.ReflectionTint = ParseColorRGBA255(val, Color.white);
				else if (key.Equals("FoamColor", StringComparison.OrdinalIgnoreCase))
					current.FoamColor = ParseColorRGBA255(val, Color.white);
			}
			if (inBand) list.Add(current);
			list.Sort(static (a, b) => a.MinSunAngle.CompareTo(b.MinSunAngle));
			_bands = list.ToArray();
		}
		catch (Exception ex)
		{
			NuclearOceanPlugin.Log?.LogError($"[NuclearOceanAssetLoader] Failed parsing environment_water.ini: {ex.Message}");
		}
	}
	private static Color ParseColorRGBA255(string s, Color fallback)
	{
		string[] parts = s.Split(',');
		if (parts.Length < 3) return fallback;
		if (!float.TryParse(parts[0].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float r)) return fallback;
		if (!float.TryParse(parts[1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float g)) return fallback;
		if (!float.TryParse(parts[2].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float b)) return fallback;
		float a = 255f;
		if (parts.Length >= 4) float.TryParse(parts[3].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out a);
		return new Color(r * (1f / 255f), g * (1f / 255f), b * (1f / 255f), a * (1f / 255f));
	}
	internal static void DisposeAll()
	{
		for (int i = 0; i < AllTextures.Count; i++)
		{
			Texture2D t = AllTextures[i];
			if ((object)t != null && (UnityEngine.Object)t != null) UnityEngine.Object.Destroy(t);
		}
		AllTextures.Clear();
		_bands = Array.Empty<SkyOceanLightingBand>();
		WaterBubbles = WaterFoam = CetoHullwakeSmooth = CetoPropwashMask = null;
		WakeLacyModulator = SeamlessWaterFoamTile = DeepOceanAlbedo = null;
		HeliHover = BlastAlphaCeto = WaterCircleCeto = SplashCeto = SplashWipe = WipeAlphaCeto = null;
		WaterSpike1 = WaterSpike2 = WaterSpike1Old = WaterSpike2Old = HdSplash1_9x9 = null;
		ImpactWaterCloud = ImpactWaterSplash = ImpactJetWater = null;
		_propwashAlpha = _hullwakeAlpha = _bowWaveMask = _bowWaveHm = _tankerMask = _tankerHm = _subHm = null;
		_initialized = false;
	}
}