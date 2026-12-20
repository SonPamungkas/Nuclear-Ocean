using System;
using System.Runtime.CompilerServices;
using UnityEngine;
using NuclearOcean.NuclearOceanFoam;

namespace NuclearOcean
{
    
    
    
    
    
    
    
    
    
    internal sealed class CetoFftOcean
    {
        internal const int Size = 64;
        private const int SizeMask = Size - 1;
        private const int Passes = 6; 
        private const float Gravity = 9.818286f;
        private const float WaveKm = 370f;
        private const float WaveCm = 0.23f;
        private const float TwoPi = 6.28318530718f;

        
        private const float QueryMinErrorSq = 0.01f * 0.01f;
        private const int QueryMaxIterations = 3;

        
        
        
        
        
        
        private const float NuclearOceanGridScale = 0.025f;
        private const float NuclearOceanMetersPerUnit = 67.2f;
        internal const float CetoUnitToMeters = NuclearOceanGridScale * NuclearOceanMetersPerUnit; 

        private const float RawGrid0 = 1372f;
        private const float RawGrid1 = 392f;
        private const float RawGrid2 = 28f;
        private const float RawGrid3 = 4f;

        internal const float GridSize0 = RawGrid0 * CetoUnitToMeters; 
        internal const float GridSize1 = RawGrid1 * CetoUnitToMeters; 
        internal const float GridSize2 = RawGrid2 * CetoUnitToMeters; 
        internal const float GridSize3 = RawGrid3 * CetoUnitToMeters; 

        private const float InvGrid0 = 1f / GridSize0;
        private const float InvGrid1 = 1f / GridSize1;
        private const float InvGrid2 = 1f / GridSize2;
        private const float InvGrid3 = 1f / GridSize3;

        
        
        
        
        private const float NuclearOceanWaveAge = 0.50f;
        private const float NuclearOceanFoamAmount = 3.00f;
        private const float NuclearOceanFoamCoverage = 0.25f;
        private const float NuclearOceanFoamIntensity = 2.25f;
        private const float NuclearOceanWaveSpeed = 0.55f;
        private static readonly float[] CetoGridChoppyness = { 2.3f, 2.1f, 1.6f, 0.9f };

        private readonly float[] _spectrum01 = new float[Size * Size * 4];
        private readonly float[] _spectrum23 = new float[Size * Size * 4];
        private readonly float[] _wTable = new float[Size * Size * 4];

        
        private readonly float[] _bufA = new float[Size * Size * 4];
        private readonly float[] _bufB = new float[Size * Size * 4];
        private readonly float[] _hCacheA = new float[Size * Size * 2];
        private readonly float[] _hCacheB = new float[Size * Size * 2];

        
        
        private readonly float[] _disp0 = new float[Size * Size * 3];
        private readonly float[] _disp1 = new float[Size * Size * 3];
        private readonly float[] _disp2 = new float[Size * Size * 3];
        private readonly float[] _disp3 = new float[Size * Size * 3];
        
        private readonly float[] _slope0 = new float[Size * Size * 2];
        private readonly float[] _slope1 = new float[Size * Size * 2];
        private readonly float[] _slope2 = new float[Size * Size * 2];
        private readonly float[] _slope3 = new float[Size * Size * 2];
        
        private readonly float[] _vel0 = new float[Size * Size];
        private readonly float[] _vel1 = new float[Size * Size];
        
        private readonly float[] _foam0 = new float[Size * Size];
        private readonly float[] _foam1 = new float[Size * Size];
        private readonly float[] _foam2 = new float[Size * Size];
        private readonly float[] _foam3 = new float[Size * Size];
        private readonly float[] _foamScratch = new float[Size * Size];

        
        private readonly int[] _bitReverse = new int[Size];
        private readonly float[,] _cosTable = new float[Passes, Size];
        private readonly float[,] _sinTable = new float[Passes, Size];

        private readonly Color32[] _normalPixels2 = new Color32[Size * Size];
        private readonly Color32[] _normalPixels3 = new Color32[Size * Size];
        private int _normalUploadCounter;

        private float _builtWindSpeed = -1f;
        private float _builtWindDirRad = -999f;
        private float _builtWaveAge = -1f;
        private float _lastUpdateTime = -999f;
        private float _currentSeaState = 3f;
        private float _currentChoppyness = 0.85f;
        private float _currentHeightScale = 1f;
        private float _activeUnitToMeters = CetoUnitToMeters;
        private float _activeInvGrid0 = InvGrid0;
        private float _activeInvGrid1 = InvGrid1;
        private float _activeInvGrid2 = InvGrid2;
        private float _activeInvGrid3 = InvGrid3;
        private float _rmsH0;
        private float _rmsH1;
        private float _maxH0;
        private float _maxH1;
        private float _maxH2;

        
        internal float ActiveGridSize1 => RawGrid1 * _activeUnitToMeters;
        internal float ActiveGridSize2 => RawGrid2 * _activeUnitToMeters;

        
        internal float MaxDisplacementY => Mathf.Clamp(_maxH0 + _maxH1 + _maxH2, 0.75f, 40f * _activeUnitToMeters);

        internal CetoFftOcean()
        {
            BuildButterflyTables();
        }

        private void BuildButterflyTables()
        {
            for (int i = 0; i < Size; i++)
            {
                int rev = 0;
                int x = i;
                for (int b = 0; b < Passes; b++)
                {
                    rev = (rev << 1) | (x & 1);
                    x >>= 1;
                }
                _bitReverse[i] = rev;
            }

            for (int p = 0; p < Passes; p++)
            {
                int blockSize = 1 << (p + 1);
                int halfBlock = blockSize >> 1;
                for (int k = 0; k < Size; k++)
                {
                    int j = k & (blockSize - 1);
                    float angle = TwoPi * (j % halfBlock) / blockSize;
                    _cosTable[p, k] = Mathf.Cos(angle);
                    _sinTable[p, k] = Mathf.Sin(angle);
                }
            }
        }

