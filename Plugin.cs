using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using System;
namespace NuclearOcean
{
    [BepInPlugin(PluginGuid, PluginName, PluginVersion)]
    public sealed class NuclearOceanPlugin : BaseUnityPlugin
    {
        public const string PluginGuid = "neutral.nuclearocean";
        public const string PluginName = "Nuclear Ocean";
        public const string PluginVersion = "1.0.2";
        internal static ManualLogSource Log { get; private set; }
        internal static NuclearOceanPlugin Instance { get; private set; }
        internal static ConfigEntry<bool> PhysicsEnabled;
        internal static ConfigEntry<float> TiltFactor;
        internal static ConfigEntry<float> PitchFactor;
        internal static ConfigEntry<float> SubmergedDrag;
        internal static ConfigEntry<float> AngularDampingMultiplier;
        internal static ConfigEntry<bool> SeaStateSpeedPenalty;
        internal static ConfigEntry<bool> ProtectWaveCapsizing;
        internal static ConfigEntry<bool> TsunamiEnabled;
        internal static ConfigEntry<bool> UnlimitedTsunamiDestructionPerFrame;
        internal static ConfigEntry<bool> VisualEnabled;
        internal static ConfigEntry<bool> ReservoirVisualEnabled;
        internal static ConfigEntry<bool> SuppressVanillaOcean;
        internal static ConfigEntry<int> OceanDetail;
        internal static ConfigEntry<float> SpecularRoughness;
        internal static ConfigEntry<float> SpecularIntensity;
        internal static ConfigEntry<float> FresnelPower;
        internal static ConfigEntry<float> MinFresnel;
        internal static ConfigEntry<float> FoamIntensity;
        internal static ConfigEntry<float> FoamTex0Scale;
        internal static ConfigEntry<float> FoamTex0ScrollSpeed;
        internal static ConfigEntry<float> Choppyness;
        internal static ConfigEntry<float> FoamAmount;
        internal static ConfigEntry<float> FoamCoverage;
        internal static ConfigEntry<float> WaveAge;
        internal static ConfigEntry<float> WaveSpeed;
        internal static ConfigEntry<float> GridScale;
        internal static ConfigEntry<float> WaveSmoothing;
        internal static ConfigEntry<float> FoamSmoothing;
        internal static ConfigEntry<bool> ReflectionsEnabled;
        internal static ConfigEntry<int> ReflectionResolution;
        internal static ConfigEntry<int> BlurIterations;
        internal static ConfigEntry<float> ReflectionIntensity;
        internal static ConfigEntry<float> ReflectionDistortion;
        internal static ConfigEntry<float> PoolSceneryRadius;
        internal static ConfigEntry<float> ClipPlaneOffset;
        internal static ConfigEntry<bool> RenderTerrain;
        internal static ConfigEntry<bool> RenderEffects;
        internal static ConfigEntry<float> OverlayFoamMaxAlpha;
        internal static ConfigEntry<float> SternFoamAlpha;
        internal static ConfigEntry<float> HullFoamAlpha;
        internal static ConfigEntry<bool> ShockwaveWaterRingEnabled;
        internal static ConfigEntry<bool> DownwashOverlayEnabled;
        internal static ConfigEntry<bool> SplashOverlaysEnabled;
        internal static ConfigEntry<float> ShoreHeightAlpha;
        internal static ConfigEntry<float> ShoreNormalAlpha;
        internal static ConfigEntry<float> ShoreEdgeFoamAlpha;
        internal static ConfigEntry<bool> Enabled;
        internal static ConfigEntry<bool> AutoSeaStateFromWeather;
        internal static ConfigEntry<int> SeaState;
        internal static ConfigEntry<bool> DebugLogging;
        internal static bool IsEnabled => Enabled == null || Enabled.Value;
        internal static bool IsPhysicsEnabled => IsEnabled && (PhysicsEnabled == null || PhysicsEnabled.Value);
        internal static bool IsVisualEnabled => IsEnabled && (VisualEnabled == null || VisualEnabled.Value);
        internal static bool IsReservoirVisualEnabled => IsVisualEnabled && (ReservoirVisualEnabled == null || ReservoirVisualEnabled.Value);
        internal static bool IsTsunamiEnabled => IsPhysicsEnabled && (TsunamiEnabled == null || TsunamiEnabled.Value);
        internal static bool IsSuppressVanillaOcean => SuppressVanillaOcean == null || SuppressVanillaOcean.Value;
        internal static bool IsAutoSeaState => AutoSeaStateFromWeather != null && AutoSeaStateFromWeather.Value;
        internal static int SeaStateValue => SeaState != null ? SeaState.Value : 4;
        internal static int OceanDetailValue => OceanDetail != null ? OceanDetail.Value : 1;
        internal static bool IsDebugLogging => DebugLogging != null && DebugLogging.Value;
        internal static bool IsVisualWavesEnabled => IsVisualEnabled;
        internal static float SpecularRoughnessValue => SpecularRoughness != null ? SpecularRoughness.Value : 0.2f;
        internal static float SpecularIntensityValue => SpecularIntensity != null ? SpecularIntensity.Value : 0.1f;
        internal static float FresnelPowerValue => FresnelPower != null ? FresnelPower.Value : 10.0f;
        internal static float MinFresnelValue => MinFresnel != null ? MinFresnel.Value : 0.3043478f;
        internal static float FoamIntensityValue => FoamIntensity != null ? FoamIntensity.Value : 3.0f;
        internal static float FoamIntensityNorm => FoamIntensityValue / 2.25f;
        internal static float FoamTex0ScaleValue => FoamTex0Scale != null ? FoamTex0Scale.Value : 4.0f;
        internal static float FoamTex0ScrollSpeedValue => FoamTex0ScrollSpeed != null ? FoamTex0ScrollSpeed.Value : 0.01f;
        internal static float ChoppynessValue => Choppyness != null ? Choppyness.Value : 1.0f;
        internal static float FoamAmountValue => FoamAmount != null ? FoamAmount.Value : 6.0f;
        internal static float FoamCoverageValue => FoamCoverage != null ? FoamCoverage.Value : 0.5f;
        internal static float WaveAgeValue => WaveAge != null ? WaveAge.Value : 0.5f;
        internal static float WaveSpeedValue => WaveSpeed != null ? WaveSpeed.Value : 0.55f;
        internal static float GridScaleValue => GridScale != null ? GridScale.Value : 0.1f;
        internal static float WaveSmoothingValue => WaveSmoothing != null ? WaveSmoothing.Value : 1.0f;
        internal static float FoamSmoothingValue => FoamSmoothing != null ? FoamSmoothing.Value : 2.0f;
        internal static bool IsReflectionsEnabled => ReflectionsEnabled == null || ReflectionsEnabled.Value;
        internal static int ReflectionResolutionValue => ReflectionResolution != null ? ReflectionResolution.Value : 2;
        internal static int BlurIterationsValue => BlurIterations != null ? BlurIterations.Value : 0;
        internal static float ReflectionIntensityValue => ReflectionIntensity != null ? ReflectionIntensity.Value : 0.25f;
        internal static float ReflectionDistortionValue => ReflectionDistortion != null ? ReflectionDistortion.Value : 0.0f;
        internal static float ClipPlaneOffsetValue => ClipPlaneOffset != null ? ClipPlaneOffset.Value : 0.5f;
        internal static float PoolSceneryRadiusM => PoolSceneryRadius != null ? PoolSceneryRadius.Value : 1000f;
        internal static bool IsRenderTerrain => RenderTerrain == null || RenderTerrain.Value;
        internal static bool IsRenderEffects => RenderEffects == null || RenderEffects.Value;
        internal static float TiltFactorValue => TiltFactor != null ? TiltFactor.Value : 2.0f;
        internal static float PitchFactorValue => PitchFactor != null ? PitchFactor.Value : 0.0f;
        internal static float SubmergedDragValue => SubmergedDrag != null ? SubmergedDrag.Value : 25.0f;
        internal static float AngularDampingMultValue => AngularDampingMultiplier != null ? AngularDampingMultiplier.Value : 2.0f;
        internal static bool IsSeaStateSpeedPenalty => SeaStateSpeedPenalty == null || SeaStateSpeedPenalty.Value;
        internal static bool IsProtectWaveCapsizing => ProtectWaveCapsizing == null || ProtectWaveCapsizing.Value;
        internal static float OverlayFoamMaxAlphaValue => OverlayFoamMaxAlpha != null ? OverlayFoamMaxAlpha.Value : 2.0f;
        internal static float SternFoamAlphaValue => SternFoamAlpha != null ? SternFoamAlpha.Value : 2.0f;
        internal static float HullFoamAlphaValue => HullFoamAlpha != null ? HullFoamAlpha.Value : 2.0f;
        internal static bool IsShockwaveWaterRingEnabled => ShockwaveWaterRingEnabled == null || ShockwaveWaterRingEnabled.Value;
        internal static bool IsDownwashOverlayEnabled => DownwashOverlayEnabled == null || DownwashOverlayEnabled.Value;
        internal static bool IsSplashOverlaysEnabled => SplashOverlaysEnabled == null || SplashOverlaysEnabled.Value;
        internal static bool IsUnlimitedTsunamiDestruction => UnlimitedTsunamiDestructionPerFrame == null || UnlimitedTsunamiDestructionPerFrame.Value;
        internal static float ShoreHeightAlphaValue => ShoreHeightAlpha != null ? ShoreHeightAlpha.Value : 0.9f;
        internal static float ShoreNormalAlphaValue => ShoreNormalAlpha != null ? ShoreNormalAlpha.Value : 0.8f;
        internal static float ShoreEdgeFoamAlphaValue => ShoreEdgeFoamAlpha != null ? ShoreEdgeFoamAlpha.Value : 3.0f;
        private Harmony _harmony;
        private void Awake()
        {
            Instance = this;
            Log = Logger;
            BindConfiguration();
            NuclearOceanAssetLoader.Initialize();
            _harmony = new Harmony(PluginGuid);
            try
            {
                _harmony.PatchAll(typeof(NuclearOceanPlugin).Assembly);
                int patchedCount = 0;
                foreach (var _ in _harmony.GetPatchedMethods()) patchedCount++;
                Log.LogInfo($"{PluginName} v{PluginVersion} loaded ({patchedCount} Harmony patches, {NuclearOceanAssetLoader.LoadedTextureCount} Nuclear Ocean GPU textures, {NuclearOceanAssetLoader.LightingBandCount} environment lighting bands).");
            }
            catch (Exception ex)
            {
                Log.LogError($"Failed to apply Harmony patches: {ex}");
            }
        }
        private void OnDestroy()
        {
            try
            {
                _harmony?.UnpatchSelf();
            }
            catch (Exception ex)
            {
                Log?.LogError($"Error unpatching Harmony: {ex}");
            }
            NuclearOceanRenderer.DestroyAll();
            NuclearOceanAssetLoader.DisposeAll();
            ShipHullState.ClearActiveRegistry();
            NuclearOceanOverlaySystem.Clear();
            WaveField.Reset();
            Instance = null;
        }
        private void BindConfiguration()
        {
            PhysicsEnabled = Config.Bind("1. Physics", "PhysicsEnabled", true,
                "Enable ocean buoyancy, wave-aware ship hydrodynamics, container drift, and tsunami physics/damage (disable for visual-only mode on Inland maps).");
            TiltFactor = Config.Bind("1. Physics", "TiltFactor", 2.0f,
                new ConfigDescription("Turn-heel strength (Spruance DD = 2.0, Austin LPD = 2.4, Nimitz CVN = 7.0, PT = 0.6).",
                    new AcceptableValueRange<float>(0f, 7f)));
            PitchFactor = Config.Bind("1. Physics", "PitchFactor", 0.0f,
                new ConfigDescription("Speed-trim strength (warships = 0.0, planing PT boats = -4.0).",
                    new AcceptableValueRange<float>(-5f, 5f)));
            SubmergedDrag = Config.Bind("1. Physics", "SubmergedDrag", 25.0f,
                new ConfigDescription("Heave/roll/pitch hydrodynamic damping (default = 25.0).",
                    new AcceptableValueRange<float>(0f, 50f)));
            AngularDampingMultiplier = Config.Bind("1. Physics", "AngularDampingMultiplier", 2.0f,
                new ConfigDescription("Angular damping multiplier relative to SubmergedDrag (60Hz default = 2.0 -> 50.0).",
                    new AcceptableValueRange<float>(0.5f, 3f)));
            SeaStateSpeedPenalty = Config.Bind("1. Physics", "SeaStateSpeedPenalty", true,
                "Apply gentle head-wave resistance in rough seas (SeaState > 4).");
            ProtectWaveCapsizing = Config.Bind("1. Physics", "ProtectWaveCapsizing", true,
                "Replace Nuclear Option's flat-sea sink check with wave-aware buoyancy & capsize limits.");
            TsunamiEnabled = Config.Bind("1. Physics", "TsunamiEnabled", true,
                "Enable water-nuclear tsunami soliton waves and coastal infrastructure/building destruction.");
            UnlimitedTsunamiDestructionPerFrame = Config.Bind("1. Physics", "UnlimitedTsunamiDestructionPerFrame", true,
                "Remove the per-tick tsunami building destruction cap (5 units / 12 scenery per tick) so entire coastal cities collapse immediately.");
            VisualEnabled = Config.Bind("2. Visual", "VisualEnabled", true,
                "Enable Nuclear Ocean visual surface, planar reflections, foam, ship wakes, and ship deformed wake (disable for physics-only mode).");
            ReservoirVisualEnabled = Config.Bind("2. Visual", "ReservoirVisualEnabled", true,
                "Apply Nuclear Ocean URP water surface and planar reflections to elevated inland reservoirs, lakes, rivers, and flood water.");
            SuppressVanillaOcean = Config.Bind("2. Visual", "SuppressVanillaOcean", true,
                "Hide Nuclear Option's vanilla oceanPlane (WaterMat), oceanUnderlay (OceanUnderlay), and beach Surf meshes.");
            OceanDetail = Config.Bind("2. Visual", "OceanDetail", 1,
                new ConfigDescription("Ocean visual quality preset (1 = Low [Default], 2 = Medium, 3 = High, 4 = Ultra, 5 = Extreme).",
                    new AcceptableValueRange<int>(1, 5)));
            SpecularRoughness = Config.Bind("2. Visual", "SpecularRoughness", 0.2f,
                new ConfigDescription("Ocean specularRoughness (default = 0.2; lower = glossier water sheen).",
                    new AcceptableValueRange<float>(0f, 1f)));
            SpecularIntensity = Config.Bind("2. Visual", "SpecularIntensity", 0.1f,
                new ConfigDescription("Ocean specularIntensity (default = 0.1).",
                    new AcceptableValueRange<float>(0f, 1f)));
            FresnelPower = Config.Bind("2. Visual", "FresnelPower", 10.0f,
                new ConfigDescription("Ocean fresnelPower (default = 10.0; controls grazing-angle reflection ramp).",
                    new AcceptableValueRange<float>(0.5f, 10f)));
            MinFresnel = Config.Bind("2. Visual", "MinFresnel", 0.3043478f,
                new ConfigDescription("Ocean minFresnel (default = 0.3043478; minimum reflection looking straight down).",
                    new AcceptableValueRange<float>(0f, 1f)));
            FoamIntensity = Config.Bind("2. Visual", "FoamIntensity", 3.0f,
                new ConfigDescription("Ocean foamIntensity (default = 3.0; 0 disables ocean & wake foam).",
                    new AcceptableValueRange<float>(0f, 3f)));
            FoamTex0Scale = Config.Bind("2. Visual", "FoamTex0Scale", 4.0f,
                new ConfigDescription("Ocean foamTexture0.scale (default = 4.0 for WaterBubbles).",
                    new AcceptableValueRange<float>(0.1f, 4f)));
            FoamTex0ScrollSpeed = Config.Bind("2. Visual", "FoamTex0ScrollSpeed", 0.01f,
                new ConfigDescription("Ocean foamTexture0.scrollSpeed (default = 0.01 -> 0.672 m/s).",
                    new AcceptableValueRange<float>(0f, 0.1f)));
            Choppyness = Config.Bind("2. Visual", "Choppyness", 1.0f,
                new ConfigDescription("WaveSpectrum choppyness (default = 1.0; MAX = 1.2).",
                    new AcceptableValueRange<float>(0f, 1.2f)));
            FoamAmount = Config.Bind("2. Visual", "FoamAmount", 6.0f,
                new ConfigDescription("WaveSpectrum foamAmount Jacobian multiplier (default = 6.0; MAX = 6.0).",
                    new AcceptableValueRange<float>(0f, 6f)));
            FoamCoverage = Config.Bind("2. Visual", "FoamCoverage", 0.5f,
                new ConfigDescription("WaveSpectrum foamCoverage Jacobian threshold (default = 0.5; MAX = 0.5).",
                    new AcceptableValueRange<float>(0f, 0.5f)));
            WaveAge = Config.Bind("2. Visual", "WaveAge", 0.5f,
                new ConfigDescription("WaveSpectrum waveAge (default = 0.5 = young steep wind sea; 1.0 = mature swell).",
                    new AcceptableValueRange<float>(0.5f, 1f)));
            WaveSpeed = Config.Bind("2. Visual", "WaveSpeed", 0.55f,
                new ConfigDescription("WaveSpectrum waveSpeed phase speed multiplier (default = 0.55).",
                    new AcceptableValueRange<float>(0f, 10f)));
            GridScale = Config.Bind("2. Visual", "GridScale", 0.1f,
                new ConfigDescription("WaveSpectrum gridScale (default = 0.1; scales wave height & wavelength).",
                    new AcceptableValueRange<float>(0.025f, 0.10f)));
            WaveSmoothing = Config.Bind("2. Visual", "WaveSmoothing", 1.0f,
                new ConfigDescription("WaveSpectrum waveSmoothing (default = 1.0; higher values soften wave normals).",
                    new AcceptableValueRange<float>(1f, 6f)));
            FoamSmoothing = Config.Bind("2. Visual", "FoamSmoothing", 2.0f,
                new ConfigDescription("WaveSpectrum foamSmoothing high-k Jacobian damping (default = 2.0).",
                    new AcceptableValueRange<float>(1f, 6f)));
            ReflectionsEnabled = Config.Bind("2. Visual", "ReflectionsEnabled", true,
                "Enable PlanarReflection mirrored water surface reflections.");
            ReflectionResolution = Config.Bind("2. Visual", "ReflectionResolution", 1,
                new ConfigDescription("PlanarReflection resolution (0 = QUARTER, 1 = HALF [Default], 2 = FULL).",
                    new AcceptableValueRange<int>(0, 2)));
            BlurIterations = Config.Bind("2. Visual", "BlurIterations", 4,
                new ConfigDescription("PlanarReflection blurIterations (default = 4; 0 = sharp mirror).",
                    new AcceptableValueRange<int>(0, 4)));
            ReflectionIntensity = Config.Bind("2. Visual", "ReflectionIntensity", 0.25f,
                new ConfigDescription("PlanarReflection reflectionIntensity (default = 0.25).",
                    new AcceptableValueRange<float>(0f, 2f)));
            ReflectionDistortion = Config.Bind("2. Visual", "ReflectionDistortion", 0.0f,
                new ConfigDescription("PlanarReflection reflectionDistortion (default = 0.0; MAX = 4.0).",
                    new AcceptableValueRange<float>(0f, 4f)));
            ClipPlaneOffset = Config.Bind("2. Visual", "ClipPlaneOffset", 0.5f,
                new ConfigDescription("PlanarReflection clipPlaneOffset oblique mirror plane offset (default = 0.5).",
                    new AcceptableValueRange<float>(0f, 0.5f)));
            PoolSceneryRadius = Config.Bind("2. Visual", "PoolSceneryRadius", 1000f,
                new ConfigDescription("Quarry and river pools reflect terrain and buildings only within this many metres of the pool centre (0 = no limit).",
                    new AcceptableValueRange<float>(0f, 10000f)));
            RenderTerrain = Config.Bind("2. Visual", "RenderTerrain", true,
                "Include terrain & islands in planar reflections.");
            RenderEffects = Config.Bind("2. Visual", "RenderEffects", true,
                "Include smoke, explosions, and wakes in planar reflections.");
            OverlayFoamMaxAlpha = Config.Bind("2. Visual", "OverlayFoamMaxAlpha", 2.0f,
                new ConfigDescription("Ship stern boil & 3D bow spray foam alpha (default = 2.0; 0 disables).",
                    new AcceptableValueRange<float>(0f, 2f)));
            SternFoamAlpha = Config.Bind("2. Visual", "SternFoamAlpha", 2.0f,
                new ConfigDescription("Ship stern propwash & deformed wake trail alpha (default = 2.0; 0 disables).",
                    new AcceptableValueRange<float>(0f, 3f)));
            HullFoamAlpha = Config.Bind("2. Visual", "HullFoamAlpha", 2.0f,
                new ConfigDescription("Ship hull flank & deformed wake trail alpha (default = 2.0; 0 disables).",
                    new AcceptableValueRange<float>(0f, 3f)));
            ShockwaveWaterRingEnabled = Config.Bind("2. Visual", "ShockwaveWaterRingEnabled", true,
                "Spawn omnidirectional & directional explosion water rings.");
            DownwashOverlayEnabled = Config.Bind("2. Visual", "DownwashOverlayEnabled", true,
                "Spawn rotor/VTOL/low-jet helihover water depression & rings.");
            SplashOverlaysEnabled = Config.Bind("2. Visual", "SplashOverlaysEnabled", true,
                "Spawn splash overlays & 3D splash plumes from typed shell, debris, and aircraft water impacts.");
            ShoreHeightAlpha = Config.Bind("2. Visual", "ShoreHeightAlpha", 0.9f,
                new ConfigDescription("Coastal wave height damping (default = 0.9).",
                    new AcceptableValueRange<float>(0f, 1f)));
            ShoreNormalAlpha = Config.Bind("2. Visual", "ShoreNormalAlpha", 0.8f,
                new ConfigDescription("Coastal wave normal damping (default = 0.8).",
                    new AcceptableValueRange<float>(0f, 1f)));
            ShoreEdgeFoamAlpha = Config.Bind("2. Visual", "ShoreEdgeFoamAlpha", 3.0f,
                new ConfigDescription("Breaking shoreline & cliff contact foam alpha (default = 3.0).",
                    new AcceptableValueRange<float>(0f, 3f)));
            Enabled = Config.Bind("3. Misc", "Enabled", true,
                "Master toggle for Nuclear Ocean (both Physics and Visual).");
            AutoSeaStateFromWeather = Config.Bind("3. Misc", "AutoSeaStateFromWeather", false,
                "Derive Sea State (0-12) automatically from Nuclear Option wind and weather; disable to use manual SeaState.");
            SeaState = Config.Bind("3. Misc", "SeaState", 4,
                new ConfigDescription("Manual Sea State (0-12, sets WaveSpectrum.windSpeed directly; default = 4).",
                    new AcceptableValueRange<int>(0, 12)));
            DebugLogging = Config.Bind("3. Misc", "DebugLogging", false,
                "Enable gated diagnostic logging.");
        }
    }
}