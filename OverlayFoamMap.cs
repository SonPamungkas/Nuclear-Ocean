using System;
using System.Collections.Generic;
using NuclearOcean.NuclearOceanFoam;
using UnityEngine;
using UnityEngine.Rendering;
namespace NuclearOcean;
internal sealed class OverlayFoamMap : IDisposable
{
	private const int MaxWidth = 1280;
	private const int MaxHeight = 720;
	private const int MaxQuads = 540;
	private const int LaceCells = 16;
	private const int LaceSide = LaceCells + 1;
	private const float RangeM = 6500f;
	private static readonly Color32 White = new Color32(255, 255, 255, 255);
	private readonly CommandBuffer _cmd = new CommandBuffer { name = "SP_OverlayFoamMap" };
	private readonly Vector3[] _verts = new Vector3[MaxQuads * 4];
	private readonly Color32[] _colors = new Color32[MaxQuads * 4];
	private readonly Vector3[] _laceVerts = new Vector3[LaceSide * LaceSide];
	private readonly Vector2[] _laceUVs = new Vector2[LaceSide * LaceSide];
	private readonly NuclearOceanOverlaySystem.DownwashStamp[] _downwashes = new NuclearOceanOverlaySystem.DownwashStamp[16];
	private readonly Material _targetMat;
	private readonly bool _targetUsesBaseMap;
	private Material _addMat, _multiplyMat, _overMat;
	private readonly bool _usesBaseMap;
	private Mesh _quadMesh, _laceMesh;
	private RenderTexture _hdr, _rt;
	private Matrix4x4 _view, _proj;
	private Vector3 _camPos, _datum;
	private float _seaY;
	private int _quads;
	internal OverlayFoamMap(Material target, bool targetUsesBaseMap)
	{
		_targetMat = target;
		_targetUsesBaseMap = targetUsesBaseMap;
		_addMat = CreateMaterial("SP_OverlayMaskAddMat", BlendMode.SrcAlpha, BlendMode.One, BlendMode.One, BlendMode.One, out _usesBaseMap);
		_multiplyMat = CreateMaterial("SP_OverlayMultiplyMat", BlendMode.DstColor, BlendMode.Zero, BlendMode.DstAlpha, BlendMode.Zero, out _);
		_overMat = CreateMaterial("SP_OverlayBowMat", BlendMode.SrcAlpha, BlendMode.OneMinusSrcAlpha, BlendMode.One, BlendMode.OneMinusSrcAlpha, out _);
		NuclearOceanRenderer.SetMatTexture(_multiplyMat, _usesBaseMap, NuclearOceanAssetLoader.WakeLacyModulator);
		Vector2[] uvs = new Vector2[MaxQuads * 4];
		int[] tris = new int[MaxQuads * 6];
		for (int q = 0; q < MaxQuads; q++)
		{
			int v = q * 4, t = q * 6;
			uvs[v + 1] = new Vector2(1f, 0f);
			uvs[v + 2] = new Vector2(1f, 1f);
			uvs[v + 3] = new Vector2(0f, 1f);
			tris[t] = v; tris[t + 1] = v + 1; tris[t + 2] = v + 2;
			tris[t + 3] = v; tris[t + 4] = v + 2; tris[t + 5] = v + 3;
		}
		_quadMesh = CreateMesh("SP_OverlayBatchMesh", _verts, uvs, _colors, tris);
		Color32[] white = new Color32[_laceVerts.Length];
		Array.Fill(white, White);
		_laceMesh = CreateMesh("SP_OverlayModPlaneMesh", _laceVerts, _laceUVs, white, NuclearOceanRenderer.BuildGridTriangles(LaceCells, LaceCells));
	}
	private static Material CreateMaterial(string name, BlendMode src, BlendMode dst, BlendMode srcAlpha, BlendMode dstAlpha, out bool usesBaseMap)
	{
		Material mat = NuclearOceanRenderer.CreateTransparentUnlitMaterial(name, (int)RenderQueue.Transparent, out usesBaseMap);
		if (mat == null) return null;
		NuclearOceanRenderer.SetBlend(mat, src, dst, srcAlpha, dstAlpha);
		if (mat.HasProperty("_ZTest")) mat.SetInt("_ZTest", (int)CompareFunction.Always);
		if (mat.HasProperty("_Cull")) mat.SetInt("_Cull", (int)CullMode.Off);
		return mat;
	}
	private static Mesh CreateMesh(string name, Vector3[] verts, Vector2[] uvs, Color32[] colors, int[] tris)
	{
		Mesh mesh = new Mesh { name = name, hideFlags = HideFlags.HideAndDontSave };
		mesh.MarkDynamic();
		mesh.SetVertices(verts);
		mesh.SetUVs(0, uvs);
		mesh.SetColors(colors);
		mesh.SetTriangles(tris, 0, calculateBounds: false);
		mesh.bounds = NuclearOceanRenderer.HugeBounds;
		return mesh;
	}
	internal bool Render(
		Camera cam, Vector3 camPos, float seaY, Vector3 datumOrigin,
		ShipHullState.ShipWaveStamp[] ships, int shipCount,
		NuclearOceanOverlaySystem.ExplosionRing[] explosions, int explosionCount,
		NuclearOceanOverlaySystem.SplashRing[] splashes, int splashCount)
	{
		if (_addMat == null || _multiplyMat == null || _overMat == null) return false;
		bool trails = NuclearOceanFoamTranslator.HasFoamOverlays
			&& (NuclearOceanPlugin.SternFoamAlphaValue > 0.01f || NuclearOceanPlugin.HullFoamAlphaValue > 0.01f);
		bool boil = shipCount > 0 && NuclearOceanPlugin.OverlayFoamMaxAlphaValue > 0.01f;
		bool downwash = NuclearOceanPlugin.IsDownwashOverlayEnabled && NuclearOceanOverlaySystem.ActiveDownwashCount > 0;
		if (!trails && !boil && !downwash && explosionCount == 0 && splashCount == 0) return false;
		EnsureTargets(cam);
		_camPos = camPos;
		_datum = datumOrigin;
		_seaY = seaY;
		_view = cam.worldToCameraMatrix;
		_proj = GL.GetGPUProjectionMatrix(cam.projectionMatrix, renderIntoTexture: false);
		float foam = NuclearOceanPlugin.FoamIntensityNorm;
		RenderTexture prevRT = RenderTexture.active;
		bool any = false;
		if (trails)
		{
			ClearTarget(_hdr);
			any = StampTrails(propwash: false, NuclearOceanAssetLoader.CetoHullwakeSmooth, 0.42f * foam, 1f);
			any |= StampTrails(propwash: true, NuclearOceanAssetLoader.CetoPropwashMask, 0.62f * foam, 1.06f);
		}
		if (any && NuclearOceanAssetLoader.WakeLacyModulator != null)
		{
			MultiplyLace();
			Graphics.Blit(_hdr, _rt);
		}
		else
		{
			ClearTarget(_rt);
		}
		if (boil) any |= StampBoil(ships, shipCount, foam);
		if (downwash) any |= StampDownwash(foam);
		if (explosionCount > 0)
		{
			for (int i = 0; i < explosionCount; i++)
			{
				ref NuclearOceanOverlaySystem.ExplosionRing e = ref explosions[i];
				Ring(e.GlobalX, e.GlobalZ, e.CurRadius * 1.15f, 2f, e.CurFoam * 0.88f * foam, White);
			}
			any |= Flush(_rt, _overMat, NuclearOceanAssetLoader.WaterCircleCeto);
			for (int i = 0; i < explosionCount; i++)
			{
				ref NuclearOceanOverlaySystem.ExplosionRing e = ref explosions[i];
				Ring(e.GlobalX, e.GlobalZ, e.CurRadius * 0.72f, 2f, e.CurFoam * (1f - e.NormAge) * 0.95f * foam, new Color32(219, 245, 252, 0));
			}
			any |= Flush(_rt, _overMat, NuclearOceanAssetLoader.BlastAlphaCeto);
			for (int i = 0; i < explosionCount; i++)
			{
				ref NuclearOceanOverlaySystem.ExplosionRing e = ref explosions[i];
				Ring(e.GlobalX, e.GlobalZ, e.CurRadius * 0.95f, 2f, e.CurFoam * 0.50f * foam, new Color32(194, 240, 250, 0));
			}
			any |= Flush(_rt, _overMat, NuclearOceanAssetLoader.WipeAlphaCeto);
		}
		if (splashCount > 0)
		{
			for (int i = 0; i < splashCount; i++)
			{
				ref NuclearOceanOverlaySystem.SplashRing s = ref splashes[i];
				Ring(s.GlobalX, s.GlobalZ, s.CurRadius * 1.25f, 1.5f, s.CurFoam * 0.85f * foam, White);
			}
			any |= Flush(_rt, _overMat, NuclearOceanAssetLoader.SplashCeto ?? NuclearOceanAssetLoader.WaterCircleCeto);
			for (int i = 0; i < splashCount; i++)
			{
				ref NuclearOceanOverlaySystem.SplashRing s = ref splashes[i];
				Ring(s.GlobalX, s.GlobalZ, s.CurRadius * 0.90f, 1.5f, s.CurFoam * (1f - s.NormAge) * 0.65f * foam, new Color32(204, 242, 250, 0));
			}
			any |= Flush(_rt, _overMat, NuclearOceanAssetLoader.SplashWipe);
		}
		Graphics.SetRenderTarget(prevRT);
		return any;
	}
	private bool StampTrails(bool propwash, Texture2D tex, float alphaScale, float lengthScale)
	{
		List<WaveOverlay> overlays = NuclearOceanFoamTranslator.ActiveFoamOverlays;
		bool any = false;
		for (int i = 0; i < overlays.Count; i++)
		{
			WaveOverlay ov = overlays[i];
			if (ov.IsPropwash != propwash) continue;
			float a = Mathf.Clamp01(ov.FoamTex.alpha * alphaScale);
			if (a < 0.008f) continue;
			if (_quads >= MaxQuads) any |= Flush(_hdr, _addMat, tex);
			Quad(ov.Position.x + _datum.x, ov.Position.z + _datum.z, ov.RightX, ov.RightZ, ov.FwdX, ov.FwdZ,
				ov.HalfSize.x, ov.HalfSize.y * lengthScale, a, White);
		}
		return any | Flush(_hdr, _addMat, tex);
	}
	private void MultiplyLace()
	{
		float scale = Mathf.Max(NuclearOceanPlugin.FoamTex0ScaleValue, 0.05f);
		float scroll = WaveField.SimTime * NuclearOceanPlugin.FoamTex0ScrollSpeedValue / scale;
		float scrollU = scroll * WaveField.WindDirectionXZ.x, scrollV = scroll * WaveField.WindDirectionXZ.y;
		float invTile = 1f / (scale * NuclearOceanOceanFoamConstants.NuclearOceanMetersPerUnit);
		for (int z = 0, i = 0; z < LaceSide; z++)
		{
			float nz = z * (2f / LaceCells) - 1f;
			float wz = _camPos.z + nz * Mathf.Abs(nz) * RangeM;
			for (int x = 0; x < LaceSide; x++, i++)
			{
				float nx = x * (2f / LaceCells) - 1f;
				float wx = _camPos.x + nx * Mathf.Abs(nx) * RangeM;
				_laceVerts[i] = new Vector3(wx, _seaY, wz);
				_laceUVs[i] = new Vector2((wx - _datum.x) * invTile + scrollU, (wz - _datum.z) * invTile + scrollV);
			}
		}
		_laceMesh.SetVertices(_laceVerts);
		_laceMesh.SetUVs(0, _laceUVs);
		Draw(_hdr, _laceMesh, _multiplyMat);
	}
	private bool StampBoil(ShipHullState.ShipWaveStamp[] ships, int shipCount, float foam)
	{
		float now = WaveField.SimTime;
		for (int i = 0; i < shipCount; i++)
		{
			ref ShipHullState.ShipWaveStamp st = ref ships[i];
			if (st.ForwardSpeed < 2.2f) continue;
			float speedFrac = Mathf.Clamp01((st.ForwardSpeed - 2.0f) / 10f);
			float alpha = speedFrac * 0.78f * foam;
			if (alpha < 0.02f) continue;
			int hulls = Mathf.Max(st.BowCount, 1);
			float beam = hulls > 1 ? st.HalfBeam / (hulls * 1.65f) : st.HalfBeam;
			float shift = -(st.HalfLength * 0.94f + beam * 0.65f);
			float halfW = beam * 0.72f + 1.5f, halfL = beam * 1.05f + 2.5f;
			float rate = Mathf.Lerp(0.60f, 1.25f, speedFrac);
			for (int b = 0; b < hulls; b++)
			{
				float bx = b == 0 ? st.BowX0 : b == 1 ? st.BowX1 : st.BowX2;
				float wx = st.GlobalX + st.FwdX * shift + st.RightX * bx + _datum.x;
				float wz = st.GlobalZ + st.FwdZ * shift + st.RightZ * bx + _datum.z;
				if (!InRange(wx, wz)) continue;
				for (int phase = 0; phase < 2; phase++)
				{
					float t = (now * rate + phase * 0.5f + b * 0.27f) % 1f;
					float a = alpha * Mathf.Clamp01(t * 5.0f) * (1f - t) * (1f - t);
					if (a < 0.02f) continue;
					float expand = Mathf.Lerp(0.75f, 1.55f, t), drift = t * st.ForwardSpeed * 0.50f;
					float spin = (phase == 0 ? t : -t) * 2.2f + b * 0.9f;
					float cs = Mathf.Cos(spin), sn = Mathf.Sin(spin);
					AddQuad(wx - st.FwdX * drift, wz - st.FwdZ * drift,
						st.RightX * cs - st.FwdX * sn, st.RightZ * cs - st.FwdZ * sn,
						st.RightX * sn + st.FwdX * cs, st.RightZ * sn + st.FwdZ * cs,
						halfW * expand, halfL * expand, a, new Color32(246, 252, 255, 0));
				}
			}
		}
		return Flush(_rt, _overMat, NuclearOceanAssetLoader.SplashCeto ?? NuclearOceanAssetLoader.WaterCircleCeto);
	}
	private bool StampDownwash(float foam)
	{
		int count = NuclearOceanOverlaySystem.CopyActiveDownwashes(_downwashes);
		for (int i = 0; i < count; i++)
		{
			ref NuclearOceanOverlaySystem.DownwashStamp dw = ref _downwashes[i];
			float a = Mathf.Clamp01(dw.Strength * 0.75f * foam);
			if (a < 0.02f) continue;
			float spin = WaveField.SimTime * 0.55f + i * 1.3f;
			float cs = Mathf.Cos(spin), sn = Mathf.Sin(spin), radius = dw.Radius * 1.65f;
			Quad(dw.GlobalX + _datum.x, dw.GlobalZ + _datum.z, cs, sn, -sn, cs, radius, radius, a, White);
		}
		return Flush(_rt, _overMat, NuclearOceanAssetLoader.HeliHover);
	}
	private void Ring(float gx, float gz, float radius, float minRadius, float alpha, Color32 tint)
	{
		alpha = Mathf.Clamp01(alpha);
		if (alpha < 0.02f || radius < minRadius) return;
		Quad(gx + _datum.x, gz + _datum.z, 1f, 0f, 0f, 1f, radius, radius, alpha, tint);
	}
	private bool InRange(float wx, float wz)
	{
		float dx = wx - _camPos.x, dz = wz - _camPos.z;
		return dx * dx + dz * dz <= RangeM * RangeM;
	}
	private void Quad(float wx, float wz, float rightX, float rightZ, float fwdX, float fwdZ, float halfW, float halfL, float alpha, Color32 tint)
	{
		if (InRange(wx, wz)) AddQuad(wx, wz, rightX, rightZ, fwdX, fwdZ, halfW, halfL, alpha, tint);
	}
	private void AddQuad(float wx, float wz, float rightX, float rightZ, float fwdX, float fwdZ, float halfW, float halfL, float alpha, Color32 tint)
	{
		if (_quads >= MaxQuads) return;
		float rx = rightX * halfW, rz = rightZ * halfW, fx = fwdX * halfL, fz = fwdZ * halfL;
		int v = _quads++ * 4;
		_verts[v] = new Vector3(wx - rx - fx, _seaY, wz - rz - fz);
		_verts[v + 1] = new Vector3(wx + rx - fx, _seaY, wz + rz - fz);
		_verts[v + 2] = new Vector3(wx + rx + fx, _seaY, wz + rz + fz);
		_verts[v + 3] = new Vector3(wx - rx + fx, _seaY, wz - rz + fz);
		tint.a = NuclearOceanRenderer.ToByte(alpha);
		_colors[v] = _colors[v + 1] = _colors[v + 2] = _colors[v + 3] = tint;
	}
	private bool Flush(RenderTexture target, Material mat, Texture2D tex)
	{
		int quads = _quads;
		_quads = 0;
		if (quads == 0 || tex == null) return false;
		_quadMesh.SetVertices(_verts);
		_quadMesh.SetColors(_colors);
		_quadMesh.SetSubMesh(0, new SubMeshDescriptor(0, quads * 6), MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices);
		NuclearOceanRenderer.SetMatTexture(mat, _usesBaseMap, tex);
		Draw(target, _quadMesh, mat);
		return true;
	}
	private void Draw(RenderTexture target, Mesh mesh, Material mat)
	{
		_cmd.Clear();
		_cmd.SetRenderTarget(target);
		_cmd.SetViewProjectionMatrices(_view, _proj);
		_cmd.DrawMesh(mesh, Matrix4x4.identity, mat, 0, 0);
		Graphics.ExecuteCommandBuffer(_cmd);
	}
	private void ClearTarget(RenderTexture target)
	{
		_cmd.Clear();
		_cmd.SetRenderTarget(target);
		_cmd.ClearRenderTarget(false, true, Color.clear);
		Graphics.ExecuteCommandBuffer(_cmd);
	}
	private void EnsureTargets(Camera cam)
	{
		int w = Mathf.Clamp(cam.pixelWidth, 512, MaxWidth), h = Mathf.Clamp(cam.pixelHeight, 512, MaxHeight);
		if (_rt != null && _hdr != null && _rt.width == w && _rt.height == h) return;
		ReleaseTargets();
		RenderTextureFormat hdr = SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.ARGBHalf) ? RenderTextureFormat.ARGBHalf : RenderTextureFormat.ARGB32;
		_hdr = CreateTarget("SP_Ceto_Overlay_FoamMap_HDR", w, h, hdr, RenderTextureReadWrite.Linear);
		_rt = CreateTarget("SP_Ceto_Overlay_FoamMap", w, h, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Default);
		NuclearOceanRenderer.SetMatTexture(_targetMat, _targetUsesBaseMap, _rt);
	}
	private static RenderTexture CreateTarget(string name, int w, int h, RenderTextureFormat format, RenderTextureReadWrite readWrite)
	{
		RenderTexture rt = new RenderTexture(w, h, 0, format, readWrite)
		{
			name = name,
			filterMode = FilterMode.Bilinear,
			wrapMode = TextureWrapMode.Clamp,
			useMipMap = false,
			hideFlags = HideFlags.HideAndDontSave
		};
		rt.Create();
		return rt;
	}
	private void ReleaseTargets()
	{
		if (_hdr != null) _hdr.Release();
		if (_rt != null) _rt.Release();
		NuclearOceanRenderer.DestroySafe(ref _hdr);
		NuclearOceanRenderer.DestroySafe(ref _rt);
	}
	public void Dispose()
	{
		ReleaseTargets();
		_cmd.Release();
		NuclearOceanRenderer.DestroySafe(ref _addMat);
		NuclearOceanRenderer.DestroySafe(ref _multiplyMat);
		NuclearOceanRenderer.DestroySafe(ref _overMat);
		NuclearOceanRenderer.DestroySafe(ref _quadMesh);
		NuclearOceanRenderer.DestroySafe(ref _laceMesh);
	}
}