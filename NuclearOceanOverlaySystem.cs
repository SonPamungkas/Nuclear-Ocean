using System.Collections.Generic;
using UnityEngine;
namespace NuclearOcean
{
    internal static class NuclearOceanOverlaySystem
    {
        private const float RingGrowthExponent = 0.4f;
        private const float RingCenter = 0.80f;
        private const float RingSigma = 0.06f;
        private const float TroughCenter = 0.66f;
        private const float TroughSigma = 0.08f;
        private const float TroughDepthRatio = 0.60f;
        internal const int MaxExplosions = 32;
        private const int MaxWakeNodes = 512;
        private const int MaxDownwash = 64;
        private const float DownwashDuration = 5.5f;
        private const int MaxSplashes = 48;
        internal struct ExplosionRing
        {
            public bool Active;
            public float GlobalX;
            public float GlobalZ;
            public float SpawnTime;
            public float Duration;
            public float MaxRadius;
            public float PeakHeight;
            public float PeakFoam;
            public bool IsDirectional;
            public bool IsTsunami;
            public float DirX;
            public float DirZ;
            public float WaveSpeed;
            public float PhaseK;
            public float CurRadius;
            public float CurHeight;
            public float CurFoam;
            public float NormAge;
        }
        internal struct DownwashStamp
        {
            public bool Active;
            public bool IsSupersonic;
            public int SourceId;
            public float GlobalX;
            public float GlobalZ;
            public float Radius;
            public float Strength;
            public float LastSeenTime;
        }
        internal struct WakeTrailNode
        {
            public bool Active;
            public bool IsPropwash;
            public byte Variant;
            public float GlobalX;
            public float GlobalZ;
            public float FwdX;
            public float FwdZ;
            public float RightX;
            public float RightZ;
            public float SpawnTime;
            public float Duration;
            public float BaseRadius;
            public float ExpansionRate;
            public float PeakAlpha;
            public float DriftX;
            public float DriftZ;
            public float CurX;
            public float CurZ;
            public float CurRadius;
            public float InvRadius;
            public float CurAlpha;
        }
        internal struct SplashRing
        {
            public bool Active;
            public float GlobalX;
            public float GlobalZ;
            public float SpawnTime;
            public float Duration;
            public float MaxRadius;
            public float PeakHeight;
            public float PeakFoam;
            public float CurRadius;
            public float CurHeight;
            public float CurFoam;
            public float NormAge;
        }
        private static readonly float[] WakeCurveT = { 0f, 0.066f, 0.11f, 0.14f, 0.16f, 0.19f, 0.25f, 0.27f, 0.34f, 0.42f, 0.55f, 0.70f, 1.0f };
        private static readonly float[] WakeCurveV = { 0f, 0.80f,  0.95f, 0.90f, 0.80f, 0.60f, 0.27f, 0.22f, 0.16f, 0.12f, 0.09f, 0.06f, 0.0f };
        private static readonly ExplosionRing[] Explosions = new ExplosionRing[MaxExplosions];
        private static readonly WakeTrailNode[] WakeNodes = new WakeTrailNode[MaxWakeNodes];
        private static readonly DownwashStamp[] Downwashes = new DownwashStamp[MaxDownwash];
        private static readonly SplashRing[] Splashes = new SplashRing[MaxSplashes];
        private static int _explosionCursor;
        private static int _wakeCursor;
        private static int _splashCursor;
        private static int _activeExplosions;
        private static int _activeWakes;
        private static int _activeDownwash;
        private static int _activeSplashes;
        private static float _simTime;
        private static float _maxActiveWaveHeight;
        private static float _nextTsunamiDamageTime;
        private static readonly List<Unit> TsunamiUnitBuf = new List<Unit>(128);
        private static readonly Collider[] TsunamiSceneryCols = new Collider[256];
        private static int _tsunamiScanPhase;
        internal static int ActiveExplosionCount => _activeExplosions;
        internal static int ActiveWakeCount => _activeWakes;
        internal static int ActiveDownwashCount => _activeDownwash;
        internal static int ActiveSplashCount => _activeSplashes;
        internal static float MaxActiveWaveHeight => _maxActiveWaveHeight;
        internal static void Clear()
        {
            for (int i = 0; i < MaxExplosions; i++) Explosions[i].Active = false;
            for (int i = 0; i < MaxWakeNodes; i++) WakeNodes[i].Active = false;
            for (int i = 0; i < MaxDownwash; i++) Downwashes[i].Active = false;
            for (int i = 0; i < MaxSplashes; i++) Splashes[i].Active = false;
            _activeExplosions = 0;
            _activeWakes = 0;
            _activeDownwash = 0;
            _activeSplashes = 0;
            _explosionCursor = 0;
            _wakeCursor = 0;
            _splashCursor = 0;
            _maxActiveWaveHeight = 0f;
            _simTime = 0f;
            _nextTsunamiDamageTime = 0f;
        }
        internal static void Update(float simTime)
        {
            _simTime = simTime;
            int expCount = 0;
            float maxWaveH = 0f;
            for (int i = 0; i < MaxExplosions; i++)
            {
                if (!Explosions[i].Active) continue;
                float age = simTime - Explosions[i].SpawnTime;
                if (age < 0f || age >= Explosions[i].Duration)
                {
                    Explosions[i].Active = false;
                    continue;
                }
                float norm = age / Explosions[i].Duration;
                Explosions[i].NormAge = norm;
                float oneMinus = 1f - norm;
                if (Explosions[i].IsTsunami)
                {
                    Explosions[i].CurRadius = 35f + age * Explosions[i].WaveSpeed;
                    float env = Mathf.Pow(oneMinus, 0.72f);
                    Explosions[i].CurHeight = Explosions[i].PeakHeight * env;
                    Explosions[i].CurFoam = Explosions[i].PeakFoam * Mathf.Pow(oneMinus, 0.55f);
                }
                else
                {
                    Explosions[i].CurRadius = Explosions[i].MaxRadius * Mathf.Pow(Mathf.Max(norm, 0.002f), RingGrowthExponent);
                    Explosions[i].CurHeight = Explosions[i].PeakHeight * (oneMinus * oneMinus);
                    Explosions[i].CurFoam = Explosions[i].PeakFoam * oneMinus;
                }
                if (Explosions[i].CurHeight > maxWaveH) maxWaveH = Explosions[i].CurHeight;
                expCount++;
            }
            _activeExplosions = expCount;
            _maxActiveWaveHeight = maxWaveH;
            if (maxWaveH >= 3.0f && simTime >= _nextTsunamiDamageTime)
            {
                _nextTsunamiDamageTime = simTime + 0.25f;
                StepTsunamiInfrastructureDamage();
            }
            int wakeCount = 0;
            for (int i = 0; i < MaxWakeNodes; i++)
            {
                if (!WakeNodes[i].Active) continue;
                float age = simTime - WakeNodes[i].SpawnTime;
                if (age < 0f || age >= WakeNodes[i].Duration)
                {
                    WakeNodes[i].Active = false;
                    continue;
                }
                float norm = age / WakeNodes[i].Duration;
                float r = WakeNodes[i].BaseRadius + age * WakeNodes[i].ExpansionRate;
                WakeNodes[i].CurX = WakeNodes[i].GlobalX + WakeNodes[i].DriftX * age;
                WakeNodes[i].CurZ = WakeNodes[i].GlobalZ + WakeNodes[i].DriftZ * age;
                WakeNodes[i].CurRadius = r;
                WakeNodes[i].InvRadius = 1f / Mathf.Max(r, 1f);
                WakeNodes[i].CurAlpha = WakeNodes[i].PeakAlpha * EvaluateVesselWakeCurve(norm);
                wakeCount++;
            }
            _activeWakes = wakeCount;
            int dwCount = 0;
            for (int i = 0; i < MaxDownwash; i++)
            {
                if (!Downwashes[i].Active) continue;
                if (simTime - Downwashes[i].LastSeenTime > DownwashDuration)
                {
                    Downwashes[i].Active = false;
                    continue;
                }
                dwCount++;
            }
            _activeDownwash = dwCount;
            int spCount = 0;
            for (int i = 0; i < MaxSplashes; i++)
            {
                if (!Splashes[i].Active) continue;
                float age = simTime - Splashes[i].SpawnTime;
                if (age < 0f || age >= Splashes[i].Duration)
                {
                    Splashes[i].Active = false;
                    continue;
                }
                float norm = age / Splashes[i].Duration;
                Splashes[i].NormAge = norm;
                Splashes[i].CurRadius = Splashes[i].MaxRadius * Mathf.Pow(Mathf.Max(norm, 0.005f), 0.55f);
                float env = Mathf.Pow(1f - norm, 1.4f);
                Splashes[i].CurHeight = Splashes[i].PeakHeight * env;
                Splashes[i].CurFoam = Splashes[i].PeakFoam * Mathf.Pow(1f - norm, 1.1f);
                spCount++;
            }
            _activeSplashes = spCount;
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
        private static bool IsExplosiveBuilding(Unit unit)
        {
            return unit.GetComponentInChildren<FuelTank>(true) != null
                || unit.GetComponentInChildren<Refueler>(true) != null
                || unit.GetComponentInChildren<WarheadStorage>(true) != null
                || unit.GetComponentInChildren<Rearmer>(true) != null;
        }
        private static void StepTsunamiInfrastructureDamage()
        {
            if (!NuclearOceanPlugin.IsTsunamiEnabled)
            {
                return;
            }
            const float lethalInundationMeters = 2.0f;
            bool unlimited = NuclearOceanPlugin.IsUnlimitedTsunamiDestruction;
            int maxKillsPerStep = unlimited ? int.MaxValue : 5;
            int maxSceneryKillsPerStep = unlimited ? int.MaxValue : 12;
            int killedThisStep = 0;
            int sceneryKilled = 0;
            float seaY = Datum.LocalSeaY;
            Vector3 datumOrigin = Datum.originPosition;
            int scanPhase = _tsunamiScanPhase++;
            for (int i = 0; i < MaxExplosions; i++)
            {
                ref ExplosionRing r = ref Explosions[i];
                if (!r.Active || !r.IsTsunami || r.CurHeight < 3.0f) continue;
                float bandHalf = 3.14159265f / r.PhaseK;
                float outerR = r.CurRadius + bandHalf;
                float innerR = Mathf.Max(0f, r.CurRadius - bandHalf);
                float outerRSq = outerR * outerR;
                float innerRSq = innerR * innerR;
                if (killedThisStep < maxKillsPerStep)
                {
                    TsunamiUnitBuf.Clear();
                    BattlefieldGrid.GetUnitsInRangeNonAlloc(new GlobalPosition(r.GlobalX, 0f, r.GlobalZ), outerR, TsunamiUnitBuf);
                    for (int u = 0; u < TsunamiUnitBuf.Count && killedThisStep < maxKillsPerStep; u++)
                    {
                        Unit unit = TsunamiUnitBuf[u];
                        if ((object)unit == null || (UnityEngine.Object)unit == null || unit.disabled || !unit.IsServer) continue;
                        if (unit is Ship || unit is Missile || unit is Observer) continue;
                        if (unit.definition == null || unit.definition.IgnoreSubmergeDamage) continue;
                        if (unit is Building && IsExplosiveBuilding(unit)) continue;
                        Vector3 uPos = unit.transform.position;
                        float dx = (uPos.x - datumOrigin.x) - r.GlobalX;
                        float dz = (uPos.z - datumOrigin.z) - r.GlobalZ;
                        float dSq = dx * dx + dz * dz;
                        if (dSq > outerRSq || dSq < innerRSq) continue;
                        float dist = Mathf.Sqrt(dSq);
                        float phase = (dist - r.CurRadius) * r.PhaseK;
                        if (phase < -3.14159265f || phase > 3.14159265f) continue;
                        float curve = (1.0f / (phase * phase + 1.0f)) - 0.10f;
                        float edgeCos = 0.5f + 0.5f * Mathf.Cos(phase);
                        float waveH = curve * edgeCos * r.CurHeight;
                        if (waveH <= 0.5f) continue;
                        float inundation = (seaY + waveH) - uPos.y;
                        if (inundation < 0.5f) continue;
                        float killDepth = Mathf.Min(Mathf.Max(unit.definition.height, 0.75f), lethalInundationMeters);
                        if (inundation < killDepth) continue;
                        try
                        {
                            if (unit is Building || unit is GroundVehicle || unit is Aircraft || unit is Container)
                            {
                                unit.ReportKilled(KillCause.Flood);
                            }
                            unit.DisableUnit();
                            killedThisStep++;
                        }
                        catch { }
                    }
                    TsunamiUnitBuf.Clear();
                }
                if (sceneryKilled < maxSceneryKillsPerStep && r.CurRadius > 20f)
                {
                    const int ringProbes = 12;
                    float probeRadius = Mathf.Clamp(r.CurRadius * 0.28f, 90f, 240f);
                    float angleOffset = (scanPhase & 3) * (6.2831853f / (ringProbes * 4f));
                    for (int p = 0; p < ringProbes && sceneryKilled < maxSceneryKillsPerStep; p++)
                    {
                        float ang = angleOffset + p * (6.2831853f / ringProbes);
                        float wx = r.GlobalX + Mathf.Cos(ang) * r.CurRadius + datumOrigin.x;
                        float wz = r.GlobalZ + Mathf.Sin(ang) * r.CurRadius + datumOrigin.z;
                        Vector3 probeCenter = new Vector3(wx, seaY + r.CurHeight * 0.35f, wz);
                        int hitCount = Physics.OverlapSphereNonAlloc(probeCenter, probeRadius, TsunamiSceneryCols, ~0, QueryTriggerInteraction.Ignore);
                        for (int c = 0; c < hitCount && sceneryKilled < maxSceneryKillsPerStep; c++)
                        {
                            Collider col = TsunamiSceneryCols[c];
                            TsunamiSceneryCols[c] = null;
                            if ((object)col == null || (UnityEngine.Object)col == null) continue;
                            IDamageable dmg = col.gameObject.GetComponent<IDamageable>();
                            if (dmg == null) continue;
                            Unit u = dmg.GetUnit();
                            if ((object)u != null && (UnityEngine.Object)u != null)
                            {
                                if (u.disabled || !u.IsServer) continue;
                                if (u is Ship || u is Missile || u is Observer) continue;
                                if (u is Building && IsExplosiveBuilding(u)) continue;
                            }
                            Vector3 uPos = col.bounds.center;
                            float dx = (uPos.x - datumOrigin.x) - r.GlobalX;
                            float dz = (uPos.z - datumOrigin.z) - r.GlobalZ;
                            float dSq = dx * dx + dz * dz;
                            if (dSq > outerRSq || dSq < innerRSq) continue;
                            float dist = Mathf.Sqrt(dSq);
                            float phase = (dist - r.CurRadius) * r.PhaseK;
                            if (phase < -3.14159265f || phase > 3.14159265f) continue;
                            float curve = (1.0f / (phase * phase + 1.0f)) - 0.10f;
                            float edgeCos = 0.5f + 0.5f * Mathf.Cos(phase);
                            float waveH = curve * edgeCos * r.CurHeight;
                            if (waveH <= 1.0f) continue;
                            float inundation = (seaY + waveH) - col.bounds.min.y;
                            if (inundation < 0.5f) continue;
                            float norm = inundation * (1f / lethalInundationMeters);
                            float scaledOverpressure = 2500f * norm * Mathf.Sqrt(norm);
                            try
                            {
                                dmg.TakeDamage(0f, scaledOverpressure, 1f, 0f, 0f, PersistentID.None);
                                sceneryKilled++;
                            }
                            catch { }
                        }
                    }
                }
            }
        }
        private static float EvaluateVesselWakeCurve(float t)
        {
            if (t <= 0f || t >= 1f) return 0f;
            for (int i = 1; i < WakeCurveT.Length; i++)
            {
                if (t <= WakeCurveT[i])
                {
                    float span = WakeCurveT[i] - WakeCurveT[i - 1];
                    float f = span > 1e-5f ? (t - WakeCurveT[i - 1]) / span : 0f;
                    return Mathf.Lerp(WakeCurveV[i - 1], WakeCurveV[i], f);
                }
            }
            return 0f;
        }
        internal static void SpawnExplosion(Vector3 localPos, float yieldVal, bool isNuclear, Vector3 directionalNormal = default)
        {
            bool allowTsunami = NuclearOceanPlugin.IsTsunamiEnabled;
            bool allowVisualRing = NuclearOceanPlugin.IsVisualEnabled && NuclearOceanPlugin.IsShockwaveWaterRingEnabled;
            if (!allowTsunami && !allowVisualRing)
            {
                return;
            }
            float power = isNuclear ? Mathf.Clamp(yieldVal * 1000f, 100f, 500000f) : Mathf.Max(yieldVal, 1f);
            float num = Mathf.Pow(power / 100f, 1f / 3f);
            float alt = localPos.y - Datum.LocalSeaY;
            float maxAlt = isNuclear ? Mathf.Clamp(40f + 80f * num, 250f, 2000f) : (40f + 80f * num);
            if (alt > maxAlt || alt < -2f * maxAlt)
            {
                return;
            }
            float altFactor = Mathf.Clamp01(1f - Mathf.Max(0f, alt) / Mathf.Max(maxAlt, 1f));
            bool isOverWater = !Physics.Raycast(
                new Vector3(localPos.x, Datum.LocalSeaY + 60f, localPos.z),
                Vector3.down,
                out RaycastHit landHit,
                59.5f,
                PhysicsLayers.StaticsMask,
                QueryTriggerInteraction.Ignore);
            bool isTsunami = isNuclear && alt <= 35.0f && isOverWater;
            if (isTsunami && !allowTsunami)
            {
                return;
            }
            if (!isTsunami && !allowVisualRing)
            {
                return;
            }
            float maxRadius;
            float duration;
            float peakHeight;
            float peakFoam;
            float waveSpeed;
            float phaseK;
            if (isTsunami)
            {
                float yScale = Mathf.Pow(Mathf.Max(yieldVal, 0.25f), 0.36f);
                maxRadius = Mathf.Clamp(1800f + 950f * yScale, 2000f, 8500f);
                waveSpeed = Mathf.Clamp(48f + 12f * Mathf.Pow(Mathf.Max(yieldVal, 0.25f), 0.25f), 50f, 110f);
                duration = maxRadius / waveSpeed;
                peakHeight = Mathf.Clamp(14.0f + 16.0f * yScale, 14.0f, 85.0f) * Mathf.Clamp01(altFactor * 1.15f);
                peakFoam = Mathf.Clamp(1.35f + 0.35f * yScale, 1.35f, 2.5f) * altFactor;
                phaseK = Mathf.Clamp(0.022f / Mathf.Pow(Mathf.Max(yieldVal, 1f), 0.14f), 0.0085f, 0.024f);
            }
            else
            {
                maxRadius = Mathf.Clamp(300f * num, 85f, 1300f);
                duration = 4f + maxRadius / 115f;
                waveSpeed = maxRadius / Mathf.Max(duration, 1f);
                peakHeight = Mathf.Clamp(2.2f * num, 0.6f, 8.5f) * altFactor;
                peakFoam = Mathf.Clamp(1.25f * num, 0.65f, 2.2f) * altFactor;
                phaseK = 0.04f;
            }
            bool hasDir = !isTsunami && directionalNormal.sqrMagnitude > 0.01f;
            float dx = 0f, dz = 0f;
            if (hasDir)
            {
                float dLen = Mathf.Sqrt(directionalNormal.x * directionalNormal.x + directionalNormal.z * directionalNormal.z);
                if (dLen > 0.01f)
                {
                    dx = directionalNormal.x / dLen;
                    dz = directionalNormal.z / dLen;
                    peakHeight *= 0.6f;
                    peakFoam *= 0.7f;
                }
                else hasDir = false;
            }
            Vector3 datumOrigin = Datum.originPosition;
            int slot = _explosionCursor++ % MaxExplosions;
            Explosions[slot] = new ExplosionRing
            {
                Active = true,
                GlobalX = localPos.x - datumOrigin.x,
                GlobalZ = localPos.z - datumOrigin.z,
                SpawnTime = _simTime,
                Duration = duration,
                MaxRadius = maxRadius,
                PeakHeight = peakHeight,
                PeakFoam = peakFoam,
                IsDirectional = hasDir,
                IsTsunami = isTsunami,
                DirX = dx,
                DirZ = dz,
                WaveSpeed = waveSpeed,
                PhaseK = phaseK
            };
        }
        internal static void SpawnShipWakeNode(
            float gx, float gz,
            float fwdX, float fwdZ,
            float baseRadius, float duration, float expansionRate, float peakAlpha,
            float driftX, float driftZ, bool isPropwash)
        {
            if (!NuclearOceanPlugin.IsVisualEnabled || (NuclearOceanPlugin.SternFoamAlphaValue <= 0.01f && NuclearOceanPlugin.HullFoamAlphaValue <= 0.01f))
            {
                return;
            }
            int idx = _wakeCursor++;
            int slot = idx % MaxWakeNodes;
            uint hash = (uint)(idx * 2654435761u);
            float jSize = 1f + (((hash & 255u) / 255f) - 0.5f) * 0.24f;
            float jYaw = ((((hash >> 8) & 255u) / 255f) - 0.5f) * 0.14f;
            float cs = Mathf.Cos(jYaw);
            float sn = Mathf.Sin(jYaw);
            float jfx = fwdX * cs - fwdZ * sn;
            float jfz = fwdX * sn + fwdZ * cs;
            WakeNodes[slot] = new WakeTrailNode
            {
                Active = true,
                IsPropwash = isPropwash,
                Variant = (byte)((hash >> 16) & 3u),
                GlobalX = gx,
                GlobalZ = gz,
                FwdX = jfx,
                FwdZ = jfz,
                RightX = jfz,
                RightZ = -jfx,
                SpawnTime = _simTime,
                Duration = duration,
                BaseRadius = baseRadius * jSize,
                ExpansionRate = expansionRate * jSize,
                PeakAlpha = peakAlpha,
                DriftX = driftX,
                DriftZ = driftZ
            };
        }
        internal static void RecordDownwash(int sourceId, Vector3 localPos, float radius, float strength, bool isSupersonic = false)
        {
            if (!NuclearOceanPlugin.IsVisualEnabled || !NuclearOceanPlugin.IsDownwashOverlayEnabled)
            {
                return;
            }
            Vector3 datumOrigin = Datum.originPosition;
            float gx = localPos.x - datumOrigin.x;
            float gz = localPos.z - datumOrigin.z;
            int freeSlot = -1;
            int oldestSlot = 0;
            float oldestTime = float.MaxValue;
            int newestSameSlot = -1;
            float newestSameTime = -1f;
            for (int i = 0; i < MaxDownwash; i++)
            {
                if (Downwashes[i].Active && Downwashes[i].SourceId == sourceId && Downwashes[i].LastSeenTime > newestSameTime)
                {
                    newestSameTime = Downwashes[i].LastSeenTime;
                    newestSameSlot = i;
                }
                if (!Downwashes[i].Active && freeSlot < 0)
                {
                    freeSlot = i;
                }
                if (Downwashes[i].LastSeenTime < oldestTime)
                {
                    oldestTime = Downwashes[i].LastSeenTime;
                    oldestSlot = i;
                }
            }
            if (newestSameSlot >= 0)
            {
                ref DownwashStamp prev = ref Downwashes[newestSameSlot];
                float dx = gx - prev.GlobalX;
                float dz = gz - prev.GlobalZ;
                float minStep = Mathf.Max(radius * 0.45f, isSupersonic ? 16f : 4.5f);
                if ((dx * dx + dz * dz) < (minStep * minStep) && (_simTime - prev.LastSeenTime) < (isSupersonic ? 0.10f : 0.22f))
                {
                    if (strength > prev.Strength) prev.Strength = strength;
                    if (radius > prev.Radius) prev.Radius = radius;
                    return;
                }
            }
            int slot = freeSlot >= 0 ? freeSlot : oldestSlot;
            Downwashes[slot] = new DownwashStamp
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
            if (!NuclearOceanPlugin.IsVisualEnabled || !NuclearOceanPlugin.IsSplashOverlaysEnabled)
            {
                return;
            }
            float sz = Mathf.Clamp(sizeMeters, 4f, 45f);
            Vector3 datumOrigin = Datum.originPosition;
            int slot = _splashCursor++ % MaxSplashes;
            Splashes[slot] = new SplashRing
            {
                Active = true,
                GlobalX = localPos.x - datumOrigin.x,
                GlobalZ = localPos.z - datumOrigin.z,
                SpawnTime = _simTime,
                Duration = Mathf.Clamp(1.8f + sz * 0.14f, 1.8f, 6.5f),
                MaxRadius = sz * 2.2f,
                PeakHeight = Mathf.Clamp(sz * 0.045f, 0.18f, 1.6f),
                PeakFoam = Mathf.Clamp01(0.45f + sz * 0.025f)
            };
        }
        internal static void SampleHeightAndSlopes(float gx, float gz, ref float height, ref float slopeX, ref float slopeZ, ref float foam, ref float wakeFoam)
        {
            float vx = 0f, vy = 0f, vz = 0f;
            SampleHeightSlopesAndVel(gx, gz, ref height, ref slopeX, ref slopeZ, ref vx, ref vy, ref vz, ref foam, ref wakeFoam);
        }
        internal static void SampleHeightSlopesAndVel(
            float gx, float gz,
            ref float height, ref float slopeX, ref float slopeZ,
            ref float velX, ref float velY, ref float velZ,
            ref float foam, ref float wakeFoam)
        {
            if (_activeExplosions > 0)
            {
                for (int i = 0; i < MaxExplosions; i++)
                {
                    ref ExplosionRing r = ref Explosions[i];
                    if (!r.Active || r.CurRadius < 1f) continue;
                    float dx = gx - r.GlobalX;
                    float dz = gz - r.GlobalZ;
                    if (r.IsTsunami)
                    {
                        float bandHalf = 3.14159265f / r.PhaseK;
                        float outerR = r.CurRadius + bandHalf;
                        float dSq = dx * dx + dz * dz;
                        if (dSq > outerR * outerR) continue;
                        float innerR = r.CurRadius - bandHalf;
                        if (innerR > 0f && dSq < innerR * innerR) continue;
                        float dist = Mathf.Sqrt(dSq);
                        float phase = (dist - r.CurRadius) * r.PhaseK;
                        if (phase < -3.14159265f || phase > 3.14159265f) continue;
                        float denom = phase * phase + 1.0f;
                        float curve = (1.0f / denom) - 0.10f;
                        float edgeCos = 0.5f + 0.5f * Mathf.Cos(phase);
                        float h = curve * edgeCos * r.CurHeight;
                        height += h;
                        float dCurveDPhase = (-2f * phase) / (denom * denom);
                        float dHdR = (dCurveDPhase * edgeCos - curve * 0.5f * Mathf.Sin(phase)) * r.CurHeight * r.PhaseK;
                        if (dist > 0.5f)
                        {
                            float invDist = 1f / dist;
                            float nx = dx * invDist;
                            float nz = dz * invDist;
                            slopeX += dHdR * nx;
                            slopeZ += dHdR * nz;
                            float radSurge = Mathf.Clamp(h * 0.85f, -12f, 45f);
                            velX += nx * radSurge;
                            velZ += nz * radSurge;
                            velY += Mathf.Clamp(-dHdR * r.WaveSpeed, -30f, 38f);
                        }
                        float tFoam = Mathf.Clamp01(Mathf.Max(0f, curve) * edgeCos * r.CurFoam + Mathf.Max(0f, h) * (1f / 26f));
                        if (tFoam > foam) foam = tFoam;
                        continue;
                    }
                    float maxR = r.CurRadius * 1.15f;
                    float dSq2 = dx * dx + dz * dz;
                    if (dSq2 > maxR * maxR) continue;
                    float dist2 = Mathf.Sqrt(dSq2);
                    float u = dist2 / r.CurRadius;
                    if (u < 0.35f || u > 1.15f) continue;
                    float dirWeight = 1f;
                    if (r.IsDirectional && dist2 > 0.5f)
                    {
                        float dot = (dx * r.DirX + dz * r.DirZ) / dist2;
                        dirWeight = Mathf.Clamp01(dot * 0.65f + 0.35f);
                    }
                    float uC = (u - RingCenter) / RingSigma;
                    float crest = Mathf.Exp(-0.5f * uC * uC);
                    float uT = (u - TroughCenter) / TroughSigma;
                    float trough = Mathf.Exp(-0.5f * uT * uT) * TroughDepthRatio;
                    float h2 = (crest - trough) * r.CurHeight * dirWeight;
                    height += h2;
                    if (dist2 > 0.5f)
                    {
                        float invDist = 1f / dist2;
                        float nx = dx * invDist;
                        float nz = dz * invDist;
                        float dCrestDu = -uC / RingSigma * crest;
                        float dTroughDu = -uT / TroughSigma * trough;
                        float dHdR = (dCrestDu - dTroughDu) * r.CurHeight * dirWeight / r.CurRadius;
                        slopeX += dHdR * nx;
                        slopeZ += dHdR * nz;
                        float radSurge = Mathf.Clamp(h2 * 0.70f, -6f, 12f);
                        velX += nx * radSurge;
                        velZ += nz * radSurge;
                        velY += Mathf.Clamp(-dHdR * r.WaveSpeed * 0.5f, -10f, 12f);
                    }
                    float ringFoam = crest * r.CurFoam * dirWeight;
                    if (ringFoam > foam) foam = ringFoam;
                }
            }
            if (_activeDownwash > 0)
            {
                for (int i = 0; i < MaxDownwash; i++)
                {
                    ref DownwashStamp dw = ref Downwashes[i];
                    if (!dw.Active) continue;
                    float age = _simTime - dw.LastSeenTime;
                    if (age < 0f || age >= DownwashDuration) continue;
                    float tNorm = age / DownwashDuration;
                    float fade = (1f - tNorm) * Mathf.Sqrt(1f - tNorm);
                    float curRadius = dw.Radius + age * (dw.IsSupersonic ? 11.5f : 4.6f);
                    float dx = gx - dw.GlobalX;
                    float dz = gz - dw.GlobalZ;
                    float outerR = curRadius * 2.1f;
                    float dSq = dx * dx + dz * dz;
                    if (dSq > outerR * outerR) continue;
                    float dist = Mathf.Sqrt(dSq);
                    float u = dist / Mathf.Max(curRadius, 1f);
                    float bowlDecay = Mathf.Clamp01(1f - age * (dw.IsSupersonic ? 0.55f : 0.72f));
                    float bowl = Mathf.Exp(-u * u * 1.4f) * bowlDecay;
                    float rimArg = (u - 1.02f) / 0.36f;
                    float rim = Mathf.Exp(-rimArg * rimArg);
                    float ripple = Mathf.Sin(dist * 0.65f - age * 7.5f) * Mathf.Exp(-u * 0.85f) * 0.18f;
                    float effStr = dw.Strength * fade;
                    float bowlDepth = dw.IsSupersonic ? 1.15f : 0.62f;
                    float rimHeight = dw.IsSupersonic ? 0.78f : 0.38f;
                    float h = (-bowlDepth * bowl + rimHeight * rim + ripple) * effStr;
                    height += h;
                    if (dist > 0.5f)
                    {
                        float invDist = 1f / dist;
                        float nx = dx * invDist;
                        float nz = dz * invDist;
                        float dHdR = (bowlDepth * 2.8f * u * bowl - rimHeight * 2f * rimArg / 0.36f * rim) * effStr / Mathf.Max(curRadius, 1f);
                        slopeX += dHdR * nx;
                        slopeZ += dHdR * nz;
                        float washSpeed = (rim * 1.8f + bowl * 1.2f) * effStr;
                        velX += nx * washSpeed;
                        velZ += nz * washSpeed;
                    }
                    float dwFoam = Mathf.Clamp01((0.60f * bowl + 0.82f * rim) * effStr);
                    if (dwFoam > foam) foam = dwFoam;
                }
            }
            if (_activeSplashes > 0)
            {
                for (int i = 0; i < MaxSplashes; i++)
                {
                    ref SplashRing sp = ref Splashes[i];
                    if (!sp.Active || sp.CurRadius < 0.5f) continue;
                    float dx = gx - sp.GlobalX;
                    float dz = gz - sp.GlobalZ;
                    float maxR = sp.CurRadius * 1.45f;
                    float dSq = dx * dx + dz * dz;
                    if (dSq > maxR * maxR) continue;
                    float dist = Mathf.Sqrt(dSq);
                    float u = dist / sp.CurRadius;
                    float ringArg = (u - 0.85f) / 0.22f;
                    float ring = Mathf.Exp(-ringArg * ringArg);
                    float centerDip = Mathf.Exp(-u * u * 3.5f) * 0.4f * (1f - sp.NormAge);
                    height += (ring - centerDip) * sp.CurHeight;
                    if (dist > 0.4f)
                    {
                        float dHdR = (-2f * ringArg / 0.22f * ring) * sp.CurHeight / sp.CurRadius;
                        slopeX += dHdR * (dx / dist);
                        slopeZ += dHdR * (dz / dist);
                    }
                    float sFoam = Mathf.Clamp01((ring * 0.85f + centerDip * 1.1f) * sp.CurFoam);
                    if (sFoam > foam) foam = sFoam;
                }
            }
        }
        internal static int CopyActiveWakeNodes(WakeTrailNode[] dst)
        {
            int count = 0;
            for (int i = 0; i < MaxWakeNodes && count < dst.Length; i++)
            {
                if (WakeNodes[i].Active && WakeNodes[i].CurAlpha >= 0.01f) dst[count++] = WakeNodes[i];
            }
            return count;
        }
        internal static int CopyActiveDownwashes(DownwashStamp[] dst)
        {
            int count = 0;
            for (int i = 0; i < MaxDownwash && count < dst.Length; i++)
            {
                if (Downwashes[i].Active) dst[count++] = Downwashes[i];
            }
            return count;
        }
        internal static int CopyActiveExplosions(ExplosionRing[] dst)
        {
            int count = 0;
            for (int i = 0; i < MaxExplosions && count < dst.Length; i++)
            {
                if (Explosions[i].Active) dst[count++] = Explosions[i];
            }
            return count;
        }
        internal static int CopyActiveSplashes(SplashRing[] dst)
        {
            int count = 0;
            for (int i = 0; i < MaxSplashes && count < dst.Length; i++)
            {
                if (Splashes[i].Active) dst[count++] = Splashes[i];
            }
            return count;
        }
    }
}