        internal void Update(float simTime, float seaState, Vector2 windDirXZ, float heightScale)
        {
            
            float windSpeed = SeaStateToWindSpeed(seaState);
            float windDirRad = Mathf.Atan2(windDirXZ.y, windDirXZ.x);
            float waveAge = Mathf.Clamp(NuclearOceanPlugin.WaveAgeValue, 0.5f, 1.0f);
            float gridScale = Mathf.Clamp(NuclearOceanPlugin.GridScaleValue, 0.025f, 0.10f);
            _activeUnitToMeters = gridScale * NuclearOceanMetersPerUnit;
            _activeInvGrid0 = 1f / (RawGrid0 * _activeUnitToMeters);
            _activeInvGrid1 = 1f / (RawGrid1 * _activeUnitToMeters);
            _activeInvGrid2 = 1f / (RawGrid2 * _activeUnitToMeters);
            _activeInvGrid3 = 1f / (RawGrid3 * _activeUnitToMeters);

            bool spectrumRebuilt = false;
            if (Mathf.Abs(windSpeed - _builtWindSpeed) > 0.25f ||
                Mathf.Abs(waveAge - _builtWaveAge) > 0.01f ||
                Mathf.Abs(Mathf.DeltaAngle(windDirRad * Mathf.Rad2Deg, _builtWindDirRad * Mathf.Rad2Deg)) > 2.5f)
            {
                RebuildSpectrum(windSpeed, windDirRad, waveAge);
                _builtWindSpeed = windSpeed;
                _builtWindDirRad = windDirRad;
                _builtWaveAge = waveAge;
                spectrumRebuilt = true;
            }

            
            _currentSeaState = seaState;
            _currentChoppyness = Mathf.Lerp(0.42f, 0.78f, Mathf.Clamp01(seaState / 8f)) * Mathf.Clamp(NuclearOceanPlugin.ChoppynessValue, 0f, 1.2f);
            _currentHeightScale = Mathf.Clamp(heightScale, 0.1f, 2.5f);

            if (!spectrumRebuilt && Mathf.Abs(simTime - _lastUpdateTime) < 0.0005f)
            {
                return;
            }
            _lastUpdateTime = simTime;

            float waveSpeed = Mathf.Clamp(NuclearOceanPlugin.WaveSpeedValue, 0f, 10f);
            float cetoTime = simTime * waveSpeed;
            
            
            EvaluateGridPair(cetoTime, waveSpeed, _spectrum01, 0, RawGrid0, RawGrid1, _disp0, _disp1, _slope0, _slope1, _vel0, _vel1, _foam0, _foam1, computeVel: true, choppyScaleA: 1.0f, choppyScaleB: 1.0f);
            EvaluateGridPair(cetoTime, waveSpeed, _spectrum23, 2, RawGrid2, RawGrid3, _disp2, _disp3, _slope2, _slope3, null, null, _foam2, _foam3, computeVel: false, choppyScaleA: 1.0f, choppyScaleB: 1.0f);
        }

        internal static float SeaStateToWindSpeed(float seaState)
        {
            
            
            
            float ss = Mathf.Clamp(seaState, 0f, 12f);
            return ss <= 0.05f ? 0.5f : ss;
        }

        private void RebuildSpectrum(float windSpeed, float windDirRad, float waveAge)
        {
            
            float U10 = Mathf.Clamp(windSpeed, 0.8f, 30f);
            float kp = Gravity * (waveAge / U10) * (waveAge / U10);
            float cp = OmegaDispersion(kp) / Mathf.Max(kp, 1e-6f);
            float z0 = 3.7e-5f * (U10 * U10) / 9.81f * Mathf.Pow(U10 / Mathf.Max(cp, 0.01f), 0.9f);
            float uStar = 0.41f * U10 / Mathf.Max(Mathf.Log(10f / Mathf.Max(z0, 1e-7f)), 1f);
            float alphaP = 0.006f * Mathf.Sqrt(waveAge);
            float gamma = waveAge < 1f ? 1.7f : 1.7f + 6f * Mathf.Log(waveAge);
            float sigma = 0.08f * (1f + 4f / Mathf.Pow(waveAge, 3f));
            float sqSigma2 = sigma * sigma * 2f;
            float alpham = 0.01f * (uStar < WaveCm ? 1f + Mathf.Log(Mathf.Max(uStar / WaveCm, 1e-4f)) : 1f + 3f * Mathf.Log(Mathf.Max(uStar / WaveCm, 1e-4f)));
            float halfAlphaPCp = 0.5f * alphaP * cp;
            float halfAlphamCm = 0.5f * alpham * WaveCm;
            float log2_4 = Mathf.Log(2f) / 4f;
            float am = 0.13f * uStar / WaveCm;
            float sqrt10 = Mathf.Sqrt(10f);

            float[] gridSizes = { RawGrid0, RawGrid1, RawGrid2, RawGrid3 };
            
            float[] kMinBand =
            {
                Mathf.PI / RawGrid0,
                Mathf.PI * Size / RawGrid0,
                Mathf.PI * Size / RawGrid1,
                Mathf.PI * Size / RawGrid2
            };

            float cosWind = Mathf.Cos(windDirRad);
            float sinWind = Mathf.Sin(windDirRad);

            
            uint rngState = 0x5EA90EEAu;

            for (int y = 0; y < Size; y++)
            {
                float jIdx = y >= Size / 2 ? (y - Size) : y;
                for (int x = 0; x < Size; x++)
                {
                    float iIdx = x >= Size / 2 ? (x - Size) : x;
                    int cell = y * Size + x;

                    for (int g = 0; g < 4; g++)
                    {
                        float L = gridSizes[g];
                        float dk = TwoPi / L;
                        float kxRaw = iIdx * dk;
                        float kyRaw = jIdx * dk;
                        float kRaw = Mathf.Sqrt(kxRaw * kxRaw + kyRaw * kyRaw);
                        _wTable[cell * 4 + g] = OmegaDispersion(kRaw);

                        float sampleAmp = 0f;
                        if (Mathf.Abs(kxRaw) >= kMinBand[g] || Mathf.Abs(kyRaw) >= kMinBand[g])
                        {
                            
                            float kx = kxRaw * cosWind - kyRaw * sinWind;
                            float ky = kxRaw * sinWind + kyRaw * cosWind;
                            if (kx >= 0f && kRaw > 1e-6f)
                            {
                                float c = OmegaDispersion(kRaw) / kRaw;
                                float Lpm = Mathf.Exp(-1.25f * (kp / kRaw) * (kp / kRaw));
                                float sqrtRatio = Mathf.Sqrt(kRaw / kp) - 1f;
                                float p = Mathf.Exp(-1f / sqSigma2 * (sqrtRatio * sqrtRatio));
                                float jp = Mathf.Pow(gamma, p);
                                float Fp = Lpm * jp * Mathf.Exp(-waveAge / sqrt10 * sqrtRatio);
                                float Bl = halfAlphaPCp / c * Fp;

                                float kmRatio = kRaw / WaveKm - 1f;
                                float Fm = Mathf.Exp(-0.25f * kmRatio * kmRatio);
                                float Bh = halfAlphamCm / c * Fm * Lpm;

                                float delta = (float)Math.Tanh(log2_4 + 4f * Math.Pow(c / cp, 2.5) + am * Math.Pow(WaveCm / c, 2.5));
                                float phi = Mathf.Atan2(ky, kx);

                                Bl *= 2f;
                                Bh *= 2f;
                                
                                float dirBias = Mathf.Sqrt(Mathf.Max(kx / kRaw, 0f));
                                float S = (Bl + Bh) * (1f + delta * Mathf.Cos(2f * phi)) / (TwoPi * kRaw * kRaw * kRaw * kRaw) * dirBias;

                                if (S > 0f && !float.IsNaN(S) && !float.IsInfinity(S))
                                {
                                    
                                    sampleAmp = Mathf.Sqrt(S * 0.5f) * dk * 1.4142135f;
                                }
                            }
                        }

                        float phase = NextFloat01(ref rngState) * TwoPi;
                        float sr = sampleAmp * Mathf.Cos(phase);
                        float si = sampleAmp * Mathf.Sin(phase);

                        if (g < 2)
                        {
                            int idx = cell * 4 + g * 2;
                            _spectrum01[idx] = sr;
                            _spectrum01[idx + 1] = si;
                        }
                        else
                        {
                            int idx = cell * 4 + (g - 2) * 2;
                            _spectrum23[idx] = sr;
                            _spectrum23[idx + 1] = si;
                        }
                    }
                }
            }
        }

