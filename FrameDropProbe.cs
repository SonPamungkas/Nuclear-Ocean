using UnityEngine;
namespace NuclearOcean
{
    internal static class FrameDropProbe
    {
        private const float PhaseS = 4f, SettleS = 1f, ArmS = 3f, PauseS = 60f;
        private static readonly string[] Names = { "all on", "one mirror", "no renders", "no renders, no lake overlay", "all on again" };
        private static readonly FrameTiming[] Timings = new FrameTiming[1];
        private static int _phase = -1, _runs, _frames, _cpuSamples, _gpuSamples, _gcStart, _mirrorSum;
        private static float _phaseStart, _armedSince = -1f, _nextRun, _seconds, _worst;
        private static double _cpu, _gpu;
        private static long _modTicks;
        private static Vector3 _startPos;
        internal static bool OneMirror => _phase == 1;
        internal static bool NoRenders => _phase == 2 || _phase == 3;
        internal static bool NoLakeOverlay => _phase == 3;
        internal static void AddModTicks(long ticks) => _modTicks += ticks;
        internal static void Tick(Camera cam, int lakeMirrors)
        {
            float now = Time.unscaledTime;
            if (!NuclearOceanPlugin.IsDebugLogging)
            {
                _phase = -1;
                return;
            }
            if (_phase < 0)
            {
                if (lakeMirrors < 2 || _runs >= 3 || now < _nextRun) _armedSince = -1f;
                else if (_armedSince < 0f) _armedSince = now;
                else if (now - _armedSince >= ArmS) Begin(0, cam, now);
                return;
            }
            if (now - _phaseStart < SettleS)
            {
                Reset(cam);
                return;
            }
            float dt = Time.unscaledDeltaTime;
            _frames++;
            _seconds += dt;
            _worst = Mathf.Max(_worst, dt);
            _mirrorSum += lakeMirrors;
            FrameTimingManager.CaptureFrameTimings();
            if (FrameTimingManager.GetLatestTimings(1, Timings) > 0)
            {
                if (Timings[0].cpuFrameTime > 0.0) { _cpu += Timings[0].cpuFrameTime; _cpuSamples++; }
                if (Timings[0].gpuFrameTime > 0.0) { _gpu += Timings[0].gpuFrameTime; _gpuSamples++; }
            }
            if (now - _phaseStart < PhaseS) return;
            string cpu = _cpuSamples > 0 ? (_cpu / _cpuSamples).ToString("F1") : "n/a";
            string gpu = _gpuSamples > 0 ? (_gpu / _gpuSamples).ToString("F1") : "n/a";
            double modMs = _modTicks * 1000.0 / System.Diagnostics.Stopwatch.Frequency / _frames;
            NuclearOceanPlugin.Log?.LogInfo(
                $"[FrameDrop] run={_runs + 1} phase='{Names[_phase]}' fps={_frames / _seconds:F1} frameMs={_seconds * 1000f / _frames:F1} worstMs={_worst * 1000f:F0} " +
                $"modCpuMs={modMs:F1} cpuMs={cpu} gpuMs={gpu} gc={System.GC.CollectionCount(0) - _gcStart} mirrors={(float)_mirrorSum / _frames:F1} " +
                $"moved={Vector3.Distance(cam.transform.position, _startPos):F0}m screen={cam.pixelWidth}x{cam.pixelHeight}");
            if (_phase + 1 < Names.Length)
            {
                Begin(_phase + 1, cam, now);
                return;
            }
            _phase = -1;
            _runs++;
            _armedSince = -1f;
            _nextRun = now + PauseS;
        }
        private static void Begin(int phase, Camera cam, float now)
        {
            _phase = phase;
            _phaseStart = now;
            Reset(cam);
        }
        private static void Reset(Camera cam)
        {
            _frames = _cpuSamples = _gpuSamples = _mirrorSum = 0;
            _seconds = _worst = 0f;
            _cpu = _gpu = 0.0;
            _modTicks = 0;
            _gcStart = System.GC.CollectionCount(0);
            _startPos = cam.transform.position;
        }
    }
}