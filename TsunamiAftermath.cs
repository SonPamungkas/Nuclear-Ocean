using NuclearOption.Effects;
using UnityEngine;
using UnityEngine.Rendering;
namespace NuclearOcean
{
    internal static class TsunamiAftermath
    {
        private const float StampTexels = 2f;    
        private struct Front
        {
            public Vector2 Centre;
            public float PaintedRadius;
        }
        private static readonly Front[] Fronts = new Front[NuclearOceanOverlaySystem.MaxExplosions];
        internal static void Update()
        {
            BlastManager blasts = SceneSingleton<BlastManager>.i;
            if ((UnityEngine.Object)blasts == null || (UnityEngine.Object)blasts.Texture == null) return;
            float texel = blasts.mapSettings.MapSize.x / blasts.Texture.width;
            for (int i = 0; i < NuclearOceanOverlaySystem.MaxExplosions; i++)
            {
                if (!NuclearOceanOverlaySystem.TryGetTsunami(i, out float gx, out float gz, out float radius, out float height, out _, out _)) continue;
                ref Front front = ref Fronts[i];
                if (front.Centre.x != gx || front.Centre.y != gz) front = new Front { Centre = new Vector2(gx, gz) };
                if (radius - front.PaintedRadius < texel) continue;
                CommandBuffer cmd = CommandBufferPool.Get("NO_TsunamiScorch");
                int stamps = 0;
                while (radius - front.PaintedRadius >= texel)
                {
                    front.PaintedRadius += texel;
                    stamps += Paint(cmd, blasts, front.Centre, front.PaintedRadius, texel, height);
                }
                if (stamps > 0)
                {
                    Graphics.ExecuteCommandBuffer(cmd);
                    DetailRenderer.DatumShifted = true;   
                    if (NuclearOceanPlugin.IsDebugLogging) NuclearOceanPlugin.Log.LogInfo($"[Aftermath] r={front.PaintedRadius:F0} stamps={stamps} texel={texel:F0}");
                }
                CommandBufferPool.Release(cmd);
            }
        }
        private static int Paint(CommandBuffer cmd, BlastManager blasts, Vector2 centre, float radius, float texel, float height)
        {
            Vector3 origin = Datum.originPosition;
            float seaY = Datum.LocalSeaY;
            int points = Mathf.CeilToInt(2f * Mathf.PI * radius / texel);
            int stamps = 0;
            for (int i = 0; i < points; i++)
            {
                float angle = 2f * Mathf.PI * i / points;
                float x = centre.x + Mathf.Cos(angle) * radius, z = centre.y + Mathf.Sin(angle) * radius;
                if (!Physics.Raycast(new Vector3(x + origin.x, seaY + 3000f, z + origin.z), Vector3.down, out RaycastHit hit, 3000f, PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore) ||
                    hit.point.y <= seaY || hit.point.y > seaY + height) continue;
                blasts.DrawBlast(cmd, new BlastManager.DetailBlast(new GlobalPosition(x, 0f, z), texel * StampTexels));
                stamps++;
            }
            return stamps;
        }
    }
}