        private void EvaluateGridPair(
            float t,
            float waveSpeed,
            float[] specPair,
            int gridBase,
            float sizeA,
            float sizeB,
            float[] dispA,
            float[] dispB,
            float[] slopeA,
            float[] slopeB,
            float[] velA,
            float[] velB,
            float[] foamA,
            float[] foamB,
            bool computeVel,
            float choppyScaleA,
            float choppyScaleB)
        {
            float dkA = TwoPi / sizeA;
            float dkB = TwoPi / sizeB;

            
            
            bool doVel = computeVel && velA != null && velB != null;
            for (int y = 0; y < Size; y++)
            {
                int cy = (Size - y) & SizeMask;
                for (int x = 0; x < Size; x++)
                {
                    int cx = (Size - x) & SizeMask;
                    int i = y * Size + x;
                    int ci = cy * Size + cx;
                    int o = i * 4;
                    int hOff = i * 2;

                    
                    float wA = _wTable[i * 4 + gridBase];
                    float wtA = wA * t;
                    float cA = Mathf.Cos(wtA);
                    float sA = Mathf.Sin(wtA);
                    float a0r = specPair[o];
                    float a0i = specPair[o + 1];
                    float a1r = specPair[ci * 4];
                    float a1i = specPair[ci * 4 + 1];
                    
                    float hAr = (a0r + a1r) * cA - (a0i + a1i) * sA;
                    float hAi = (a0r - a1r) * sA + (a0i - a1i) * cA;
                    _hCacheA[hOff] = hAr;
                    _hCacheA[hOff + 1] = hAi;

                    
                    float wB = _wTable[i * 4 + gridBase + 1];
                    float wtB = wB * t;
                    float cB = Mathf.Cos(wtB);
                    float sB = Mathf.Sin(wtB);
                    float b0r = specPair[o + 2];
                    float b0i = specPair[o + 3];
                    float b1r = specPair[ci * 4 + 2];
                    float b1i = specPair[ci * 4 + 3];
                    float hBr = (b0r + b1r) * cB - (b0i + b1i) * sB;
                    float hBi = (b0r - b1r) * sB + (b0i - b1i) * cB;
                    _hCacheB[hOff] = hBr;
                    _hCacheB[hOff + 1] = hBi;

                    
                    _bufA[o] = hAr - hBi;
                    _bufA[o + 1] = hAi + hBr;

                    if (doVel)
                    {
                        
                        float vAr = (-(a0r + a1r) * sA - (a0i + a1i) * cA) * wA;
                        float vAi = ((a0r - a1r) * cA - (a0i - a1i) * sA) * wA;
                        float vBr = (-(b0r + b1r) * sB - (b0i + b1i) * cB) * wB;
                        float vBi = ((b0r - b1r) * cB - (b0i - b1i) * sB) * wB;
                        
                        _bufA[o + 2] = vAr - vBi;
                        _bufA[o + 3] = vAi + vBr;
                    }
                    else
                    {
                        _bufA[o + 2] = 0f;
                        _bufA[o + 3] = 0f;
                    }
                }
            }

            RunFft2D(_bufA, _bufB);
            float dispScaleY = _activeUnitToMeters * _currentHeightScale;
            float velScaleY = dispScaleY * waveSpeed; 
            for (int i = 0; i < Size * Size; i++)
            {
                int o = i * 4;
                dispA[i * 3 + 1] = _bufA[o] * dispScaleY;
                dispB[i * 3 + 1] = _bufA[o + 1] * dispScaleY;
                if (doVel)
                {
                    velA[i] = _bufA[o + 2] * velScaleY;
                    velB[i] = _bufA[o + 3] * velScaleY;
                }
            }

            
            for (int y = 0; y < Size; y++)
            {
                int kyIdx = y > Size / 2 ? y - Size : y;
                float kzA = kyIdx * dkA;
                float kzB = kyIdx * dkB;
                for (int x = 0; x < Size; x++)
                {
                    int kxIdx = x > Size / 2 ? x - Size : x;
                    float kxA = kxIdx * dkA;
                    float kxB = kxIdx * dkB;
                    int i = y * Size + x;
                    int hOff = i * 2;
                    int o = i * 4;

                    float hAr = _hCacheA[hOff], hAi = _hCacheA[hOff + 1];
                    float hBr = _hCacheB[hOff], hBi = _hCacheB[hOff + 1];

                    
                    _bufA[o] = -kxA * hAi - kzA * hAr;
                    _bufA[o + 1] = kxA * hAr - kzA * hAi;
                    _bufA[o + 2] = -kxB * hBi - kzB * hBr;
                    _bufA[o + 3] = kxB * hBr - kzB * hBi;
                }
            }
            RunFft2D(_bufA, _bufB);
            for (int i = 0; i < Size * Size; i++)
            {
                int o = i * 4;
                slopeA[i * 2] = _bufA[o] * _currentHeightScale;
                slopeA[i * 2 + 1] = _bufA[o + 1] * _currentHeightScale;
                slopeB[i * 2] = _bufA[o + 2] * _currentHeightScale;
                slopeB[i * 2 + 1] = _bufA[o + 3] * _currentHeightScale;
            }

            
            for (int y = 0; y < Size; y++)
            {
                int kyIdx = y > Size / 2 ? y - Size : y;
                float kzA = kyIdx * dkA;
                float kzB = kyIdx * dkB;
                for (int x = 0; x < Size; x++)
                {
                    int kxIdx = x > Size / 2 ? x - Size : x;
                    float kxA = kxIdx * dkA;
                    float kxB = kxIdx * dkB;
                    float kLenA = Mathf.Sqrt(kxA * kxA + kzA * kzA);
                    float kLenB = Mathf.Sqrt(kxB * kxB + kzB * kzB);
                    int i = y * Size + x;
                    int hOff = i * 2;
                    int o = i * 4;

                    if (kLenA > 1e-6f)
                    {
                        float invKA = 1f / kLenA;
                        float nxA = kxA * invKA, nzA = kzA * invKA;
                        float hAr = _hCacheA[hOff], hAi = _hCacheA[hOff + 1];
                        _bufA[o] = -nxA * hAi - nzA * hAr;
                        _bufA[o + 1] = nxA * hAr - nzA * hAi;
                    }
                    else { _bufA[o] = 0f; _bufA[o + 1] = 0f; }

                    if (kLenB > 1e-6f)
                    {
                        float invKB = 1f / kLenB;
                        float nxB = kxB * invKB, nzB = kzB * invKB;
                        float hBr = _hCacheB[hOff], hBi = _hCacheB[hOff + 1];
                        _bufA[o + 2] = -nxB * hBi - nzB * hBr;
                        _bufA[o + 3] = nxB * hBr - nzB * hBi;
                    }
                    else { _bufA[o + 2] = 0f; _bufA[o + 3] = 0f; }
                }
            }
            RunFft2D(_bufA, _bufB);

            float chopA = CetoGridChoppyness[gridBase & 3] * _currentChoppyness * choppyScaleA * _activeUnitToMeters * _currentHeightScale;
            float chopB = CetoGridChoppyness[(gridBase + 1) & 3] * _currentChoppyness * choppyScaleB * _activeUnitToMeters * _currentHeightScale;
            float sumSqA = 0f, sumSqB = 0f, maxAbsA = 0f, maxAbsB = 0f;
            for (int i = 0; i < Size * Size; i++)
            {
                int o = i * 4;
                dispA[i * 3] = _bufA[o] * chopA;
                dispA[i * 3 + 2] = _bufA[o + 1] * chopA;
                dispB[i * 3] = _bufA[o + 2] * chopB;
                dispB[i * 3 + 2] = _bufA[o + 3] * chopB;

                float hyA = dispA[i * 3 + 1];
                float hyB = dispB[i * 3 + 1];
                sumSqA += hyA * hyA;
                sumSqB += hyB * hyB;
                float ayA = hyA < 0f ? -hyA : hyA;
                float ayB = hyB < 0f ? -hyB : hyB;
                if (ayA > maxAbsA) maxAbsA = ayA;
                if (ayB > maxAbsB) maxAbsB = ayB;
            }

            float rmsA = Mathf.Sqrt(sumSqA / (Size * Size));
            float rmsB = Mathf.Sqrt(sumSqB / (Size * Size));
            if (gridBase == 0) { _rmsH0 = rmsA; _maxH0 = maxAbsA; _rmsH1 = rmsB; _maxH1 = maxAbsB; }
            else { _maxH2 = maxAbsA; }

            
            bool foamActiveA = rmsA >= 0.004f && _currentSeaState >= 0.25f;
            bool foamActiveB = rmsB >= 0.004f && _currentSeaState >= 0.25f;
            if (!foamActiveA && !foamActiveB)
            {
                for (int i = 0; i < Size * Size; i++)
                {
                    foamA[i] = NuclearOceanOceanFoamConstants.FoamCoverage;
                    foamB[i] = NuclearOceanOceanFoamConstants.FoamCoverage;
                }
                return;
            }

            float foamSmoothK = 0.0022f * Mathf.Clamp(NuclearOceanPlugin.FoamSmoothingValue, 1f, 6f) * 0.5f;
            for (int y = 0; y < Size; y++)
            {
                int kyIdx = y > Size / 2 ? y - Size : y;
                float kzA = kyIdx * dkA;
                float kzB = kyIdx * dkB;
                for (int x = 0; x < Size; x++)
                {
                    int kxIdx = x > Size / 2 ? x - Size : x;
                    float kxA = kxIdx * dkA;
                    float kxB = kxIdx * dkB;
                    float kLenA = Mathf.Sqrt(kxA * kxA + kzA * kzA);
                    float kLenB = Mathf.Sqrt(kxB * kxB + kzB * kzB);
                    int i = y * Size + x;
                    int hOff = i * 2;
                    int o = i * 4;

                    if (foamActiveA && kLenA > 1e-6f)
                    {
                        float invK = 1f / kLenA;
                        float smooth = Mathf.Exp(-(kLenA * kLenA) * foamSmoothK);
                        float mxx = -(kxA * kxA * invK) * smooth;
                        float mzz = -(kzA * kzA * invK) * smooth;
                        float hr = _hCacheA[hOff], hi = _hCacheA[hOff + 1];
                        
                        _bufA[o] = mxx * hr - mzz * hi;
                        _bufA[o + 1] = mxx * hi + mzz * hr;
                    }
                    else { _bufA[o] = 0f; _bufA[o + 1] = 0f; }

                    if (foamActiveB && kLenB > 1e-6f)
                    {
                        float invK = 1f / kLenB;
                        float smooth = Mathf.Exp(-(kLenB * kLenB) * foamSmoothK);
                        float mxx = -(kxB * kxB * invK) * smooth;
                        float mzz = -(kzB * kzB * invK) * smooth;
                        float hr = _hCacheB[hOff], hi = _hCacheB[hOff + 1];
                        _bufA[o + 2] = mxx * hr - mzz * hi;
                        _bufA[o + 3] = mxx * hi + mzz * hr;
                    }
                    else { _bufA[o + 2] = 0f; _bufA[o + 3] = 0f; }
                }
            }
            RunFft2D(_bufA, _bufB);

            float inv2CellA = chopA > 1e-5f ? (Size / (2f * (TwoPi / dkA))) / chopA : 0f;
            float inv2CellB = chopB > 1e-5f ? (Size / (2f * (TwoPi / dkB))) / chopB : 0f;
            float hScale = _currentHeightScale;

            for (int y = 0; y < Size; y++)
            {
                int yp = (y + 1) & SizeMask;
                int ym = (y - 1) & SizeMask;
                for (int x = 0; x < Size; x++)
                {
                    int xp = (x + 1) & SizeMask;
                    int xm = (x - 1) & SizeMask;
                    int idx = y * Size + x;
                    int o = idx * 4;
                    int iXp = (y * Size + xp) * 3;
                    int iXm = (y * Size + xm) * 3;
                    int iYp = (yp * Size + x) * 3;
                    int iYm = (ym * Size + x) * 3;

                    if (foamActiveA)
                    {
                        float dDxdX = _bufA[o] * hScale;
                        float dDzdZ = _bufA[o + 1] * hScale;
                        float dDxdZ = 0.5f * ((dispA[iYp] - dispA[iYm]) + (dispA[iXp + 2] - dispA[iXm + 2])) * inv2CellA * hScale;
                        foamA[idx] = CetoFoamCopy.EvaluateSignedJacobian(gridBase, dDxdX, dDzdZ, dDxdZ);
                    }
                    else
                    {
                        foamA[idx] = NuclearOceanOceanFoamConstants.FoamCoverage;
                    }

                    if (foamActiveB)
                    {
                        float dDxdX = _bufA[o + 2] * hScale;
                        float dDzdZ = _bufA[o + 3] * hScale;
                        float dDxdZ = 0.5f * ((dispB[iYp] - dispB[iYm]) + (dispB[iXp + 2] - dispB[iXm + 2])) * inv2CellB * hScale;
                        foamB[idx] = CetoFoamCopy.EvaluateSignedJacobian(gridBase + 1, dDxdX, dDzdZ, dDxdZ);
                    }
                    else
                    {
                        foamB[idx] = NuclearOceanOceanFoamConstants.FoamCoverage;
                    }
                }
            }
        }

