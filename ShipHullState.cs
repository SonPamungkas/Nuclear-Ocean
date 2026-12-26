using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using UnityEngine;
namespace NuclearOcean
{
    internal sealed class ShipHullState
    {
        internal const int MaxTrackPoints = 48;
        internal const int MaxHullBows = 3;
        internal const int MaxVisibleTracks = 16;
        internal struct TrackPoint
        {
            public float GlobalX;
            public float GlobalZ;
            public float Time;
            public float BowAmp;
            public float SpreadSpeed;
            public float SpeedNorm;
        }
        internal struct VisibleWakeTrack
        {
            public TrackPoint[] Points; 
            public int Count;
            public float HalfBeam;
            public float Duration;
            public float MinGX, MaxGX, MinGZ, MaxGZ;
        }
        internal static readonly VisibleWakeTrack[] VisibleTracks = new VisibleWakeTrack[MaxVisibleTracks];
        internal static int VisibleTrackCount;
        static ShipHullState()
        {
            for (int i = 0; i < MaxVisibleTracks; i++)
            {
                VisibleTracks[i].Points = new TrackPoint[MaxTrackPoints];
            }
        }
        internal struct ShipWaveStamp
        {
            public Ship ShipRef;
            public float HullCenterLocalX;
            public float HullCenterLocalZ;
            public float GlobalX;
            public float GlobalZ;
            public float FwdX;
            public float FwdZ;
            public float RightX;
            public float RightZ;
            public float HalfLength;
            public float HalfBeam;
            public float ForwardSpeed;
            public float SpeedNorm;
            public float DisplacementScale;
            public float BowCrestAmp;
            public float TroughDepth;
            public float BowPlungeAmp;
            public float RadiationAmp;
            public float MeanWaveY;
            public float BowImmersion;
            public float MidImmersion;
            public float SternImmersion;
            public float HullRollRate;
            public float HeaveVel;
            public float MaxRadiusSq;
            public int BowCount;
            public float BowX0, BowX1, BowX2;
        }
        private static readonly ConditionalWeakTable<Ship, ShipHullState> Table = new ConditionalWeakTable<Ship, ShipHullState>();
        private static readonly List<Ship> ActiveShips = new List<Ship>(32);
        private static readonly HashSet<Ship> ActiveSet = new HashSet<Ship>();
        private static readonly List<ShipHullState> RetiredStates = new List<ShipHullState>(16);
        internal float HalfLength;
        internal float HalfBeam;
        internal float Draft;
        internal float HullCenterLocalX;
        internal float HullCenterLocalZ;
        internal float HullVolumeM3;
        internal float DisplacementScale;
        internal float MetacentricFactor;
        internal float SwellResponseFactor;
        internal float ChopResponseWeight;
        internal float BaseDrag;
        internal float BaseAngularDrag;
        internal bool BaseDragCaptured;
        internal float SmoothedBowPlunge;
        internal float SmoothedHeaveVel;
        internal float SmoothedWavePitchSlope;
        internal float SmoothedWaveRollSlope;
        internal float LastHeaveY;
        internal bool HasLastHeave;
        internal float LiveSubmergedSum;
        internal float LiveWaveVelYSum;
        internal float LiveSlopeXSum;
        internal float LiveSlopeZSum;
        internal int LivePartSamples;
        internal int LivePhysicsFrame = -1;
        internal ParticleSystem[] VanillaWakeSystems = System.Array.Empty<ParticleSystem>();
        internal readonly Vector3[] BowLocalOffsets = new Vector3[MaxHullBows];
        internal readonly Vector3[] SternLocalOffsets = new Vector3[MaxHullBows];
        internal int BowCount = 1;
        internal int SternCount = 1;
        internal readonly TrackPoint[][] TrackRings = new TrackPoint[MaxHullBows][];
        internal readonly int[] TrackHeads = new int[MaxHullBows];
        internal readonly int[] TrackCounts = new int[MaxHullBows];
        internal float TrackDuration = 38f;
        private static readonly FieldInfo ShipWakeParticlesField =
            typeof(Ship).GetField("wakeParticles", BindingFlags.Instance | BindingFlags.NonPublic);
        private static FieldInfo _wakeSystemField;
        private ShipHullState()
        {
            for (int b = 0; b < MaxHullBows; b++)
            {
                TrackRings[b] = new TrackPoint[MaxTrackPoints];
            }
        }
        internal static ShipHullState GetOrCreate(Ship ship)
        {
            if (Table.TryGetValue(ship, out ShipHullState state))
            {
                RegisterActive(ship);
                return state;
            }
            state = new ShipHullState();
            state.InitializeFromShip(ship);
            Table.Add(ship, state);
            RegisterActive(ship);
            return state;
        }
        private static void RegisterActive(Ship ship)
        {
            if (ActiveSet.Add(ship))
            {
                ActiveShips.Add(ship);
            }
        }
        internal static void ClearActiveRegistry()
        {
            ActiveShips.Clear();
            ActiveSet.Clear();
            RetiredStates.Clear();
            VisibleTrackCount = 0;
        }
        private void PushTrackPoint(int bowIdx, float gx, float gz, float simTime, float bowAmp, float spreadSpeed, float speedNorm)
        {
            int head = (TrackHeads[bowIdx] + 1) % MaxTrackPoints;
            TrackHeads[bowIdx] = head;
            TrackRings[bowIdx][head] = new TrackPoint
            {
                GlobalX = gx,
                GlobalZ = gz,
                Time = simTime,
                BowAmp = bowAmp,
                SpreadSpeed = spreadSpeed,
                SpeedNorm = speedNorm
            };
            if (TrackCounts[bowIdx] < MaxTrackPoints) TrackCounts[bowIdx]++;
        }
        internal static void BuildVisibleWakeTracks(float simTime, Vector3 camPos, Vector3 datumOrigin)
        {
            VisibleTrackCount = 0;
            float camGX = camPos.x - datumOrigin.x;
            float camGZ = camPos.z - datumOrigin.z;
            const float cullDistSq = 4200f * 4200f;
            for (int sIdx = 0; sIdx < ActiveShips.Count && VisibleTrackCount < MaxVisibleTracks; sIdx++)
            {
                Ship s = ActiveShips[sIdx];
                if ((object)s == null || (UnityEngine.Object)s == null) continue;
                if (!Table.TryGetValue(s, out ShipHullState st)) continue;
                AppendStateTracks(st, simTime, camGX, camGZ, cullDistSq);
            }
            for (int rIdx = RetiredStates.Count - 1; rIdx >= 0; rIdx--)
            {
                ShipHullState st = RetiredStates[rIdx];
                bool anyAlive = AppendStateTracks(st, simTime, camGX, camGZ, cullDistSq);
                if (!anyAlive)
                {
                    RetiredStates.RemoveAt(rIdx);
                }
            }
        }
        private static bool AppendStateTracks(ShipHullState st, float simTime, float camGX, float camGZ, float cullDistSq)
        {
            bool anyUnexpired = false;
            float hullHalfBeam = st.BowCount > 1 ? (st.HalfBeam / st.BowCount) : st.HalfBeam;
            for (int b = 0; b < st.BowCount; b++)
            {
                int tCount = st.TrackCounts[b];
                if (tCount < 2) continue;
                TrackPoint[] ring = st.TrackRings[b];
                int tHead = st.TrackHeads[b];
                TrackPoint newest = ring[tHead];
                float newestAge = simTime - newest.Time;
                if (newestAge < 0f || newestAge > st.TrackDuration) continue;
                anyUnexpired = true;
                if (VisibleTrackCount >= MaxVisibleTracks) continue;
                float dx = newest.GlobalX - camGX;
                float dz = newest.GlobalZ - camGZ;
                if (dx * dx + dz * dz > cullDistSq) continue;
                ref VisibleWakeTrack vt = ref VisibleTracks[VisibleTrackCount];
                float dur = st.TrackDuration;
                int outCount = 0;
                float minX = float.MaxValue, maxX = float.MinValue;
                float minZ = float.MaxValue, maxZ = float.MinValue;
                float maxPad = 0f;
                for (int k = 0; k < tCount; k++)
                {
                    int ringIdx = (tHead - k + MaxTrackPoints) % MaxTrackPoints;
                    TrackPoint pt = ring[ringIdx];
                    float age = simTime - pt.Time;
                    if (age < 0f || age > dur)
                    {
                        break;
                    }
                    vt.Points[outCount++] = pt;
                    if (pt.GlobalX < minX) minX = pt.GlobalX;
                    if (pt.GlobalX > maxX) maxX = pt.GlobalX;
                    if (pt.GlobalZ < minZ) minZ = pt.GlobalZ;
                    if (pt.GlobalZ > maxZ) maxZ = pt.GlobalZ;
                    float pad = pt.SpreadSpeed * age + Mathf.Clamp(hullHalfBeam * 0.35f + age * 0.65f, 3f, 20f) * 3.0f;
                    if (pad > maxPad) maxPad = pad;
                }
                if (outCount >= 2)
                {
                    vt.Count = outCount;
                    vt.HalfBeam = hullHalfBeam;
                    vt.Duration = dur;
                    vt.MinGX = minX - maxPad;
                    vt.MaxGX = maxX + maxPad;
                    vt.MinGZ = minZ - maxPad;
                    vt.MaxGZ = maxZ + maxPad;
                    VisibleTrackCount++;
                }
            }
            return anyUnexpired;
        }
        private void InitializeFromShip(Ship ship)
        {
            float halfLen = 45f;
            float halfBeam = 8f;
            float draft = 4.5f;
            if (ship.definition != null)
            {
                float len = Mathf.Max(ship.definition.length, 16f);
                float width = Mathf.Max(ship.definition.width, 4f);
                float height = Mathf.Max(ship.definition.height, 4f);
                halfLen = len * 0.5f;
                halfBeam = width * 0.5f;
                draft = Mathf.Clamp(height * 0.28f, 1.5f, 12f);
            }
            HullCenterLocalX = 0f;
            HullCenterLocalZ = 0f;
            HookBowAndHullGeometry(ship, ref halfLen, ref halfBeam, out HullCenterLocalX, out HullCenterLocalZ);
            HalfLength = halfLen;
            HalfBeam = halfBeam;
            Draft = draft;
            DiscoverVanillaBowEmitters(ship);
            float geomVol = (halfLen * 2f) * (halfBeam * 2f) * draft * 0.56f;
            float massVol = (ship.rb != null && ship.rb.mass > 100f) ? (ship.rb.mass / 1025f) : geomVol;
            HullVolumeM3 = Mathf.Clamp(Mathf.Max(geomVol, massVol), 120f, 180000f);
            DisplacementScale = Mathf.Clamp(Mathf.Pow(HullVolumeM3 / 4000f, 0.3333f), 0.45f, 2.6f);
            float bmRatio = (halfBeam * halfBeam) / Mathf.Max(draft * halfLen * 0.15f, 1f);
            MetacentricFactor = Mathf.Clamp(Mathf.Sqrt(bmRatio), 0.70f, 1.80f);
            SwellResponseFactor = Mathf.Clamp(0.62f / (0.65f + 0.85f * DisplacementScale), 0.14f, 0.72f);
            float lenRatio = halfLen / 22f;
            ChopResponseWeight = Mathf.Clamp(1f / (1f + Mathf.Pow(lenRatio, 1.85f)), 0.03f, 0.65f);
        }
        private static void HookBowAndHullGeometry(Ship ship, ref float halfLen, ref float halfBeam, out float centerX, out float centerZ)
        {
            centerX = 0f;
            centerZ = 0f;
            Transform root = ship.transform;
            if ((object)root == null) return;
            Matrix4x4 worldToRoot = root.worldToLocalMatrix;
            List<Vector3> waterlinePts = new List<Vector3>(256);
            MeshFilter[] meshFilters = ship.GetComponentsInChildren<MeshFilter>(includeInactive: false);
            for (int i = 0; i < meshFilters.Length; i++)
            {
                MeshFilter mf = meshFilters[i];
                if ((object)mf == null || (UnityEngine.Object)mf == null) continue;
                Mesh mesh = mf.sharedMesh;
                if ((object)mesh == null || (UnityEngine.Object)mesh == null) continue;
                Transform tf = mf.transform;
                Matrix4x4 localFromChild = worldToRoot * tf.localToWorldMatrix;
                Bounds lb = mesh.bounds;
                Vector3 cRoot = localFromChild.MultiplyPoint3x4(lb.center);
                if (cRoot.y > 12f) continue;
                if (mesh.isReadable && mesh.vertexCount > 0)
                {
                    Vector3[] verts = mesh.vertices;
                    int stride = Mathf.Max(1, verts.Length / 1024);
                    for (int v = 0; v < verts.Length; v += stride)
                    {
                        Vector3 lp = localFromChild.MultiplyPoint3x4(verts[v]);
                        if (lp.y >= -12f && lp.y <= 5.5f)
                        {
                            waterlinePts.Add(lp);
                        }
                    }
                }
                else
                {
                    Vector3 min = lb.min;
                    Vector3 max = lb.max;
                    Vector3 sizeRoot = localFromChild.MultiplyVector(lb.size);
                    if (Mathf.Max(Mathf.Abs(sizeRoot.x), Mathf.Abs(sizeRoot.z)) < 4f) continue;
                    for (int sx = 0; sx < 2; sx++)
                    {
                        float x = sx == 0 ? min.x : max.x;
                        for (int sy = 0; sy < 2; sy++)
                        {
                            float y = sy == 0 ? min.y : max.y;
                            for (int sz = 0; sz < 2; sz++)
                            {
                                float z = sz == 0 ? min.z : max.z;
                                Vector3 lp = localFromChild.MultiplyPoint3x4(new Vector3(x, y, z));
                                if (lp.y >= -12f && lp.y <= 6.5f)
                                {
                                    waterlinePts.Add(lp);
                                }
                            }
                        }
                    }
                }
            }
            float buoyantMinZ = float.MaxValue;
            float buoyantMaxZ = float.MinValue;
            float buoyantMaxAbsX = 0f;
            int buoyantCount = 0;
            if (ship.parts != null && ship.parts.Count > 0)
            {
                for (int i = 0; i < ship.parts.Count; i++)
                {
                    ShipPart part = ship.parts[i];
                    if ((object)part == null || (UnityEngine.Object)part == null) continue;
                    bool isBuoyantHull = part.originalDisplacement > 0.1f;
                    Collider[] cols = part.GetComponentsInChildren<Collider>(includeInactive: false);
                    for (int c = 0; c < cols.Length; c++)
                    {
                        Collider col = cols[c];
                        if ((object)col == null || col.isTrigger) continue;
                        Bounds localB;
                        if (col is BoxCollider bc)
                        {
                            localB = new Bounds(bc.center, bc.size);
                        }
                        else if (col is MeshCollider mc && (object)mc.sharedMesh != null)
                        {
                            localB = mc.sharedMesh.bounds;
                        }
                        else
                        {
                            continue;
                        }
                        Matrix4x4 localFromCol = worldToRoot * col.transform.localToWorldMatrix;
                        Vector3 cRoot = localFromCol.MultiplyPoint3x4(localB.center);
                        if (!isBuoyantHull && cRoot.y > 5.0f) continue;
                        Vector3 min = localB.min;
                        Vector3 max = localB.max;
                        for (int sx = 0; sx < 2; sx++)
                        {
                            float x = sx == 0 ? min.x : max.x;
                            for (int sy = 0; sy < 2; sy++)
                            {
                                float y = sy == 0 ? min.y : max.y;
                                for (int sz = 0; sz < 2; sz++)
                                {
                                    float z = sz == 0 ? min.z : max.z;
                                    Vector3 lp = localFromCol.MultiplyPoint3x4(new Vector3(x, y, z));
                                    if (isBuoyantHull)
                                    {
                                        if (lp.z < buoyantMinZ) buoyantMinZ = lp.z;
                                        if (lp.z > buoyantMaxZ) buoyantMaxZ = lp.z;
                                        float ax = Mathf.Abs(lp.x);
                                        if (ax > buoyantMaxAbsX) buoyantMaxAbsX = ax;
                                        buoyantCount++;
                                    }
                                    if (lp.y >= -12f && lp.y <= 5.5f)
                                    {
                                        waterlinePts.Add(lp);
                                    }
                                }
                            }
                        }
                    }
                }
            }
            if (waterlinePts.Count < 4)
            {
                if (buoyantCount >= 4 && buoyantMaxZ > buoyantMinZ + 6f)
                {
                    centerX = 0f;
                    centerZ = (buoyantMinZ + buoyantMaxZ) * 0.5f;
                    halfLen = Mathf.Clamp((buoyantMaxZ - buoyantMinZ) * 0.5f, halfLen * 0.65f, halfLen * 1.25f);
                    if (buoyantMaxAbsX > 1.5f) halfBeam = Mathf.Clamp(buoyantMaxAbsX, halfBeam * 0.45f, halfBeam * 1.15f);
                }
                return;
            }
            float minZ = float.MaxValue;
            float maxZ = float.MinValue;
            for (int i = 0; i < waterlinePts.Count; i++)
            {
                float z = waterlinePts[i].z;
                if (z < minZ) minZ = z;
                if (z > maxZ) maxZ = z;
            }
            if (buoyantCount >= 4 && buoyantMaxZ > buoyantMinZ + 6f)
            {
                maxZ = Mathf.Max(maxZ, buoyantMaxZ);
                minZ = Mathf.Min(minZ, buoyantMinZ);
            }
            float hullLen = maxZ - minZ;
            if (hullLen < 6f) return;
            float bowSliceZ = maxZ - hullLen * 0.10f;
            float bowMinX = float.MaxValue;
            float bowMaxX = float.MinValue;
            int bowCount = 0;
            for (int i = 0; i < waterlinePts.Count; i++)
            {
                Vector3 p = waterlinePts[i];
                if (p.z >= bowSliceZ)
                {
                    if (p.x < bowMinX) bowMinX = p.x;
                    if (p.x > bowMaxX) bowMaxX = p.x;
                    bowCount++;
                }
            }
            float bowCenterX = bowCount > 0 ? ((bowMinX + bowMaxX) * 0.5f) : 0f;
            float maxAbsDx = buoyantCount >= 4 && buoyantMaxAbsX > 1.5f ? buoyantMaxAbsX : 0f;
            if (maxAbsDx <= 1.5f)
            {
                int beamSamples = 0;
                for (int i = 0; i < waterlinePts.Count; i++)
                {
                    Vector3 p = waterlinePts[i];
                    if (p.y <= 3.5f)
                    {
                        float adx = Mathf.Abs(p.x - bowCenterX);
                        if (adx > maxAbsDx) maxAbsDx = adx;
                        beamSamples++;
                    }
                }
                if (beamSamples < 4)
                {
                    for (int i = 0; i < waterlinePts.Count; i++)
                    {
                        float adx = Mathf.Abs(waterlinePts[i].x - bowCenterX);
                        if (adx > maxAbsDx) maxAbsDx = adx;
                    }
                }
            }
            centerX = bowCenterX;
            centerZ = (minZ + maxZ) * 0.5f;
            halfLen = Mathf.Clamp(hullLen * 0.5f, halfLen * 0.65f, halfLen * 1.25f);
            if (maxAbsDx > 1.5f)
            {
                halfBeam = Mathf.Clamp(maxAbsDx, halfBeam * 0.45f, halfBeam * 1.15f);
            }
            if (NuclearOceanPlugin.IsDebugLogging)
            {
                NuclearOceanPlugin.Log?.LogInfo(
                    $"[ShipHullState] Bow+Buoyant hooked {ship.name}: bowTip=({bowCenterX:F2}, {maxZ:F2}), sternZ={minZ:F2}, center=({centerX:F2}, {centerZ:F2}), HL={halfLen:F2}, HB={halfBeam:F2} (meshPts={waterlinePts.Count}, buoyantPts={buoyantCount})");
            }
        }
        private void DiscoverVanillaBowEmitters(Ship ship)
        {
            BowCount = 0;
            SternCount = 0;
            List<ParticleSystem> foundSystems = null;
            if (ShipWakeParticlesField != null)
            {
                System.Array wakeArr = ShipWakeParticlesField.GetValue(ship) as System.Array;
                if (wakeArr != null && wakeArr.Length > 0)
                {
                    foundSystems = new List<ParticleSystem>(wakeArr.Length);
                    float midZ = HullCenterLocalZ;
                    for (int i = 0; i < wakeArr.Length; i++)
                    {
                        object wp = wakeArr.GetValue(i);
                        if (wp == null) continue;
                        if (_wakeSystemField == null)
                        {
                            _wakeSystemField = wp.GetType().GetField("system", BindingFlags.Instance | BindingFlags.NonPublic);
                        }
                        ParticleSystem ps = _wakeSystemField?.GetValue(wp) as ParticleSystem;
                        if ((object)ps == null || (UnityEngine.Object)ps == null) continue;
                        foundSystems.Add(ps);
                        Vector3 localPos = ship.transform.InverseTransformPoint(ps.transform.position);
                        if (localPos.z >= midZ)
                        {
                            int dupIdx = -1;
                            for (int b = 0; b < BowCount; b++)
                            {
                                if (Mathf.Abs(BowLocalOffsets[b].x - localPos.x) < 2.0f) { dupIdx = b; break; }
                            }
                            if (dupIdx >= 0)
                            {
                                if (localPos.z > BowLocalOffsets[dupIdx].z) BowLocalOffsets[dupIdx] = new Vector3(localPos.x, 0f, localPos.z);
                            }
                            else if (BowCount < MaxHullBows)
                            {
                                BowLocalOffsets[BowCount++] = new Vector3(localPos.x, 0f, localPos.z);
                            }
                        }
                        else
                        {
                            int dupIdx = -1;
                            for (int b = 0; b < SternCount; b++)
                            {
                                if (Mathf.Abs(SternLocalOffsets[b].x - localPos.x) < 2.0f) { dupIdx = b; break; }
                            }
                            if (dupIdx >= 0)
                            {
                                if (localPos.z < SternLocalOffsets[dupIdx].z) SternLocalOffsets[dupIdx] = new Vector3(localPos.x, 0f, localPos.z);
                            }
                            else if (SternCount < MaxHullBows)
                            {
                                SternLocalOffsets[SternCount++] = new Vector3(localPos.x, 0f, localPos.z);
                            }
                        }
                    }
                }
            }
            VanillaWakeSystems = (foundSystems != null && foundSystems.Count > 0)
                ? foundSystems.ToArray()
                : System.Array.Empty<ParticleSystem>();
            if (BowCount == 0)
            {
                BowLocalOffsets[0] = new Vector3(HullCenterLocalX, 0f, HullCenterLocalZ + HalfLength * 1.00f);
                BowCount = 1;
            }
            if (SternCount == 0)
            {
                for (int b = 0; b < BowCount; b++)
                {
                    SternLocalOffsets[b] = new Vector3(BowLocalOffsets[b].x, 0f, HullCenterLocalZ - HalfLength * 0.88f);
                }
                SternCount = BowCount;
            }
        }
        internal static int CollectWaveStamps(Vector3 camPos, Vector3 datumOrigin, ShipWaveStamp[] outStamps)
        {
            int count = 0;
            int maxOut = outStamps.Length;
            for (int i = ActiveShips.Count - 1; i >= 0; i--)
            {
                Ship s = ActiveShips[i];
                if ((object)s == null || (UnityEngine.Object)s == null || s.disabled || !s.gameObject.activeInHierarchy)
                {
                    if ((object)s != null && Table.TryGetValue(s, out ShipHullState deadSt) && !RetiredStates.Contains(deadSt))
                    {
                        RetiredStates.Add(deadSt);
                    }
                    ActiveSet.Remove(s);
                    ActiveShips.RemoveAt(i);
                    continue;
                }
                Transform tf = s.transform;
                Vector3 pos = tf.position;
                if (!Table.TryGetValue(s, out ShipHullState st))
                {
                    continue;
                }
                WaveField.GetLocalWaterSurfaceY(pos, 30f, out bool isInland);
                if (isInland)
                {
                    continue;
                }
                Vector3 fwd = tf.forward;
                float fLen = Mathf.Sqrt(fwd.x * fwd.x + fwd.z * fwd.z);
                if (fLen < 1e-4f) continue;
                float fx = fwd.x / fLen;
                float fz = fwd.z / fLen;
                float rx = fz;
                float rz = -fx;
                float fwdSpeed = s.rb != null ? Mathf.Max(0f, Vector3.Dot(s.rb.velocity, fwd)) : s.speed;
                float speedNorm = Mathf.Clamp01((fwdSpeed - 1.5f) / 11.5f);
                float speedCurve = speedNorm * speedNorm * (3f - 2f * speedNorm);
                float roughScale = 1f - 0.32f * Mathf.Clamp01((WaveField.CurrentSeaState - 5f) / 5f);
                float bowAmp = 1.45f * speedCurve * Mathf.Clamp(st.DisplacementScale, 0.65f, 2.4f) * roughScale;
                float troughDepth = 0.60f * speedCurve * Mathf.Clamp(st.DisplacementScale, 0.65f, 2.2f) * roughScale;
                float maxRad = st.HalfLength * 4.2f + 120f;
                float simNow = WaveField.SimTime;
                st.TrackDuration = Mathf.Lerp(28f, 52f, speedNorm);
                float hullBowAmp = st.BowCount > 1 ? (bowAmp * 0.78f) : bowAmp;
                bool isSunk = s.definition != null && tf.position.y < Datum.LocalSeaY - s.definition.spawnOffset.y;
                if (speedNorm > 0.02f && !isSunk)
                {
                    float spreadSpd = fwdSpeed * 0.19f;
                    float segStep = Mathf.Clamp(st.HalfBeam * 1.6f, 12f, 26f);
                    for (int b = 0; b < st.BowCount; b++)
                    {
                        Vector3 bowTipWorld = tf.TransformPoint(st.BowLocalOffsets[b]);
                        float bowTipGX = bowTipWorld.x - datumOrigin.x;
                        float bowTipGZ = bowTipWorld.z - datumOrigin.z;
                        int tCount = st.TrackCounts[b];
                        if (tCount == 0)
                        {
                            st.PushTrackPoint(b, bowTipGX, bowTipGZ, simNow, hullBowAmp, spreadSpd, speedNorm);
                        }
                        else
                        {
                            TrackPoint[] ring = st.TrackRings[b];
                            int tHead = st.TrackHeads[b];
                            ref TrackPoint headPt = ref ring[tHead];
                            float edx = bowTipGX - headPt.GlobalX;
                            float edz = bowTipGZ - headPt.GlobalZ;
                            float distFromHead = Mathf.Sqrt(edx * edx + edz * edz);
                            if (distFromHead >= 180f)
                            {
                                st.TrackCounts[b] = 0;
                                st.PushTrackPoint(b, bowTipGX, bowTipGZ, simNow, hullBowAmp, spreadSpd, speedNorm);
                            }
                            else if (tCount == 1)
                            {
                                if (distFromHead >= 1.5f)
                                {
                                    st.PushTrackPoint(b, bowTipGX, bowTipGZ, simNow, hullBowAmp, spreadSpd, speedNorm);
                                }
                            }
                            else
                            {
                                int prevIdx = (tHead - 1 + MaxTrackPoints) % MaxTrackPoints;
                                TrackPoint prevPt = ring[prevIdx];
                                float pdx = bowTipGX - prevPt.GlobalX;
                                float pdz = bowTipGZ - prevPt.GlobalZ;
                                float segLen = Mathf.Sqrt(pdx * pdx + pdz * pdz);
                                if (segLen >= segStep)
                                {
                                    st.PushTrackPoint(b, bowTipGX, bowTipGZ, simNow, hullBowAmp, spreadSpd, speedNorm);
                                }
                                else
                                {
                                    headPt.GlobalX = bowTipGX;
                                    headPt.GlobalZ = bowTipGZ;
                                    headPt.Time = simNow;
                                    headPt.BowAmp = hullBowAmp;
                                    headPt.SpreadSpeed = spreadSpd;
                                    headPt.SpeedNorm = speedNorm;
                                }
                            }
                        }
                    }
                }
                if (count >= maxOut)
                {
                    continue;
                }
                float dxCam = pos.x - camPos.x;
                float dzCam = pos.z - camPos.z;
                if (dxCam * dxCam + dzCam * dzCam > 3600f * 3600f)
                {
                    continue;
                }
                float seaY = Datum.LocalSeaY;
                Vector3 hullCenterWorld = tf.TransformPoint(new Vector3(st.HullCenterLocalX, 0f, st.HullCenterLocalZ));
                Vector3 bowWorld = tf.TransformPoint(new Vector3(st.HullCenterLocalX, 0f, st.HullCenterLocalZ + st.HalfLength * 0.88f));
                Vector3 sternWorld = tf.TransformPoint(new Vector3(st.HullCenterLocalX, 0f, st.HullCenterLocalZ - st.HalfLength * 0.88f));
                float shipGX = hullCenterWorld.x - datumOrigin.x;
                float shipGZ = hullCenterWorld.z - datumOrigin.z;
                float meanWaveY = WaveField.SampleHeight(shipGX, shipGZ);
                float bowWaveY = WaveField.SampleHeight(bowWorld.x - datumOrigin.x, bowWorld.z - datumOrigin.z);
                float sternWaveY = WaveField.SampleHeight(sternWorld.x - datumOrigin.x, sternWorld.z - datumOrigin.z);
                float draftRef = Mathf.Max(st.Draft, 2.5f);
                float bowImm = Mathf.Clamp(((seaY + bowWaveY + draftRef * 0.85f) - bowWorld.y) / (draftRef * 0.95f), 0f, 1.85f);
                float midImm = Mathf.Clamp(((seaY + meanWaveY + draftRef * 0.90f) - hullCenterWorld.y) / (draftRef * 0.95f), 0f, 1.65f);
                float sternImm = Mathf.Clamp(((seaY + sternWaveY + draftRef * 0.85f) - sternWorld.y) / (draftRef * 0.95f), 0f, 1.65f);
                float rollRate = (s.rb != null) ? Vector3.Dot(s.rb.angularVelocity, tf.forward) : 0f;
                outStamps[count++] = new ShipWaveStamp
                {
                    ShipRef = s,
                    HullCenterLocalX = st.HullCenterLocalX,
                    HullCenterLocalZ = st.HullCenterLocalZ,
                    GlobalX = shipGX,
                    GlobalZ = shipGZ,
                    FwdX = fx,
                    FwdZ = fz,
                    RightX = rx,
                    RightZ = rz,
                    HalfLength = st.HalfLength,
                    HalfBeam = st.HalfBeam,
                    ForwardSpeed = fwdSpeed,
                    SpeedNorm = speedNorm,
                    DisplacementScale = st.DisplacementScale,
                    BowCrestAmp = bowAmp,
                    TroughDepth = troughDepth,
                    BowPlungeAmp = st.SmoothedBowPlunge * roughScale,
                    RadiationAmp = Mathf.Clamp(Mathf.Abs(st.SmoothedHeaveVel) * 0.14f * st.DisplacementScale, 0f, 0.55f),
                    MeanWaveY = meanWaveY,
                    BowImmersion = bowImm,
                    MidImmersion = midImm,
                    SternImmersion = sternImm,
                    HullRollRate = rollRate,
                    HeaveVel = st.SmoothedHeaveVel,
                    MaxRadiusSq = maxRad * maxRad,
                    BowCount = st.BowCount,
                    BowX0 = st.BowCount > 0 ? st.BowLocalOffsets[0].x - st.HullCenterLocalX : 0f,
                    BowX1 = st.BowCount > 1 ? st.BowLocalOffsets[1].x - st.HullCenterLocalX : 0f,
                    BowX2 = st.BowCount > 2 ? st.BowLocalOffsets[2].x - st.HullCenterLocalX : 0f
                };
            }
            return count;
        }
    }
}