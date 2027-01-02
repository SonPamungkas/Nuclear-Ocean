using System;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace NuclearOcean;

[BepInPlugin(PluginGuid, PluginName, PluginVersion)]
public sealed class NuclearOceanPlugin : BaseUnityPlugin
{
	public const string PluginGuid = "neutral.nuclearocean";
	public const string PluginName = "Nuclear Ocean";
	public const string PluginVersion = "1.0.5";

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
	internal static ConfigEntry<float> LightStreakIntensity;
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
	internal static float FoamIntensityNorm => FoamIntensityValue * (1f / 2.25f);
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
	internal static float LightStreakIntensityValue => LightStreakIntensity != null ? LightStreakIntensity.Value : 1f;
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
		LightStreaks.Load();
		SceneManager.sceneLoaded += (_, _) => DrawParticlesTwoSided();

		_harmony = new Harmony(PluginGuid);
		try
		{
			_harmony.PatchAll(typeof(NuclearOceanPlugin).Assembly);
			int patchedCount = 0;
			foreach (var _ in _harmony.GetPatchedMethods()) patchedCount++;
			Log.LogInfo($"{PluginName} v{PluginVersion} loaded ({patchedCount} Harmony patches, {NuclearOceanAssetLoader.LoadedTextureCount} GPU textures, {NuclearOceanAssetLoader.LightingBandCount} lighting bands).");
		}
		catch (Exception ex)
		{
			Log.LogError($"Failed to apply Harmony patches: {ex}");
		}
	}

	private static void DrawParticlesTwoSided()
	{
		
		foreach (Material mat in Resources.FindObjectsOfTypeAll<Material>())
			if (mat.shader.name.Contains("Particles/") && mat.HasFloat("_Cull"))
				mat.SetFloat("_Cull", 0f);
	}

	private void OnDestroy()
	{
		try { _harmony?.UnpatchSelf(); }
		catch (Exception ex) { Log?.LogError($"Error unpatching Harmony: {ex}"); }

		NuclearOceanRenderer.DestroyAll();
		NuclearOceanAssetLoader.DisposeAll();
		ShipHullState.ClearActiveRegistry();
		NuclearOceanOverlaySystem.Clear();
		WaveField.Reset();
		Instance = null;
	}

	private ConfigEntry<T> BindRange<T>(string sec, string key, T def, T min, T max, string desc) where T : IComparable =>
		Config.Bind(sec, key, def, new ConfigDescription(desc, new AcceptableValueRange<T>(min, max)));

	private void BindConfiguration()
	{
		const string s1 = "1. Physics", s2 = "2. Visual", s3 = "3. Misc";

		PhysicsEnabled = Config.Bind(s1, "PhysicsEnabled", true,
			"Enable ocean buoyancy, wave-aware ship hydrodynamics, container drift, and tsunami physics/damage (disable for visual-only mode on Inland maps).");
		TiltFactor = BindRange(s1, "TiltFactor", 2.0f, 0f, 7f,
			"Turn-heel strength (Spruance DD = 2.0, Austin LPD = 2.4, Nimitz CVN = 7.0, PT = 0.6).");
		PitchFactor = BindRange(s1, "PitchFactor", 0.0f, -5f, 5f,
			"Speed-trim strength (warships = 0.0, planing PT boats = -4.0).");
		SubmergedDrag = BindRange(s1, "SubmergedDrag", 25.0f, 0f, 50f,
			"Heave/roll/pitch hydrodynamic damping (default = 25.0).");
		AngularDampingMultiplier = BindRange(s1, "AngularDampingMultiplier", 2.0f, 0.5f, 3f,
			"Angular damping multiplier relative to SubmergedDrag (60Hz default = 2.0 -> 50.0).");
		SeaStateSpeedPenalty = Config.Bind(s1, "SeaStateSpeedPenalty", true,
			"Apply gentle head-wave resistance in rough seas (SeaState > 4).");
		ProtectWaveCapsizing = Config.Bind(s1, "ProtectWaveCapsizing", true,
			"Replace Nuclear Option's flat-sea sink check with wave-aware buoyancy & capsize limits.");
		TsunamiEnabled = Config.Bind(s1, "TsunamiEnabled", true,
			"Enable water-nuclear tsunami soliton waves and coastal infrastructure/building destruction.");
		UnlimitedTsunamiDestructionPerFrame = Config.Bind(s1, "UnlimitedTsunamiDestructionPerFrame", true,
			"Remove the per-tick tsunami building destruction cap (5 units / 12 scenery per tick) so entire coastal cities collapse immediately.");

		VisualEnabled = Config.Bind(s2, "VisualEnabled", true,
			"Enable Nuclear Ocean visual surface, planar reflections, foam, ship wakes, and ship deformed wake (disable for physics-only mode).");
		ReservoirVisualEnabled = Config.Bind(s2, "ReservoirVisualEnabled", true,
			"Apply Nuclear Ocean URP water surface and planar reflections to elevated inland reservoirs, lakes, rivers, and flood water.");
		SuppressVanillaOcean = Config.Bind(s2, "SuppressVanillaOcean", true,
			"Hide Nuclear Option's vanilla oceanPlane (WaterMat), oceanUnderlay (OceanUnderlay), and beach Surf meshes.");
		OceanDetail = BindRange(s2, "OceanDetail", 1, 1, 5,
			"Ocean visual quality preset (1 = Low [Default], 2 = Medium, 3 = High, 4 = Ultra, 5 = Extreme).");
		SpecularRoughness = BindRange(s2, "SpecularRoughness", 0.2f, 0f, 1f,
			"Ocean specularRoughness (default = 0.2; lower = glossier water sheen).");
		SpecularIntensity = BindRange(s2, "SpecularIntensity", 0.1f, 0f, 1f,
			"Ocean specularIntensity (default = 0.1).");
		FresnelPower = BindRange(s2, "FresnelPower", 10.0f, 0.5f, 10f,
			"Ocean fresnelPower (default = 10.0; controls grazing-angle reflection ramp).");
		MinFresnel = BindRange(s2, "MinFresnel", 0.3043478f, 0f, 1f,
			"Ocean minFresnel (default = 0.3043478; minimum reflection looking straight down).");
		FoamIntensity = BindRange(s2, "FoamIntensity", 3.0f, 0f, 3f,
			"Ocean foamIntensity (default = 3.0; 0 disables ocean & wake foam).");
		FoamTex0Scale = BindRange(s2, "FoamTex0Scale", 4.0f, 0.1f, 4f,
			"Ocean foamTexture0.scale (default = 4.0 for WaterBubbles).");
		FoamTex0ScrollSpeed = BindRange(s2, "FoamTex0ScrollSpeed", 0.01f, 0f, 0.1f,
			"Ocean foamTexture0.scrollSpeed (default = 0.01 -> 0.672 m/s).");
		Choppyness = BindRange(s2, "Choppyness", 1.0f, 0f, 1.2f,
			"WaveSpectrum choppyness (default = 1.0; MAX = 1.2).");
		FoamAmount = BindRange(s2, "FoamAmount", 6.0f, 0f, 6f,
			"WaveSpectrum foamAmount Jacobian multiplier (default = 6.0; MAX = 6.0).");
		FoamCoverage = BindRange(s2, "FoamCoverage", 0.5f, 0f, 0.5f,
			"WaveSpectrum foamCoverage Jacobian threshold (default = 0.5; MAX = 0.5).");
		WaveAge = BindRange(s2, "WaveAge", 0.5f, 0.5f, 1f,
			"WaveSpectrum waveAge (default = 0.5 = young steep wind sea; 1.0 = mature swell).");
		WaveSpeed = BindRange(s2, "WaveSpeed", 0.55f, 0f, 10f,
			"WaveSpectrum waveSpeed phase speed multiplier (default = 0.55).");
		GridScale = BindRange(s2, "GridScale", 0.1f, 0.025f, 0.10f,
			"WaveSpectrum gridScale (default = 0.1; scales wave height & wavelength).");
		WaveSmoothing = BindRange(s2, "WaveSmoothing", 1.0f, 1f, 6f,
			"WaveSpectrum waveSmoothing (default = 1.0; higher values soften wave normals).");
		FoamSmoothing = BindRange(s2, "FoamSmoothing", 2.0f, 1f, 6f,
			"WaveSpectrum foamSmoothing high-k Jacobian damping (default = 2.0).");
		ReflectionsEnabled = Config.Bind(s2, "ReflectionsEnabled", true,
			"Enable PlanarReflection mirrored water surface reflections.");
		ReflectionResolution = BindRange(s2, "ReflectionResolution", 1, 0, 2,
			"PlanarReflection resolution (0 = QUARTER, 1 = HALF [Default], 2 = FULL).");
		BlurIterations = BindRange(s2, "BlurIterations", 4, 0, 4,
			"PlanarReflection blurIterations (default = 4; 0 = sharp mirror).");
		ReflectionIntensity = BindRange(s2, "ReflectionIntensity", 0.25f, 0f, 2f,
			"PlanarReflection reflectionIntensity (default = 0.25).");
		LightStreakIntensity = BindRange(s2, "LightStreakIntensity", 1f, 0f, 4f,
			"Light on the water from every glare, as wide as the glare (default = 1; 0 disables).");
		ReflectionDistortion = BindRange(s2, "ReflectionDistortion", 0.0f, 0f, 4f,
			"PlanarReflection reflectionDistortion (default = 0.0; MAX = 4.0).");
		ClipPlaneOffset = BindRange(s2, "ClipPlaneOffset", 0.5f, 0f, 0.5f,
			"PlanarReflection clipPlaneOffset oblique mirror plane offset (default = 0.5).");
		PoolSceneryRadius = BindRange(s2, "PoolSceneryRadius", 1000f, 0f, 10000f,
			"Quarry and river pools reflect terrain and buildings only within this many metres of the pool centre (0 = no limit).");
		RenderTerrain = Config.Bind(s2, "RenderTerrain", true,
			"Include terrain & islands in planar reflections.");
		RenderEffects = Config.Bind(s2, "RenderEffects", true,
			"Include smoke, explosions, and wakes in planar reflections.");
		OverlayFoamMaxAlpha = BindRange(s2, "OverlayFoamMaxAlpha", 2.0f, 0f, 2f,
			"Ship stern boil & 3D bow spray foam alpha (default = 2.0; 0 disables).");
		SternFoamAlpha = BindRange(s2, "SternFoamAlpha", 2.0f, 0f, 3f,
			"Ship stern propwash & deformed wake trail alpha (default = 2.0; 0 disables).");
		HullFoamAlpha = BindRange(s2, "HullFoamAlpha", 2.0f, 0f, 3f,
			"Ship hull flank & deformed wake trail alpha (default = 2.0; 0 disables).");
		ShockwaveWaterRingEnabled = Config.Bind(s2, "ShockwaveWaterRingEnabled", true,
			"Spawn omnidirectional & directional explosion water rings.");
		DownwashOverlayEnabled = Config.Bind(s2, "DownwashOverlayEnabled", true,
			"Spawn rotor/VTOL/low-jet helihover water depression & rings.");
		SplashOverlaysEnabled = Config.Bind(s2, "SplashOverlaysEnabled", true,
			"Spawn splash overlays & 3D splash plumes from typed shell, debris, and aircraft water impacts.");
		ShoreHeightAlpha = BindRange(s2, "ShoreHeightAlpha", 0.9f, 0f, 1f,
			"Coastal wave height damping (default = 0.9).");
		ShoreNormalAlpha = BindRange(s2, "ShoreNormalAlpha", 0.8f, 0f, 1f,
			"Coastal wave normal damping (default = 0.8).");
		ShoreEdgeFoamAlpha = BindRange(s2, "ShoreEdgeFoamAlpha", 3.0f, 0f, 3f,
			"Breaking shoreline & cliff contact foam alpha (default = 3.0).");

		Enabled = Config.Bind(s3, "Enabled", true,
			"Master toggle for Nuclear Ocean (both Physics and Visual).");
		AutoSeaStateFromWeather = Config.Bind(s3, "AutoSeaStateFromWeather", false,
			"Derive Sea State (0-12) automatically from Nuclear Option wind and weather; disable to use manual SeaState.");
		SeaState = BindRange(s3, "SeaState", 4, 0, 12,
			"Manual Sea State (0-12, sets WaveSpectrum.windSpeed directly; default = 4).");
		DebugLogging = Config.Bind(s3, "DebugLogging", false,
			"Enable gated diagnostic logging.");
	}
}