        private static float SmoothStep(float edge0, float edge1, float x)
        {
            float t = Mathf.Clamp01((x - edge0) / Mathf.Max(edge1 - edge0, 1e-5f));
            return t * t * (3f - 2f * t);
        }

        private void RunFft2D(float[] data, float[] scratch)
        {
            
            for (int y = 0; y < Size; y++)
            {
                int rowOff = y * Size;
                for (int x = 0; x < Size; x++)
                {
                    int src = (rowOff + _bitReverse[x]) * 4;
                    int dst = (rowOff + x) * 4;
                    scratch[dst] = data[src];
                    scratch[dst + 1] = data[src + 1];
                    scratch[dst + 2] = data[src + 2];
                    scratch[dst + 3] = data[src + 3];
                }
                Fft1DInPlace(scratch, rowOff, 1);
            }

            
            for (int x = 0; x < Size; x++)
            {
                for (int y = 0; y < Size; y++)
                {
                    int src = (_bitReverse[y] * Size + x) * 4;
                    int dst = (y * Size + x) * 4;
                    data[dst] = scratch[src];
                    data[dst + 1] = scratch[src + 1];
                    data[dst + 2] = scratch[src + 2];
                    data[dst + 3] = scratch[src + 3];
                }
                Fft1DInPlace(data, x, Size);
            }
        }

