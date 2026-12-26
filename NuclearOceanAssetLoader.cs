using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using UnityEngine;
namespace NuclearOcean
{
    internal static class NuclearOceanAssetLoader
    {
        internal struct SkyOceanLightingBand
        {
            public string Name;
            public float MinSunAngle;
            public float MaxSunAngle;
            public Color ReflectionTint;
            public float ReflectionIntensity;
            public Color FoamColor;
            public Color SurfaceFogColor;
        }
        internal static Texture2D WaterBubbles { get; private set; }
        internal static Texture2D WaterFoam { get; private set; }
        internal static Texture2D BowWaveHeightMap { get; private set; }
        internal static Texture2D BowWaveNormal { get; private set; }
        internal static Texture2D BowWaveMask { get; private set; }
        internal static Texture2D BowWaveTanker { get; private set; }
        internal static Texture2D BowWaveTankerHeightMap { get; private set; }
        internal static Texture2D BowWaveTankerNormal { get; private set; }
        internal static Texture2D BowWaveTankerMask { get; private set; }
        internal static Texture2D BowWaveNuclearSubHeightMap { get; private set; }
        internal static Texture2D CetoPropwash { get; private set; }
        internal static Texture2D CetoHullwake { get; private set; }
        internal static Texture2D CetoHullwakeSmooth { get; private set; }
        internal static Texture2D CetoPropwashMask { get; private set; }
        internal static Texture2D WakeLacyModulator { get; private set; }
        internal static Texture2D SeamlessWaterFoamTile { get; private set; }
        internal static Color32[] FoamTilePixels { get; private set; }
        internal static int FoamTileSize { get; private set; }
        internal static float[] Foam02Lace128 { get; private set; }
        internal static Texture2D Foam01 { get; private set; }
        internal static Texture2D Foam02 { get; private set; }
        internal static Texture2D MastWave { get; private set; }
        internal static Texture2D HeliHover { get; private set; }
        internal static Texture2D BlastAlphaCeto { get; private set; }
        internal static Texture2D BlastAlphaCetoNm { get; private set; }
        internal static Texture2D WaterCircleCeto { get; private set; }
        internal static Texture2D WaterCircleCetoNm { get; private set; }
        internal static Texture2D SplashCeto { get; private set; }
        internal static Texture2D SplashWipe { get; private set; }
        internal static Texture2D WipeAlphaCeto { get; private set; }
        internal static Texture2D CameraRippleTexture { get; private set; }
        internal static Texture2D WaterSpike1 { get; private set; }
        internal static Texture2D WaterSpike2 { get; private set; }
        internal static Texture2D WaterSpike1Old { get; private set; }
        internal static Texture2D WaterSpike2Old { get; private set; }
        internal static Texture2D HdSplash1_9x9 { get; private set; }
        internal static Texture2D ImpactWaterCloud { get; private set; }
        internal static Texture2D ImpactWaterSplash { get; private set; }
        internal static Texture2D ImpactJetWater { get; private set; }
        internal static Texture2D OceanOverlayFoamMask { get; private set; }
        internal static Texture2D OceanOverlayHeightMask { get; private set; }
        internal static Texture2D OceanOverlayNormalMask { get; private set; }
        internal static Texture2D Caustics { get; private set; }
        internal static Texture2D CausticFrame001 { get; private set; }
        internal static Texture2D DeepOceanAlbedo { get; private set; }
        private static float[] _propwashAlpha;
        private static int _propwashW, _propwashH;
        private static float[] _hullwakeAlpha;
        private static int _hullwakeW, _hullwakeH;
        private static float[] _bowWaveMask;
        private static int _bowWaveMaskW, _bowWaveMaskH;
        private static float[] _bowWaveHm;
        private static int _bowWaveHmW, _bowWaveHmH;
        private static float[] _tankerMask;
        private static int _tankerMaskW, _tankerMaskH;
        private static float[] _tankerHm;
        private static int _tankerHmW, _tankerHmH;
        private static float[] _subHm;
        private static int _subHmW, _subHmH;
        private static readonly List<Texture2D> AllTextures = new List<Texture2D>(48);
        private static readonly List<SkyOceanLightingBand> LightingBands = new List<SkyOceanLightingBand>(8);
        private static bool _initialized;
        internal static int LoadedTextureCount => AllTextures.Count;
        internal static int LightingBandCount => LightingBands.Count;
        internal static void Initialize()
        {
            if (_initialized)
            {
                return;
            }
            _initialized = true;
            Assembly asm = Assembly.GetExecutingAssembly();
            string[] names = asm.GetManifestResourceNames();
            WaterBubbles = LoadTexture(asm, names, "WaterBubbles.sptex", TextureWrapMode.Repeat, linear: false, decodeCpuMip: true, 512, out float[] wbMap, out int wbW, out int wbH);
            WaterFoam = LoadTexture(asm, names, "WaterFoam.sptex", TextureWrapMode.Repeat, linear: false, decodeCpuMip: true, 512, out float[] wfMap, out int wfW, out int wfH);
            BowWaveHeightMap = LoadTexture(asm, names, "bowwave_hm.sptex", TextureWrapMode.Clamp, linear: true, decodeCpuMip: true, 64, out _bowWaveHm, out _bowWaveHmW, out _bowWaveHmH);
            BowWaveNormal = LoadTexture(asm, names, "bowwave_normal.sptex", TextureWrapMode.Clamp, linear: true);
            BowWaveMask = LoadTexture(asm, names, "bowwave_mask.sptex", TextureWrapMode.Clamp, linear: true, decodeCpuMip: true, 64, out _bowWaveMask, out _bowWaveMaskW, out _bowWaveMaskH);
            BowWaveTanker = LoadTexture(asm, names, "bowwave_tanker.sptex", TextureWrapMode.Clamp, linear: false);
            BowWaveTankerHeightMap = LoadTexture(asm, names, "bowwave_tanker_hm.sptex", TextureWrapMode.Clamp, linear: true, decodeCpuMip: true, 64, out _tankerHm, out _tankerHmW, out _tankerHmH);
            BowWaveTankerNormal = LoadTexture(asm, names, "bowwave_tanker_normal.sptex", TextureWrapMode.Clamp, linear: true);
            BowWaveTankerMask = LoadTexture(asm, names, "bowwave_tanker_mask.sptex", TextureWrapMode.Clamp, linear: true, decodeCpuMip: true, 64, out _tankerMask, out _tankerMaskW, out _tankerMaskH);
            BowWaveNuclearSubHeightMap = LoadTexture(asm, names, "bowwave_nuclearsub_hm.sptex", TextureWrapMode.Clamp, linear: true, decodeCpuMip: true, 64, out _subHm, out _subHmW, out _subHmH);
            CetoPropwash = LoadTexture(asm, names, "Ceto_Propwash.sptex", TextureWrapMode.Clamp, linear: false, decodeCpuMip: true, 64, out _propwashAlpha, out _propwashW, out _propwashH);
            CetoHullwake = LoadTexture(asm, names, "Ceto_Hullwake.sptex", TextureWrapMode.Clamp, linear: false, decodeCpuMip: true, 64, out _hullwakeAlpha, out _hullwakeW, out _hullwakeH);
            Foam01 = LoadTexture(asm, names, "foam_01.sptex", TextureWrapMode.Repeat, linear: false, decodeCpuMip: true, 512, out float[] f1Map, out int f1W, out int f1H);
            Foam02 = LoadTexture(asm, names, "foam_02.sptex", TextureWrapMode.Repeat, linear: false, decodeCpuMip: true, 512, out float[] f2Map, out int f2W, out int f2H);
            MastWave = LoadTexture(asm, names, "mastwave.sptex", TextureWrapMode.Clamp, linear: false);
            HeliHover = LoadTexture(asm, names, "helihover.sptex", TextureWrapMode.Clamp, linear: false);
            BlastAlphaCeto = LoadTexture(asm, names, "blast_alpha_CETO.sptex", TextureWrapMode.Clamp, linear: false);
            BlastAlphaCetoNm = LoadTexture(asm, names, "blast_alpha_CETO_nm.sptex", TextureWrapMode.Clamp, linear: true);
            WaterCircleCeto = LoadTexture(asm, names, "WaterCircle_CETO.sptex", TextureWrapMode.Clamp, linear: false);
            WaterCircleCetoNm = LoadTexture(asm, names, "WaterCircle_CETO_nm.sptex", TextureWrapMode.Clamp, linear: true);
            SplashCeto = LoadTexture(asm, names, "splash_CETO.sptex", TextureWrapMode.Clamp, linear: false);
            SplashWipe = LoadTexture(asm, names, "splash_wipe.sptex", TextureWrapMode.Clamp, linear: false);
            WipeAlphaCeto = LoadTexture(asm, names, "wipe_alpha_CETO.sptex", TextureWrapMode.Clamp, linear: false);
            CameraRippleTexture = LoadTexture(asm, names, "CameraRippleTexture.sptex", TextureWrapMode.Repeat, linear: true);
            WaterSpike1 = LoadTexture(asm, names, "Water_Spike_1.sptex", TextureWrapMode.Clamp, linear: false);
            WaterSpike2 = LoadTexture(asm, names, "Water_Spike_2.sptex", TextureWrapMode.Clamp, linear: false);
            WaterSpike1Old = LoadTexture(asm, names, "Water_Spike_1_old.sptex", TextureWrapMode.Clamp, linear: false);
            WaterSpike2Old = LoadTexture(asm, names, "Water_Spike_2_old.sptex", TextureWrapMode.Clamp, linear: false);
            HdSplash1_9x9 = LoadTexture(asm, names, "HD_Splash1_9x9.sptex", TextureWrapMode.Clamp, linear: false);
            ImpactWaterCloud = LoadTexture(asm, names, "ImpactWaterCloud.sptex", TextureWrapMode.Clamp, linear: false);
            ImpactWaterSplash = LoadTexture(asm, names, "ImpactWaterSplash.sptex", TextureWrapMode.Clamp, linear: false);
            ImpactJetWater = LoadTexture(asm, names, "ImpactJetWater.sptex", TextureWrapMode.Clamp, linear: false);
            OceanOverlayFoamMask = LoadTexture(asm, names, "OceanOverlayFoamMask.sptex", TextureWrapMode.Clamp, linear: true);
            OceanOverlayHeightMask = LoadTexture(asm, names, "OceanOverlayHeightMask.sptex", TextureWrapMode.Clamp, linear: true);
            OceanOverlayNormalMask = LoadTexture(asm, names, "OceanOverlayNormalMask.sptex", TextureWrapMode.Clamp, linear: true);
            Caustics = LoadTexture(asm, names, "Caustics.sptex", TextureWrapMode.Repeat, linear: false);
            CausticFrame001 = LoadTexture(asm, names, "caustic_1_001.sptex", TextureWrapMode.Repeat, linear: false);
            DeepOceanAlbedo = CreateNuclearOceanOceanAlbedo();
            BuildHighResWakeTextures(wbMap, wbW, wbH, wfMap, wfW, wfH, f1Map, f1W, f1H, f2Map, f2W, f2H);
            LoadEnvironmentLighting(asm, names);
        }
        internal static void SampleOceanLighting(float sunElevationDeg, out Color reflTint, out float reflIntensity, out Color foamColor)
        {
            reflTint = Color.white;
            reflIntensity = 0.75f;
            foamColor = Color.white;
            if (LightingBands.Count == 0)
            {
                return;
            }
            for (int i = 0; i < LightingBands.Count; i++)
            {
                SkyOceanLightingBand b = LightingBands[i];
                if (sunElevationDeg <= b.MaxSunAngle || i == LightingBands.Count - 1)
                {
                    if (i > 0)
                    {
                        SkyOceanLightingBand prev = LightingBands[i - 1];
                        float span = Mathf.Max(1f, b.MaxSunAngle - b.MinSunAngle);
                        float t = Mathf.Clamp01((sunElevationDeg - b.MinSunAngle) / span);
                        reflTint = Color.Lerp(prev.ReflectionTint, b.ReflectionTint, t);
                        reflIntensity = Mathf.Lerp(prev.ReflectionIntensity, b.ReflectionIntensity, t);
                        foamColor = Color.Lerp(prev.FoamColor, b.FoamColor, t);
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
        }
        internal static float SamplePropwash(float u, float v)
        {
            return SampleCpuMap(_propwashAlpha, _propwashW, _propwashH, u, v);
        }
        internal static float SampleHullwake(float u, float v)
        {
            return SampleCpuMap(_hullwakeAlpha, _hullwakeW, _hullwakeH, u, v);
        }
        internal static float SampleBowWaveMask(float u, float v)
        {
            return SampleCpuMap(_bowWaveMask, _bowWaveMaskW, _bowWaveMaskH, u, v);
        }
        internal static float SampleBowWaveHm(float u, float v)
        {
            return SampleCpuMap(_bowWaveHm, _bowWaveHmW, _bowWaveHmH, u, v);
        }
        internal static float SampleTankerMask(float u, float v)
        {
            return SampleCpuMap(_tankerMask, _tankerMaskW, _tankerMaskH, u, v);
        }
        internal static float SampleTankerHm(float u, float v)
        {
            return SampleCpuMap(_tankerHm, _tankerHmW, _tankerHmH, u, v);
        }
        internal static float SampleSubHm(float u, float v)
        {
            return SampleCpuMap(_subHm, _subHmW, _subHmH, u, v);
        }
        private static float SampleCpuMap(float[] map, int w, int h, float u, float v)
        {
            if (map == null || w <= 0 || h <= 0 || u <= 0f || u >= 1f || v <= 0f || v >= 1f)
            {
                return 0f;
            }
            float fx = u * (w - 1);
            float fy = v * (h - 1);
            int x0 = (int)fx;
            int y0 = (int)fy;
            int x1 = x0 + 1 < w ? x0 + 1 : x0;
            int y1 = y0 + 1 < h ? y0 + 1 : y0;
            float tx = fx - x0;
            float ty = fy - y0;
            float omx = 1f - tx;
            float omy = 1f - ty;
            return map[y0 * w + x0] * (omx * omy)
                 + map[y0 * w + x1] * (tx * omy)
                 + map[y1 * w + x0] * (omx * ty)
                 + map[y1 * w + x1] * (tx * ty);
        }
        private static Texture2D LoadTexture(Assembly asm, string[] resourceNames, string suffix, TextureWrapMode wrap, bool linear)
        {
            return LoadTexture(asm, resourceNames, suffix, wrap, linear, decodeCpuMip: false, 64, out _, out _, out _);
        }
        private static Texture2D LoadTexture(
            Assembly asm, string[] resourceNames, string suffix, TextureWrapMode wrap, bool linear,
            bool decodeCpuMip, int maxCpuMipDim,
            out float[] decodedCpuAlpha, out int decodedW, out int decodedH)
        {
            decodedCpuAlpha = null;
            decodedW = 0;
            decodedH = 0;
            string match = null;
            for (int i = 0; i < resourceNames.Length; i++)
            {
                if (resourceNames[i].EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                {
                    match = resourceNames[i];
                    break;
                }
            }
            if (match == null)
            {
                NuclearOceanPlugin.Log?.LogWarning($"[NuclearOceanAssetLoader] Embedded texture not found: {suffix}");
                return null;
            }
            try
            {
                using Stream stream = asm.GetManifestResourceStream(match);
                if (stream == null)
                {
                    return null;
                }
                using BinaryReader br = new BinaryReader(stream);
                byte[] magic = br.ReadBytes(4);
                if (magic.Length < 4 || magic[0] != (byte)'S' || magic[1] != (byte)'P' || magic[2] != (byte)'T' || magic[3] != (byte)'X')
                {
                    NuclearOceanPlugin.Log?.LogWarning($"[NuclearOceanAssetLoader] Invalid SPTX header in {suffix}");
                    return null;
                }
                int width = br.ReadInt32();
                int height = br.ReadInt32();
                int fmtInt = br.ReadInt32();
                int mipCount = br.ReadInt32();
                int dataLen = br.ReadInt32();
                byte[] raw = br.ReadBytes(dataLen);
                TextureFormat fmt = (TextureFormat)fmtInt;
                if (decodeCpuMip)
                {
                    if (fmt == TextureFormat.DXT5)
                    {
                        int mw = width;
                        int mh = height;
                        int byteOff = 0;
                        int mipIdx = 0;
                        while ((mw > maxCpuMipDim || mh > maxCpuMipDim) && mipIdx + 1 < mipCount)
                        {
                            int bx = Mathf.Max(1, mw / 4);
                            int by = Mathf.Max(1, mh / 4);
                            byteOff += bx * by * 16;
                            mw = Mathf.Max(4, mw / 2);
                            mh = Mathf.Max(4, mh / 2);
                            mipIdx++;
                        }
                        if (mw <= maxCpuMipDim * 2 && mh <= maxCpuMipDim * 2)
                        {
                            decodedCpuAlpha = DecodeDxt5AlphaAndLum(raw, byteOff, mw, mh);
                            decodedW = mw;
                            decodedH = mh;
                        }
                    }
                    else if (fmt == TextureFormat.RGBA32 && raw.Length >= width * height * 4)
                    {
                        const int dstSize = 64;
                        float[] map = new float[dstSize * dstSize];
                        int stepX = Mathf.Max(1, width / dstSize);
                        int stepY = Mathf.Max(1, height / dstSize);
                        for (int y = 0; y < dstSize; y++)
                        {
                            int sy = Mathf.Min(y * stepY, height - 1);
                            for (int x = 0; x < dstSize; x++)
                            {
                                int sx = Mathf.Min(x * stepX, width - 1);
                                int off = (sy * width + sx) * 4;
                                float lum = (raw[off] + raw[off + 1] + raw[off + 2]) * (1f / (3f * 255f));
                                float a = raw[off + 3] * (1f / 255f);
                                map[y * dstSize + x] = Mathf.Clamp01(Mathf.Max(a, lum * a));
                            }
                        }
                        decodedCpuAlpha = map;
                        decodedW = dstSize;
                        decodedH = dstSize;
                    }
                }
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
        private static float[] DecodeDxt5AlphaAndLum(byte[] raw, int startOffset, int width, int height)
        {
            int bxCount = width / 4;
            int byCount = height / 4;
            if (startOffset + bxCount * byCount * 16 > raw.Length) return null;
            float[] result = new float[width * height];
            byte[] aTable = new byte[8];
            float[] lTable = new float[4];
            for (int by = 0; by < byCount; by++)
            {
                for (int bx = 0; bx < bxCount; bx++)
                {
                    int off = startOffset + (by * bxCount + bx) * 16;
                    byte a0 = raw[off];
                    byte a1 = raw[off + 1];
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
                    for (int k = 0; k < 6; k++)
                    {
                        aBits |= (ulong)raw[off + 2 + k] << (8 * k);
                    }
                    ushort c0 = (ushort)(raw[off + 8] | (raw[off + 9] << 8));
                    ushort c1 = (ushort)(raw[off + 10] | (raw[off + 11] << 8));
                    float l0 = ((((c0 >> 11) & 31) * 8.225f) + (((c0 >> 5) & 63) * 4.047f) + ((c0 & 31) * 8.225f)) / (3f * 255f);
                    float l1 = ((((c1 >> 11) & 31) * 8.225f) + (((c1 >> 5) & 63) * 4.047f) + ((c1 & 31) * 8.225f)) / (3f * 255f);
                    lTable[0] = l0;
                    lTable[1] = l1;
                    lTable[2] = (2f * l0 + l1) * (1f / 3f);
                    lTable[3] = (l0 + 2f * l1) * (1f / 3f);
                    uint cBits = (uint)(raw[off + 12] | (raw[off + 13] << 8) | (raw[off + 14] << 16) | (raw[off + 15] << 24));
                    for (int py = 0; py < 4; py++)
                    {
                        int y = by * 4 + py;
                        for (int px = 0; px < 4; px++)
                        {
                            int x = bx * 4 + px;
                            int pIdx = py * 4 + px;
                            float alpha = aTable[(int)((aBits >> (3 * pIdx)) & 7UL)] * (1f / 255f);
                            float lum = lTable[(int)((cBits >> (2 * pIdx)) & 3U)];
                            result[y * width + x] = Mathf.Clamp01(Mathf.Max(alpha, lum * alpha * 1.15f));
                        }
                    }
                }
            }
            return result;
        }
        private static void BuildHighResWakeTextures(
            float[] wbMap, int wbW, int wbH,
            float[] wfMap, int wfW, int wfH,
            float[] f1Map, int f1W, int f1H,
            float[] f2Map, int f2W, int f2H)
        {
            const int laceSize = 128;
            Foam02Lace128 = new float[laceSize * laceSize];
            float invLace = 1f / laceSize;
            for (int y = 0; y < laceSize; y++)
            {
                float v = y * invLace;
                for (int x = 0; x < laceSize; x++)
                {
                    float u = x * invLace;
                    float wb = SampleTileRepeat(wbMap, wbW, wbH, u, v);
                    float wf = SampleTileRepeat(wfMap, wfW, wfH, u * 2f, v * 2f);
                    float wfWeb = Mathf.Clamp01((wf - 0.36f) / 0.58f);
                    float wbMod = 0.48f + 0.52f * Mathf.Clamp01((wb - 0.28f) / 0.66f);
                    Foam02Lace128[y * laceSize + x] = Mathf.Clamp01(wfWeb * wbMod);
                }
            }
            const int modSize = 512;
            float invMod = 1f / modSize;
            Color32[] modPixels = new Color32[modSize * modSize];
            for (int y = 0; y < modSize; y++)
            {
                float v = y * invMod;
                for (int x = 0; x < modSize; x++)
                {
                    float u = x * invMod;
                    float wb = SampleTileRepeat(wbMap, wbW, wbH, u * 2f, v * 2f);
                    float wf = SampleTileRepeat(wfMap, wfW, wfH, u, v);
                    float rawTex = wb * 0.5f + wf * 0.5f;
                    float wbCell = Mathf.Clamp01((wb - 0.24f) / 0.72f);
                    float wfCell = Mathf.Clamp01((wf - 0.36f) / 0.62f);
                    float f = Mathf.Clamp01(rawTex * 0.55f + (wbCell * 0.65f + wfCell * 0.35f) * 0.45f);
                    float inv = 1f - f;
                    float cr = Mathf.Exp(-inv * 0.45f);
                    float cg = Mathf.Exp(-inv * 0.029f);
                    float cb = Mathf.Exp(-inv * 0.018f);
                    modPixels[y * modSize + x] = new Color32(
                        (byte)Mathf.Clamp(Mathf.RoundToInt(cr * f * 255f), 0, 255),
                        (byte)Mathf.Clamp(Mathf.RoundToInt(cg * f * 255f), 0, 255),
                        (byte)Mathf.Clamp(Mathf.RoundToInt(cb * f * 255f), 0, 255),
                        (byte)Mathf.Clamp(Mathf.RoundToInt(f * 255f), 0, 255));
                }
            }
            const int foamTileSize = 1024;
            float invTileSz = 1f / foamTileSize;
            Color32[] foamTilePixels = new Color32[foamTileSize * foamTileSize];
            for (int y = 0; y < foamTileSize; y++)
            {
                float v = y * invTileSz;
                for (int x = 0; x < foamTileSize; x++)
                {
                    float u = x * invTileSz;
                    float wbUltra = SampleTileRepeat(wbMap, wbW, wbH, u * 8f, v * 8f);
                    float wbMed = SampleTileRepeat(wbMap, wbW, wbH, u * 3f + 0.37f, v * 3f + 0.61f);
                    float wfBroad = SampleTileRepeat(wfMap, wfW, wfH, u, v);
                    float cUltra = Mathf.Clamp01((wbUltra - 0.24f) / 0.70f);
                    float cMed = Mathf.Clamp01((wbMed - 0.26f) / 0.68f);
                    float cBroad = Mathf.Clamp01((wfBroad - 0.28f) / 0.66f);
                    float grain = Mathf.Clamp01(cUltra * 0.45f + cMed * 0.33f + cBroad * 0.22f);
                    float smoothGrain = grain * grain * (3f - 2f * grain);
                    float tileAlpha = Mathf.Lerp(0.10f, 1.00f, smoothGrain);
                    byte tileA = (byte)Mathf.Clamp(Mathf.RoundToInt(tileAlpha * 255f), 0, 255);
                    foamTilePixels[y * foamTileSize + x] = new Color32(255, 255, 255, tileA);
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
            SeamlessWaterFoamTile = new Texture2D(foamTileSize, foamTileSize, TextureFormat.RGBA32, mipChain: true, linear: false)
            {
                name = "SP_SeamlessWaterFoamTile",
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Trilinear,
                anisoLevel = 16,
                mipMapBias = -0.85f,
                hideFlags = HideFlags.HideAndDontSave
            };
            FoamTilePixels = foamTilePixels;
            FoamTileSize = foamTileSize;
            SeamlessWaterFoamTile.SetPixels32(foamTilePixels);
            SeamlessWaterFoamTile.Apply(updateMipmaps: true, makeNoLongerReadable: true);
            AllTextures.Add(SeamlessWaterFoamTile);
            if (_hullwakeAlpha != null && _hullwakeW > 0 && _hullwakeH > 0)
            {
                const int hwSize = 64;
                float invHw = 1f / (hwSize - 1);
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
                                 + SampleCpuMap(_hullwakeAlpha, _hullwakeW, _hullwakeH, u, Mathf.Clamp01(v + 0.16f)) * 0.08f)
                                 * edgeU * edgeV;
                        byte a = (byte)Mathf.Clamp(Mathf.RoundToInt(m * 255f), 0, 255);
                        hwPixels[y * hwSize + x] = new Color32(255, 255, 255, a);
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
                float invPw = 1f / (pwSize - 1);
                Color32[] pwPixels = new Color32[pwSize * pwSize];
                for (int y = 0; y < pwSize; y++)
                {
                    float v = y * invPw;
                    float dv = (v - 0.5f) * 2f;
                    for (int x = 0; x < pwSize; x++)
                    {
                        float u = x * invPw;
                        float du = (u - 0.5f) * 2f;
                        float radial = Mathf.Clamp01(1f - Mathf.Sqrt(du * du + dv * dv));
                        float edgeFade = radial * radial * (3f - 2f * radial);
                        float m = SampleCpuMap(_propwashAlpha, _propwashW, _propwashH, u, v) * Mathf.Clamp01(edgeFade * 2.2f);
                        byte a = (byte)Mathf.Clamp(Mathf.RoundToInt(m * 255f), 0, 255);
                        pwPixels[y * pwSize + x] = new Color32(255, 255, 255, a);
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
            float fx = u * w;
            float fy = v * h;
            int x0 = ((int)fx) % w;
            int y0 = ((int)fy) % h;
            int x1 = (x0 + 1) % w;
            int y1 = (y0 + 1) % h;
            float tx = fx - Mathf.Floor(fx);
            float ty = fy - Mathf.Floor(fy);
            float omx = 1f - tx;
            float omy = 1f - ty;
            return map[y0 * w + x0] * (omx * omy)
                 + map[y0 * w + x1] * (tx * omy)
                 + map[y1 * w + x0] * (omx * ty)
                 + map[y1 * w + x1] * (tx * ty);
        }
        private static Texture2D CreateNuclearOceanOceanAlbedo()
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
            const float baseR = 0.004f;
            const float baseG = 0.07451f;
            const float baseB = 0.11765f;
            const float twoPi = Mathf.PI * 2f;
            for (int y = 0; y < size; y++)
            {
                float v = (float)y / size;
                for (int x = 0; x < size; x++)
                {
                    float u = (float)x / size;
                    float n = 0.5f + 0.25f * Mathf.Sin(u * twoPi * 2f + v * twoPi * 1f)
                                   + 0.15f * Mathf.Cos(u * twoPi * 3f - v * twoPi * 4f)
                                   + 0.10f * Mathf.Sin(u * twoPi * 7f + v * twoPi * 5f);
                    float mod = 0.90f + 0.20f * n;
                    byte r = (byte)Mathf.Clamp(Mathf.RoundToInt(baseR * mod * 255f), 0, 255);
                    byte g = (byte)Mathf.Clamp(Mathf.RoundToInt(baseG * mod * 255f), 0, 255);
                    byte b = (byte)Mathf.Clamp(Mathf.RoundToInt(baseB * mod * 255f), 0, 255);
                    pixels[y * size + x] = new Color32(r, g, b, 255);
                }
            }
            tex.SetPixels32(pixels);
            tex.Apply(updateMipmaps: true, makeNoLongerReadable: true);
            AllTextures.Add(tex);
            return tex;
        }
        private static void LoadEnvironmentLighting(Assembly asm, string[] resourceNames)
        {
            LightingBands.Clear();
            string match = null;
            for (int i = 0; i < resourceNames.Length; i++)
            {
                if (resourceNames[i].EndsWith("environment_water.ini", StringComparison.OrdinalIgnoreCase))
                {
                    match = resourceNames[i];
                    break;
                }
            }
            if (match == null)
            {
                return;
            }
            try
            {
                using Stream stream = asm.GetManifestResourceStream(match);
                using StreamReader sr = new StreamReader(stream, Encoding.UTF8);
                SkyOceanLightingBand current = default;
                bool inBand = false;
                string line;
                while ((line = sr.ReadLine()) != null)
                {
                    string t = line.Trim();
                    int commentIdx = t.IndexOf("\u002F\u002F", StringComparison.Ordinal);
                    if (commentIdx >= 0) t = t.Substring(0, commentIdx).Trim();
                    if (string.IsNullOrEmpty(t) || t.StartsWith("#")) continue;
                    if (t.StartsWith("[") && t.EndsWith("]"))
                    {
                        if (inBand)
                        {
                            LightingBands.Add(current);
                        }
                        string sec = t.Substring(1, t.Length - 2).Trim();
                        inBand = !string.Equals(sec, "Ocean", StringComparison.OrdinalIgnoreCase);
                        current = new SkyOceanLightingBand
                        {
                            Name = sec,
                            MinSunAngle = -60f,
                            MaxSunAngle = 90f,
                            ReflectionTint = Color.white,
                            ReflectionIntensity = 0.75f,
                            FoamColor = Color.white,
                            SurfaceFogColor = new Color(0.5f, 0.58f, 0.65f, 1f)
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
                    else if (key.Equals("SurfaceFogColor", StringComparison.OrdinalIgnoreCase))
                        current.SurfaceFogColor = ParseColorRGBA255(val, current.SurfaceFogColor);
                }
                if (inBand)
                {
                    LightingBands.Add(current);
                }
                LightingBands.Sort((a, b) => a.MinSunAngle.CompareTo(b.MinSunAngle));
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
            return new Color(r / 255f, g / 255f, b / 255f, a / 255f);
        }
        internal static void DisposeAll()
        {
            for (int i = 0; i < AllTextures.Count; i++)
            {
                Texture2D t = AllTextures[i];
                if ((object)t != null && (UnityEngine.Object)t != null)
                {
                    UnityEngine.Object.Destroy(t);
                }
            }
            AllTextures.Clear();
            LightingBands.Clear();
            WaterBubbles = null;
            WaterFoam = null;
            BowWaveHeightMap = null;
            BowWaveNormal = null;
            BowWaveMask = null;
            BowWaveTanker = null;
            BowWaveTankerHeightMap = null;
            BowWaveTankerNormal = null;
            BowWaveTankerMask = null;
            BowWaveNuclearSubHeightMap = null;
            CetoPropwash = null;
            CetoHullwake = null;
            CetoHullwakeSmooth = null;
            CetoPropwashMask = null;
            WakeLacyModulator = null;
            SeamlessWaterFoamTile = null;
            Foam02Lace128 = null;
            Foam01 = null;
            Foam02 = null;
            MastWave = null;
            HeliHover = null;
            BlastAlphaCeto = null;
            BlastAlphaCetoNm = null;
            WaterCircleCeto = null;
            WaterCircleCetoNm = null;
            SplashCeto = null;
            WipeAlphaCeto = null;
            CameraRippleTexture = null;
            OceanOverlayFoamMask = null;
            OceanOverlayHeightMask = null;
            OceanOverlayNormalMask = null;
            Caustics = null;
            DeepOceanAlbedo = null;
            _initialized = false;
        }
    }
}