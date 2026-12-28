Replaces Nuclear Option's ocean visuals and water physics with an FFT wave ocean surface, planar reflections, dynamic foam, wakes, ship hydrodynamics, and water-nuclear tsunami waves. Also adds planar reflections over elevated inland water surfaces (reservoirs, lakes, dam pools).

## Credits
- **Triassic Games:** Ocean foam, wake, and water textures. (from [Sea Power](https://store.steampowered.com/app/1286220/Sea_Power_Naval_Combat_in_the_Missile_Age/))

## Showcase: Ignus
<img width="1917" height="1083" alt="Screenshot 2026-12-20 070113" src="https://github.com/user-attachments/assets/6a42711a-0708-419c-bdcb-1209c0673647" />
<img width="1917" height="1027" alt="Screenshot 2026-12-20 070038" src="https://github.com/user-attachments/assets/350843ea-70f1-43fe-a4a1-b56e3aad3b72" />
<img width="1917" height="1071" alt="Screenshot 2026-12-20 065839" src="https://github.com/user-attachments/assets/c5423a1f-20e9-46cf-8541-d590b390f353" />
<img width="1917" height="1052" alt="Screenshot 2026-12-20 065818" src="https://github.com/user-attachments/assets/4a4d9c1e-2988-41e1-8dd9-238248cc0d86" />
<img width="1917" height="1105" alt="Screenshot 2026-12-20 065758" src="https://github.com/user-attachments/assets/f2949a16-569e-4175-a157-10748953ee21" />
<img width="1917" height="1097" alt="Screenshot 2026-12-20 065623" src="https://github.com/user-attachments/assets/8fbb95af-d752-449d-bd44-7e4fd4197388" />

## Showcase: Inverno
<img width="1917" height="1198" alt="Screenshot 2026-12-20 061953" src="https://github.com/user-attachments/assets/3ce5f3b1-bea2-415c-8b22-ade8223eddc8" />
<img width="1917" height="1077" alt="Screenshot 2026-12-18 220757" src="https://github.com/user-attachments/assets/886d33e4-b1ba-4c14-ab84-478dc28d6183" />

## Disclaimer: AI Slop were used on top of my Human Slop (1.0.0 - 1.0.2)
- 60% Human Slop: Design direction, feature scope, in-game testing, visual tuning, codebase, physics
- 40% AI Slop: Debugging, refactoring and optimization (Not by much)

## Starting from 1.0.3 it's pure human slop
  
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

Known Visual Bug:
<img width="1917" height="670" alt="Screenshot 2026-12-20 072724" src="https://github.com/user-attachments/assets/e4f8c66a-3ad8-4cff-b038-65a18a2c3b70" />