        private void Fft1DInPlace(float[] buf, int startIdx, int stride)
        {
            for (int p = 0; p < Passes; p++)
            {
                int blockSize = 1 << (p + 1);
                int halfBlock = blockSize >> 1;
                for (int b = 0; b < Size; b += blockSize)
                {
                    for (int j = 0; j < halfBlock; j++)
                    {
                        float wr = _cosTable[p, j];
                        float wi = _sinTable[p, j];

                        int i0 = (startIdx + (b + j) * stride) * 4;
                        int i1 = (startIdx + (b + j + halfBlock) * stride) * 4;

                        
                        float tr0 = buf[i1] * wr - buf[i1 + 1] * wi;
                        float ti0 = buf[i1] * wi + buf[i1 + 1] * wr;
                        float ur0 = buf[i0];
                        float ui0 = buf[i0 + 1];
                        buf[i0] = ur0 + tr0;
                        buf[i0 + 1] = ui0 + ti0;
                        buf[i1] = ur0 - tr0;
                        buf[i1 + 1] = ui0 - ti0;

                        
                        float tr1 = buf[i1 + 2] * wr - buf[i1 + 3] * wi;
                        float ti1 = buf[i1 + 2] * wi + buf[i1 + 3] * wr;
                        float ur1 = buf[i0 + 2];
                        float ui1 = buf[i0 + 3];
                        buf[i0 + 2] = ur1 + tr1;
                        buf[i0 + 3] = ui1 + ti1;
                        buf[i1 + 2] = ur1 - tr1;
                        buf[i1 + 3] = ui1 - ti1;
                    }
                }
            }
        }

        
        
        
        
        
        private void SolveChoppyUV(float gx, float gz, out float qx, out float qz, out float h0, out float h1)
        {
            float dispX = gx;
            float dispZ = gz;
            qx = gx;
            qz = gz;
            h0 = 0f;
            h1 = 0f;

            int iter = 0;
            float errSq;
            do
            {
                qx += gx - dispX;
                qz += gz - dispZ;

                SampleBilinear3(_disp0, qx * _activeInvGrid0, qz * _activeInvGrid0, out float dx0, out h0, out float dz0);
                SampleBilinear3(_disp1, qx * _activeInvGrid1, qz * _activeInvGrid1, out float dx1, out h1, out float dz1);

                dispX = qx + dx0 + dx1;
                dispZ = qz + dz0 + dz1;
                iter++;

                float ex = gx - dispX;
                float ez = gz - dispZ;
                errSq = ex * ex + ez * ez;
            }
            while (errSq > QueryMinErrorSq && iter <= QueryMaxIterations);
        }

