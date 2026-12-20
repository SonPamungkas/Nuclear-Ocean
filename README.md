Replaces Nuclear Option's ocean visuals and water physics with an FFT wave ocean surface, planar reflections, dynamic foam, wakes, ship hydrodynamics, and water-nuclear tsunami waves. Also adds planar reflections over elevated inland water surfaces (reservoirs, lakes, dam pools).

## Features
- **Physics (`1. Physics`)**
  - Wave-aware ocean buoyancy, ship hydrodynamics, container drift, and capsize protection (`PhysicsEnabled`, `TiltFactor`, `PitchFactor`, `SubmergedDrag`, `AngularDampingMultiplier`, `SeaStateSpeedPenalty`, `ProtectWaveCapsizing`).
  - Water-nuclear tsunami soliton waves and coastal building/scenery destruction (`TsunamiEnabled`, `UnlimitedTsunamiDestructionPerFrame`).
- **Visuals (`2. Visual`)**
  - FFT ocean wave surface with configurable quality preset, specular, Fresnel, foam, and wave spectrum settings (`VisualEnabled`, `SuppressVanillaOcean`, `OceanDetail`, `SpecularRoughness`, `SpecularIntensity`, `FresnelPower`, `MinFresnel`, `FoamIntensity`, `FoamTex0Scale`, `FoamTex0ScrollSpeed`, `Choppyness`, `FoamAmount`, `FoamCoverage`, `WaveAge`, `WaveSpeed`, `GridScale`, `WaveSmoothing`, `FoamSmoothing`).
  - Mirrored planar reflections with terrain and effects support (`ReflectionsEnabled`, `ReflectionResolution`, `BlurIterations`, `ReflectionIntensity`, `ReflectionDistortion`, `ClipPlaneOffset`, `RenderTerrain`, `RenderEffects`).
  - Inland water planar reflection overlay for reservoirs, lakes, and dam pools (`ReservoirVisualEnabled`).
  - Ship wakes, bow spray, shockwave water rings, downwash overlays, splash overlays, and coastal wave/foam settings (`OverlayFoamMaxAlpha`, `SternFoamAlpha`, `HullFoamAlpha`, `ShockwaveWaterRingEnabled`, `DownwashOverlayEnabled`, `SplashOverlaysEnabled`, `ShoreHeightAlpha`, `ShoreNormalAlpha`, `ShoreEdgeFoamAlpha`).
- **Misc (`3. Misc`)**
  - Master toggle, weather-derived or manual Sea State (0–12), and gated diagnostic logging (`Enabled`, `AutoSeaStateFromWeather`, `SeaState`, `DebugLogging`).
