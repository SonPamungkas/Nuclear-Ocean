using System.Collections.Generic;
using UnityEngine;
namespace NuclearOcean
{
    internal sealed class WaterVisibility
    {
        internal const int None = -2;
        internal const int Sea = -1;
        private const int Columns = 32, Rows = 18, Rays = Columns * Rows;
        private const int RaysPerFrame = 96;
        private const float MaxDistanceM = 25000f;
        private const float SwitchRatio = 1.25f;  
        internal const int Slots = 4;             
        private const int KeepSweeps = 10;        
        private readonly Vector3[] _corners = new Vector3[4];
        private readonly int[] _hits = new int[Rays]; 
        private int _next;
        private readonly int[] _targets = { None, None, None, None };
        private readonly int[] _counts = new int[Slots];
        private readonly int[] _missed = new int[Slots];
        internal IReadOnlyList<int> Targets => _targets;
        internal void Update(Camera cam, float seaY, bool seaEnabled, InlandWaterSurface lakes)
        {
            cam.CalculateFrustumCorners(new Rect(0f, 0f, 1f, 1f), 1f, Camera.MonoOrStereoscopicEye.Mono, _corners);
            Transform camT = cam.transform;
            Vector3 origin = camT.position;
            for (int n = 0; n < RaysPerFrame && _next < Rays; n++, _next++)
            {
                float u = (_next % Columns + 0.5f) / Columns;
                float v = (_next / Columns + 0.5f) / Rows;
                Vector3 local = Vector3.Lerp(Vector3.Lerp(_corners[0], _corners[3], u), Vector3.Lerp(_corners[1], _corners[2], u), v);
                _hits[_next] = Cast(origin, camT.TransformDirection(local).normalized, seaY, seaEnabled, lakes);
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
            if ((water == Sea || (lakes != null && lakes.IsBuried(water))) && Physics.Raycast(origin, dir, distance - 1f, PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore))
            {
                return None;
            }
            return water;
        }
        private void Pick(InlandWaterSurface lakes)
        {
            for (int s = 0; s < Slots; s++)
            {
                if (_targets[s] == None) continue;
                _counts[s] = Count(_targets[s], lakes);
                if (_counts[s] > 0) _missed[s] = 0;
                else if (++_missed[s] >= KeepSweeps) Set(s, None);
            }
            for (int pass = 0; pass < Slots; pass++)
            {
                int best = None, bestCount = 0;
                for (int i = 0; i < Rays; i++)
                {
                    int candidate = _hits[i];
                    if (candidate == None || Covered(candidate, lakes) || (i > 0 && candidate == _hits[i - 1])) continue;
                    int count = Count(candidate, lakes);
                    if (count > bestCount) { best = candidate; bestCount = count; }
                }
                if (best == None) return;
                int slot = 0; 
                for (int s = 0; s < Slots; s++)
                {
                    if (_targets[s] == None) { slot = s; break; }
                    if (_counts[s] < _counts[slot]) slot = s;
                }
                if (_targets[slot] != None && bestCount <= _counts[slot] * SwitchRatio) return;
                Set(slot, best);
                _counts[slot] = bestCount;
                _missed[slot] = 0;
            }
        }
        private void Set(int slot, int water)
        {
            if (NuclearOceanPlugin.IsDebugLogging)
            {
                NuclearOceanPlugin.Log?.LogInfo($"[WaterSwitch] frame={Time.frameCount} slot{slot} {_targets[slot]}->{water}");
            }
            _targets[slot] = water;
        }
        private int Count(int water, InlandWaterSurface lakes)
        {
            int count = 0;
            for (int i = 0; i < Rays; i++)
            {
                if (Same(water, _hits[i], lakes)) count++;
            }
            return count;
        }
        private bool Covered(int water, InlandWaterSurface lakes)
        {
            for (int s = 0; s < Slots; s++)
            {
                if (_targets[s] != None && Same(_targets[s], water, lakes)) return true;
            }
            return false;
        }
        private static bool Same(int a, int b, InlandWaterSurface lakes)
        {
            if (a == b) return true;
            return a >= 0 && b >= 0 && lakes != null && lakes.SameSheet(a, b);
        }
    }
}