        internal void SamplePhysics(float gx, float gz, out float height, out float slopeX, out float slopeZ, out float velY)
        {
            SolveChoppyUV(gx, gz, out float qx, out float qz, out float h0, out float h1);
            float u0 = qx * _activeInvGrid0;
            float v0 = qz * _activeInvGrid0;
            float u1 = qx * _activeInvGrid1;
            float v1 = qz * _activeInvGrid1;
            SampleBilinear2(_slope0, u0, v0, out float sx0, out float sz0);
            SampleBilinear2(_slope1, u1, v1, out float sx1, out float sz1);
            float v0y = SampleBilinear1(_vel0, u0, v0);
            float v1y = SampleBilinear1(_vel1, u1, v1);

            height = Mathf.Clamp(h0 + h1, -40f, 40f);
            slopeX = sx0 + sx1;
            slopeZ = sz0 + sz1;
            velY = v0y + v1y;
        }

        
        
        
        
        
        
        internal void SamplePhysicsFiltered(float gx, float gz, float chopWeight, out float height, out float velY)
        {
            SolveChoppyUV(gx, gz, out float qx, out float qz, out float h0, out float h1);
            float v0 = SampleBilinear1(_vel0, qx * _activeInvGrid0, qz * _activeInvGrid0);
            float v1 = SampleBilinear1(_vel1, qx * _activeInvGrid1, qz * _activeInvGrid1);

            
            float g1Weight = Mathf.Lerp(0.65f, 1.00f, Mathf.Clamp01(chopWeight));
            height = Mathf.Clamp(h0 + h1 * g1Weight, -40f, 40f);
            velY = v0 + v1 * g1Weight;
        }

        
        
        
        
        
        internal void SampleShipFootprintFast(
            float gx, float gz, float patchSpan, float chopWeight,
            out float height, out float slopeX, out float slopeZ, out float velY)
        {
            SolveChoppyUV(gx, gz, out float qx, out float qz, out float h0C, out float h1C);
            float g1Weight = Mathf.Lerp(0.65f, 1.00f, Mathf.Clamp01(chopWeight));
            float hC = h0C + h1C * g1Weight;

            float u0 = qx * _activeInvGrid0;
            float v0 = qz * _activeInvGrid0;
            float u1 = qx * _activeInvGrid1;
            float v1 = qz * _activeInvGrid1;

            float du0 = patchSpan * _activeInvGrid0;
            float du1 = patchSpan * _activeInvGrid1;

            float hE = SampleDispY(_disp0, u0 + du0, v0) + SampleDispY(_disp1, u1 + du1, v1) * g1Weight;
            float hW = SampleDispY(_disp0, u0 - du0, v0) + SampleDispY(_disp1, u1 - du1, v1) * g1Weight;
            float hN = SampleDispY(_disp0, u0, v0 + du0) + SampleDispY(_disp1, u1, v1 + du1) * g1Weight;
            float hS = SampleDispY(_disp0, u0, v0 - du0) + SampleDispY(_disp1, u1, v1 - du1) * g1Weight;

            SampleSlopeAndVel(_slope0, _vel0, u0, v0, out float sx0, out float sz0, out float v0y);
            SampleSlopeAndVel(_slope1, _vel1, u1, v1, out float sx1, out float sz1, out float v1y);

            height = Mathf.Clamp(hC * 0.44f + (hE + hW + hN + hS) * 0.14f, -40f, 40f);
            slopeX = sx0 + sx1 * g1Weight;
            slopeZ = sz0 + sz1 * g1Weight;
            velY = v0y + v1y * g1Weight;
        }

        internal float SampleHeightOnly(float gx, float gz)
        {
            SolveChoppyUV(gx, gz, out _, out _, out float h0, out float h1);
            return Mathf.Clamp(h0 + h1, -40f, 40f);
        }

