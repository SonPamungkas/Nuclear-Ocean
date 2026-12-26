using System;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using UnityEngine;
namespace NuclearOcean
{
    internal static class TsunamiSpray
    {
        private const int PoolSize = 16;
        private const float SpacingM = 450f;     
        private const float ViewRangeM = 6000f;
        private const float MinWaveHeightM = 3f;
        private static readonly ParticleSystem[] Pool = new ParticleSystem[PoolSize];
        private static readonly bool[] Used = new bool[PoolSize];
        private static Material _water;
        internal static void Update(Camera cam)
        {
            Array.Clear(Used, 0, PoolSize);
            Vector3 camPos = cam.transform.position;
            Vector3 origin = Datum.originPosition;
            for (int i = 0; i < NuclearOceanOverlaySystem.MaxExplosions; i++)
            {
                if (!NuclearOceanOverlaySystem.TryGetTsunami(i, out float gx, out float gz, out float radius, out float height, out float speed, out float lead) ||
                    height < MinWaveHeightM) continue;
                float cx = gx + origin.x, cz = gz + origin.z;
                float toCamX = camPos.x - cx, toCamZ = camPos.z - cz;
                if (Mathf.Abs(Mathf.Sqrt(toCamX * toCamX + toCamZ * toCamZ) - radius) > ViewRangeM) continue;
                int around = Mathf.Max(1, Mathf.FloorToInt(2f * Mathf.PI * radius / SpacingM));
                float step = 2f * Mathf.PI / around;
                int nearest = Mathf.RoundToInt(Mathf.Atan2(toCamZ, toCamX) / step);
                int count = Mathf.Min(around, PoolSize);
                for (int k = 0; k < count; k++)
                {
                    int index = ((nearest - count / 2 + k) % around + around) % around;
                    int slot = index % PoolSize;
                    for (int probe = 0; probe < PoolSize && Used[slot]; probe++) slot = (slot + 1) % PoolSize;
                    if (Used[slot]) return;
                    float angle = index * step;
                    Vector3 outward = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
                    Vector3 position = new Vector3(cx + outward.x * (radius + lead), origin.y + height * 0.5f, cz + outward.z * (radius + lead));
                    Place(slot, position, outward, speed, height);
                }
            }
            for (int i = 0; i < PoolSize; i++)
            {
                if (!Used[i] && (UnityEngine.Object)Pool[i] != null && Pool[i].isEmitting)
                {
                    Pool[i].Stop(false, ParticleSystemStopBehavior.StopEmitting);
                }
            }
        }
        private static void Place(int slot, Vector3 position, Vector3 outward, float speed, float height)
        {
            Used[slot] = true;
            if ((UnityEngine.Object)Pool[slot] == null) Pool[slot] = Build();
            Pool[slot].transform.SetPositionAndRotation(position, Quaternion.LookRotation(outward));
            ParticleSystem.MainModule main = Pool[slot].main;
            main.startSize = height;            
            ParticleSystem.VelocityOverLifetimeModule ride = Pool[slot].velocityOverLifetime;
            ride.enabled = true;
            ride.space = ParticleSystemSimulationSpace.World;
            ride.x = outward.x * speed;
            ride.y = 0f;
            ride.z = outward.z * speed;
            if (!Pool[slot].isEmitting) Pool[slot].Play(false);
        }
        private static ParticleSystem Build()
        {
            GameObject go = new GameObject("NO_BreachSpray");
            ParticleSystem ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            ParticleSystem.MainModule main = ps.main;
            main.duration = 0.2f;
            main.loop = true;
            main.playOnAwake = false;
            main.scalingMode = ParticleSystemScalingMode.Local;
            main.simulationSpace = ParticleSystemSimulationSpace.Custom;
            main.customSimulationSpace = Datum.origin;
            main.maxParticles = 1000;
            main.gravityModifier = 0f;
            main.startLifetime = new ParticleSystem.MinMaxCurve(2f, 3f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(2f, 8f);
            main.startRotation = new ParticleSystem.MinMaxCurve(-Mathf.PI, Mathf.PI);
            main.flipRotation = 0.5f;
            main.startColor = new Color(0.6226f, 0.6226f, 0.6226f, 1f);
            ParticleSystem.EmissionModule emission = ps.emission;
            emission.rateOverTime = 60f;
            ParticleSystem.ShapeModule shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Rectangle;
            shape.scale = new Vector3(SpacingM, 1f, 1f);
            shape.randomDirectionAmount = 0.05f;
            ParticleSystem.SizeOverLifetimeModule size = ps.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
                new Keyframe(0f, 0.1355f, 1.1247f, 1.1247f), new Keyframe(1f, 1f, 0.0742f, 0.0742f)));
            ParticleSystem.ColorOverLifetimeModule color = ps.colorOverLifetime;
            color.enabled = true;
            Gradient fade = new Gradient();
            fade.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.1916f), new GradientAlphaKey(0f, 1f) });
            color.color = fade;
            ParticleSystem.RotationOverLifetimeModule spin = ps.rotationOverLifetime;
            spin.enabled = true;
            spin.z = 0.1745f;
            ParticleSystemRenderer renderer = go.GetComponent<ParticleSystemRenderer>();
            if ((object)_water == null) _water = CreateMaterial("spray_water", 256, 2997);
            renderer.sharedMaterial = _water;
            renderer.sortMode = ParticleSystemSortMode.OldestInFront;
            renderer.maxParticleSize = 1f;
            return ps;
        }
        private static Material CreateMaterial(string textureName, int size, int queue)
        {
            Material mat = NuclearOceanRenderer.CreateTransparentUnlitMaterial("NO_" + textureName, queue, out bool usesBaseMap);
            if ((object)mat == null) return null;
            Shader lit = Shader.Find("Universal Render Pipeline/Particles/Lit");
            if ((object)lit != null) mat.shader = lit;
            mat.renderQueue = queue;
            NuclearOceanRenderer.SetMatTexture(mat, usesBaseMap, LoadTexture(textureName, size));
            return mat;
        }
        private static Texture2D LoadTexture(string name, int size)
        {
            byte[] pixels = new byte[size * size * 4];
            Assembly asm = Assembly.GetExecutingAssembly();
            string resource = Array.Find(asm.GetManifestResourceNames(), n => n.EndsWith(name + ".bgra.gz", StringComparison.Ordinal));
            using (Stream stream = asm.GetManifestResourceStream(resource))
            using (GZipStream unzip = new GZipStream(stream, CompressionMode.Decompress))
            {
                for (int read = 0, n; read < pixels.Length && (n = unzip.Read(pixels, read, pixels.Length - read)) > 0; read += n) { }
            }
            Texture2D texture = new Texture2D(size, size, TextureFormat.BGRA32, mipChain: true)
            {
                name = name,
                wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.HideAndDontSave
            };
            texture.SetPixelData(pixels, 0);
            texture.Apply(updateMipmaps: true, makeNoLongerReadable: true);
            return texture;
        }
    }
}