        internal void SampleVisual(
            float gx, float gz, float distFromCam, float shadowDist,
            out float dx, out float dy, out float dz,
            out float slopeX, out float slopeZ,
            out float foam)
        {
            
            SampleGridAll(_disp0, _slope0, _foam0, gx * _activeInvGrid0, gz * _activeInvGrid0,
                out float dx0, out float dy0, out float dz0, out float sx0, out float sz0, out float j0);
            SampleGridAll(_disp1, _slope1, _foam1, gx * _activeInvGrid1, gz * _activeInvGrid1,
                out float dx1, out float dy1, out float dz1, out float sx1, out float sz1, out float j1);

            dx = dx0 + dx1;
            dy = dy0 + dy1;
            dz = dz0 + dz1;
            slopeX = sx0 + sx1;
            slopeZ = sz0 + sz1;

            float j2 = 0f;
            float j3 = 0f;

            
            float fade2 = distFromCam <= shadowDist ? 1f : (1f - (distFromCam - shadowDist) / Mathf.Max(shadowDist, 500f));
            if (fade2 > 0.005f)
            {
                SampleGridAll(_disp2, _slope2, _foam2, gx * _activeInvGrid2, gz * _activeInvGrid2,
                    out float dx2, out float dy2, out float dz2, out float sx2, out float sz2, out float jf2);
                j2 = jf2 * fade2;
                dx += dx2 * fade2;
                dy += dy2 * fade2;
                dz += dz2 * fade2;
                float sf2 = fade2 * 0.72f;
                slopeX += sx2 * sf2;
                slopeZ += sz2 * sf2;
            }

            
            float fade3 = distFromCam <= shadowDist ? 1f : (1f - (distFromCam - shadowDist) / Mathf.Max(shadowDist * 0.5f, 300f));
            if (fade3 > 0.005f)
            {
                SampleGridAll(_disp3, _slope3, _foam3, gx * _activeInvGrid3, gz * _activeInvGrid3,
                    out float dx3, out float dy3, out float dz3, out float sx3, out float sz3, out float jf3);
                j3 = jf3 * fade3;
                dx += dx3 * fade3;
                dy += dy3 * fade3;
                dz += dz3 * fade3;
                float sf3 = fade3 * 0.52f;
                slopeX += sx3 * sf3;
                slopeZ += sz3 * sf3;
            }

            
            
            float nyquist3 = Mathf.Clamp01(1f - (distFromCam - 45f) * (1f / 140f));
            float nyquist2 = Mathf.Clamp01(1f - (distFromCam - 220f) * (1f / 680f));
            foam = CetoFoamCopy.CombineSignedGrids(j0, j1, j2 * nyquist2, j3 * nyquist3);
        }

        
        
        
        
        
        internal float EvaluateAltitudeSnowlineFoam(float shipWaveRaise, float shipWavePeak)
        {
            if (shipWaveRaise <= 0.03f)
            {
                return 0f;
            }

            float peak = shipWavePeak > 0.85f ? shipWavePeak : 0.85f;
            float normH = shipWaveRaise / peak;

            
            float baseIn = SmoothStep(0.04f, 0.22f, normH);
            float peakTaper = 1f - SmoothStep(0.28f, 1.05f, normH) * 0.82f;
            return baseIn * peakTaper * 0.78f;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void SampleGridAll(
            float[] disp, float[] slope, float[] foam,
            float u, float v,
            out float dx, out float dy, out float dz,
            out float sx, out float sz, out float jf)
        {
            float fx = u * Size;
            int ix = (int)fx;
            if (fx < ix) ix--;
            float fz = v * Size;
            int iz = (int)fz;
            if (fz < iz) iz--;
            int x0 = ix & SizeMask;
            int z0 = iz & SizeMask;
            int x1 = (x0 + 1) & SizeMask;
            int z1 = (z0 + 1) & SizeMask;
            float tx = fx - ix;
            float tz = fz - iz;
            float omx = 1f - tx;
            float omz = 1f - tz;

            float w00 = omx * omz;
            float w10 = tx * omz;
            float w01 = omx * tz;
            float w11 = tx * tz;

            int r0 = z0 << 6;
            int r1 = z1 << 6;
            int p00 = r0 + x0;
            int p10 = r0 + x1;
            int p01 = r1 + x0;
            int p11 = r1 + x1;

            int d00 = p00 * 3;
            int d10 = p10 * 3;
            int d01 = p01 * 3;
            int d11 = p11 * 3;
            dx = disp[d00] * w00 + disp[d10] * w10 + disp[d01] * w01 + disp[d11] * w11;
            dy = disp[d00 + 1] * w00 + disp[d10 + 1] * w10 + disp[d01 + 1] * w01 + disp[d11 + 1] * w11;
            dz = disp[d00 + 2] * w00 + disp[d10 + 2] * w10 + disp[d01 + 2] * w01 + disp[d11 + 2] * w11;

            int s00 = p00 << 1;
            int s10 = p10 << 1;
            int s01 = p01 << 1;
            int s11 = p11 << 1;
            sx = slope[s00] * w00 + slope[s10] * w10 + slope[s01] * w01 + slope[s11] * w11;
            sz = slope[s00 + 1] * w00 + slope[s10 + 1] * w10 + slope[s01 + 1] * w01 + slope[s11 + 1] * w11;

            jf = foam[p00] * w00 + foam[p10] * w10 + foam[p01] * w01 + foam[p11] * w11;
        }

        
        
        
        
        internal void UploadNormalMaps(Texture2D chopNormalTex, Texture2D capillaryNormalTex, float normalStrength)
        {
            int phase = _normalUploadCounter++;
            if ((phase & 1) == 0)
            {
                if ((object)chopNormalTex != null && (UnityEngine.Object)chopNormalTex != null)
                {
                    FillNormalPixels(_slope2, _normalPixels2, normalStrength * 1.15f);
                    chopNormalTex.SetPixels32(_normalPixels2);
                    chopNormalTex.Apply(updateMipmaps: true, makeNoLongerReadable: false);
                }
            }
            else
            {
                if ((object)capillaryNormalTex != null && (UnityEngine.Object)capillaryNormalTex != null)
                {
                    FillNormalPixels(_slope3, _normalPixels3, normalStrength * 0.95f);
                    capillaryNormalTex.SetPixels32(_normalPixels3);
                    capillaryNormalTex.Apply(updateMipmaps: true, makeNoLongerReadable: false);
                }
            }
        }

        private static void FillNormalPixels(float[] slopes, Color32[] pixels, float strength)
        {
            for (int i = 0; i < Size * Size; i++)
            {
                float sx = slopes[i * 2] * strength;
                float sz = slopes[i * 2 + 1] * strength;
                float nx = -sx;
                float ny = -sz;
                float invLen = 1f / Mathf.Sqrt(nx * nx + ny * ny + 1f);
                nx *= invLen;
                ny *= invLen;
                float nz = invLen;

                int r = (int)((nx * 0.5f + 0.5f) * 255f + 0.5f);
                if (r < 0) r = 0; else if (r > 255) r = 255;
                int g = (int)((ny * 0.5f + 0.5f) * 255f + 0.5f);
                if (g < 0) g = 0; else if (g > 255) g = 255;
                int b = (int)((nz * 0.5f + 0.5f) * 255f + 0.5f);
                if (b < 0) b = 0; else if (b > 255) b = 255;
                pixels[i] = new Color32((byte)r, (byte)g, (byte)b, 255);
            }
        }

        private static float OmegaDispersion(float k)
        {
            return Mathf.Sqrt(Gravity * k * (1f + (k * k) / (WaveKm * WaveKm)));
        }

        private static float NextFloat01(ref uint state)
        {
            state ^= state << 13;
            state ^= state >> 17;
            state ^= state << 5;
            return (state & 0x00FFFFFFu) * (1f / 16777216f);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static float SampleDispY(float[] disp, float u, float v)
        {
            float fx = u * Size;
            int ix = (int)fx;
            if (fx < ix) ix--;
            float fz = v * Size;
            int iz = (int)fz;
            if (fz < iz) iz--;
            int x0 = ix & SizeMask;
            int z0 = iz & SizeMask;
            int x1 = (x0 + 1) & SizeMask;
            int z1 = (z0 + 1) & SizeMask;
            float tx = fx - ix;
            float tz = fz - iz;
            float omx = 1f - tx;
            float omz = 1f - tz;

            int r0 = z0 << 6;
            int r1 = z1 << 6;
            return disp[(r0 + x0) * 3 + 1] * (omx * omz)
                 + disp[(r0 + x1) * 3 + 1] * (tx * omz)
                 + disp[(r1 + x0) * 3 + 1] * (omx * tz)
                 + disp[(r1 + x1) * 3 + 1] * (tx * tz);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void SampleSlopeAndVel(
            float[] slope, float[] vel, float u, float v,
            out float sx, out float sz, out float vy)
        {
            float fx = u * Size;
            int ix = (int)fx;
            if (fx < ix) ix--;
            float fz = v * Size;
            int iz = (int)fz;
            if (fz < iz) iz--;
            int x0 = ix & SizeMask;
            int z0 = iz & SizeMask;
            int x1 = (x0 + 1) & SizeMask;
            int z1 = (z0 + 1) & SizeMask;
            float tx = fx - ix;
            float tz = fz - iz;
            float omx = 1f - tx;
            float omz = 1f - tz;

            float w00 = omx * omz;
            float w10 = tx * omz;
            float w01 = omx * tz;
            float w11 = tx * tz;

            int p00 = (z0 << 6) + x0;
            int p10 = (z0 << 6) + x1;
            int p01 = (z1 << 6) + x0;
            int p11 = (z1 << 6) + x1;

            int s00 = p00 << 1;
            int s10 = p10 << 1;
            int s01 = p01 << 1;
            int s11 = p11 << 1;
            sx = slope[s00] * w00 + slope[s10] * w10 + slope[s01] * w01 + slope[s11] * w11;
            sz = slope[s00 + 1] * w00 + slope[s10 + 1] * w10 + slope[s01 + 1] * w01 + slope[s11 + 1] * w11;
            vy = vel[p00] * w00 + vel[p10] * w10 + vel[p01] * w01 + vel[p11] * w11;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void SampleBilinear3(float[] grid, float u, float v, out float rx, out float ry, out float rz)
        {
            float fx = u * Size;
            int ix = (int)fx;
            if (fx < ix) ix--;
            float fz = v * Size;
            int iz = (int)fz;
            if (fz < iz) iz--;
            int x0 = ix & SizeMask;
            int z0 = iz & SizeMask;
            int x1 = (x0 + 1) & SizeMask;
            int z1 = (z0 + 1) & SizeMask;
            float tx = fx - ix;
            float tz = fz - iz;
            float omx = 1f - tx;
            float omz = 1f - tz;

            int r0 = z0 << 6;
            int r1 = z1 << 6;
            int i00 = (r0 + x0) * 3;
            int i10 = (r0 + x1) * 3;
            int i01 = (r1 + x0) * 3;
            int i11 = (r1 + x1) * 3;

            float w00 = omx * omz;
            float w10 = tx * omz;
            float w01 = omx * tz;
            float w11 = tx * tz;

            rx = grid[i00] * w00 + grid[i10] * w10 + grid[i01] * w01 + grid[i11] * w11;
            ry = grid[i00 + 1] * w00 + grid[i10 + 1] * w10 + grid[i01 + 1] * w01 + grid[i11 + 1] * w11;
            rz = grid[i00 + 2] * w00 + grid[i10 + 2] * w10 + grid[i01 + 2] * w01 + grid[i11 + 2] * w11;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void SampleBilinear2(float[] grid, float u, float v, out float rx, out float ry)
        {
            float fx = u * Size;
            int ix = (int)fx;
            if (fx < ix) ix--;
            float fz = v * Size;
            int iz = (int)fz;
            if (fz < iz) iz--;
            int x0 = ix & SizeMask;
            int z0 = iz & SizeMask;
            int x1 = (x0 + 1) & SizeMask;
            int z1 = (z0 + 1) & SizeMask;
            float tx = fx - ix;
            float tz = fz - iz;
            float omx = 1f - tx;
            float omz = 1f - tz;

            int r0 = z0 << 6;
            int r1 = z1 << 6;
            int i00 = (r0 + x0) << 1;
            int i10 = (r0 + x1) << 1;
            int i01 = (r1 + x0) << 1;
            int i11 = (r1 + x1) << 1;

            float w00 = omx * omz;
            float w10 = tx * omz;
            float w01 = omx * tz;
            float w11 = tx * tz;

            rx = grid[i00] * w00 + grid[i10] * w10 + grid[i01] * w01 + grid[i11] * w11;
            ry = grid[i00 + 1] * w00 + grid[i10 + 1] * w10 + grid[i01 + 1] * w01 + grid[i11 + 1] * w11;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static float SampleBilinear1(float[] grid, float u, float v)
        {
            float fx = u * Size;
            int ix = (int)fx;
            if (fx < ix) ix--;
            float fz = v * Size;
            int iz = (int)fz;
            if (fz < iz) iz--;
            int x0 = ix & SizeMask;
            int z0 = iz & SizeMask;
            int x1 = (x0 + 1) & SizeMask;
            int z1 = (z0 + 1) & SizeMask;
            float tx = fx - ix;
            float tz = fz - iz;
            float omx = 1f - tx;
            float omz = 1f - tz;

            int r0 = z0 << 6;
            int r1 = z1 << 6;
            return grid[r0 + x0] * (omx * omz)
                 + grid[r0 + x1] * (tx * omz)
                 + grid[r1 + x0] * (omx * tz)
                 + grid[r1 + x1] * (tx * tz);
        }
    }
}
