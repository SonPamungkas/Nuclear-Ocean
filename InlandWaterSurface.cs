using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using UnityEngine;
using UnityEngine.Rendering;
namespace NuclearOcean;
internal sealed class LakeReflectionMesh : ReflectionOverlay
{
	private const float DepthBandRatio = 1.15f;
	private const float TilePx = 128f;
	private static readonly Bounds OverlayBounds = new Bounds(Vector3.zero, new Vector3(BoundsExtentM, 4000f, BoundsExtentM));
	private Vector3[] _verts = new Vector3[16384];
	private Vector2[] _uvs = new Vector2[16384];
	private Color32[] _colors = new Color32[16384];
	private int[] _tris = new int[32768];
	private int _vertCount, _triCount, _uploadedVertCount;
	private readonly Vector3[] _view = new Vector3[16], _band = new Vector3[16], _column = new Vector3[16],
		_tile = new Vector3[16], _temp = new Vector3[16];
	private ReflectionShading _shading;
	private Color32 _hiddenColor;
	private Vector4 _rowX, _rowY, _rowW;
	private bool _reflect;
	private Vector3 _camPos;
	private float _near;
	private int _columns, _rows;
	internal LakeReflectionMesh(string name, Material depth, Material mat) : base(name, mat)
	{
		if ((object)depth != null && (object)mat != null) Renderer.sharedMaterials = new[] { depth, mat };
		MeshData.indexFormat = IndexFormat.UInt32;
	}
	internal void Begin(Camera cam, Vector3 camPos, float planeY, Color envReflTint, float reflMaster, float altFade)
	{
		Place(camPos, planeY);
		_camPos = camPos;
		_shading = new ReflectionShading(envReflTint, reflMaster, altFade);
		_hiddenColor = _shading.Hidden;
		Matrix4x4 viewProj = cam.projectionMatrix * cam.worldToCameraMatrix * Matrix4x4.Translate(camPos);
		_rowX = viewProj.GetRow(0);
		_rowY = viewProj.GetRow(1);
		_rowW = viewProj.GetRow(3);
		_near = cam.nearClipPlane;
		_columns = Mathf.Max(1, Mathf.CeilToInt(cam.pixelWidth * (1f / TilePx)));
		_rows = Mathf.Max(1, Mathf.CeilToInt(cam.pixelHeight * (1f / TilePx)));
		_vertCount = 0;
		_triCount = 0;
	}
	internal void Add(Vector3[] corners, Matrix4x4 localToWorld, WaterSheet sheet, float planeY, bool reflect)
	{
		_reflect = reflect;
		float meshY = _camPos.y - planeY;
		Vector4 near = _rowW;
		near.w -= _near;
		Vector4 left = new Vector4(_rowW.x + _rowX.x, _rowW.y + _rowX.y, _rowW.z + _rowX.z, _rowW.w + _rowX.w);
		Vector4 right = new Vector4(_rowW.x - _rowX.x, _rowW.y - _rowX.y, _rowW.z - _rowX.z, _rowW.w - _rowX.w);
		Vector4 bottom = new Vector4(_rowW.x + _rowY.x, _rowW.y + _rowY.y, _rowW.z + _rowY.z, _rowW.w + _rowY.w);
		Vector4 top = new Vector4(_rowW.x - _rowY.x, _rowW.y - _rowY.y, _rowW.z - _rowY.z, _rowW.w - _rowY.w);
		float camX = _camPos.x, camY = _camPos.y, camZ = _camPos.z;
		for (int t = 0; t + 2 < corners.Length; t += 3)
		{
			for (int k = 0; k < 3; k++)
			{
				Vector3 w = localToWorld.MultiplyPoint3x4(corners[t + k]);
				_view[k] = new Vector3(w.x - camX, sheet.HeightAt(w.x, w.z) - camY, w.z - camZ);
			}
			int n = Cut(_view, 3, near, _temp);
			if (n < 3) continue;
			n = Cut(_temp, n, left, _view);
			if (n < 3) continue;
			n = Cut(_view, n, right, _temp);
			if (n < 3) continue;
			n = Cut(_temp, n, bottom, _view);
			if (n < 3) continue;
			n = Cut(_view, n, top, _temp);
			if (n < 3) continue;
			if (!reflect)
			{
				Emit(_temp, n, meshY);
				continue;
			}
			Array.Copy(_temp, _view, n);
			CutDepthBands(n, meshY);
		}
	}
	internal void End()
	{
		if (_triCount == 0 || _vertCount == 0)
		{
			Renderer.enabled = false;
			return;
		}
		const MeshUpdateFlags flags = NuclearOceanRenderer.FastMeshUpdateFlags;
		if (_vertCount < _uploadedVertCount)
		{
			MeshData.SetIndices(_tris, 0, _triCount, MeshTopology.Triangles, 0, calculateBounds: false, baseVertex: 0);
			MeshData.SetVertices(_verts, 0, _vertCount, flags);
			MeshData.SetUVs(0, _uvs, 0, _vertCount, flags);
			MeshData.SetColors(_colors, 0, _vertCount, flags);
		}
		else
		{
			MeshData.SetVertices(_verts, 0, _vertCount, flags);
			MeshData.SetUVs(0, _uvs, 0, _vertCount, flags);
			MeshData.SetColors(_colors, 0, _vertCount, flags);
			MeshData.SetIndices(_tris, 0, _triCount, MeshTopology.Triangles, 0, calculateBounds: false, baseVertex: 0);
		}
		_uploadedVertCount = _vertCount;
		MeshData.bounds = OverlayBounds;
		Renderer.enabled = true;
	}
	private void CutDepthBands(int count, float meshY)
	{
		float min = float.MaxValue, max = 0f;
		for (int i = 0; i < count; i++)
		{
			float w = Eval(_rowW, _view[i]);
			if (w < min) min = w;
			if (w > max) max = w;
		}
		float lo = _near;
		while (lo * DepthBandRatio <= min) lo *= DepthBandRatio;
		for (; lo < max; lo *= DepthBandRatio)
		{
			Vector4 above = _rowW;
			above.w -= lo;
			int n = Cut(_view, count, above, _temp);
			if (n < 3) continue;
			Vector4 below = new Vector4(-_rowW.x, -_rowW.y, -_rowW.z, -_rowW.w + lo * DepthBandRatio);
			n = Cut(_temp, n, below, _band);
			if (n >= 3) CutTiles(n, meshY);
		}
	}
	private void CutTiles(int count, float meshY)
	{
		TileRange(_band, count, _rowX, _columns, out int first, out int last);
		for (int c = first; c <= last; c++)
		{
			int n = CutStrip(_band, count, _rowX, c, _columns, _column);
			if (n < 3) continue;
			TileRange(_column, n, _rowY, _rows, out int bottom, out int top);
			for (int r = bottom; r <= top; r++)
			{
				int m = CutStrip(_column, n, _rowY, r, _rows, _tile);
				if (m >= 3) Emit(_tile, m, meshY);
			}
		}
	}
	private void TileRange(Vector3[] poly, int count, Vector4 row, int tiles, out int first, out int last)
	{
		float min = 1f, max = -1f;
		for (int i = 0; i < count; i++)
		{
			float ndc = Eval(row, poly[i]) / Eval(_rowW, poly[i]);
			if (ndc < min) min = ndc;
			if (ndc > max) max = ndc;
		}
		first = Mathf.Clamp((int)((min + 1f) * 0.5f * tiles), 0, tiles - 1);
		last = Mathf.Clamp((int)((max + 1f) * 0.5f * tiles), 0, tiles - 1);
	}
	private int CutStrip(Vector3[] poly, int count, Vector4 row, int index, int tiles, Vector3[] result)
	{
		float invTiles = 2f / tiles;
		float lo = -1f + index * invTiles;
		Vector4 loPlane = new Vector4(row.x - _rowW.x * lo, row.y - _rowW.y * lo, row.z - _rowW.z * lo, row.w - _rowW.w * lo);
		int n = Cut(poly, count, loPlane, _temp);
		if (n < 3) return 0;
		float hi = lo + invTiles;
		Vector4 hiPlane = new Vector4(_rowW.x * hi - row.x, _rowW.y * hi - row.y, _rowW.z * hi - row.z, _rowW.w * hi - row.w);
		return Cut(_temp, n, hiPlane, result);
	}
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	private static float Eval(Vector4 row, Vector3 p) =>
		row.x * p.x + row.y * p.y + row.z * p.z + row.w;
	private static int Cut(Vector3[] poly, int count, Vector4 plane, Vector3[] result)
	{
		if (count < 3) return 0;
		int kept = 0, cap = result.Length - 1;
		Vector3 prev = poly[count - 1];
		float prevDist = Eval(plane, prev);
		for (int i = 0; i < count && kept < cap; i++)
		{
			Vector3 cur = poly[i];
			float curDist = Eval(plane, cur);
			if ((curDist >= 0f) != (prevDist >= 0f))
			{
				float t = prevDist / (prevDist - curDist);
				result[kept++] = new Vector3(prev.x + (cur.x - prev.x) * t, prev.y + (cur.y - prev.y) * t, prev.z + (cur.z - prev.z) * t);
			}
			if (curDist >= 0f) result[kept++] = cur;
			prev = cur;
			prevDist = curDist;
		}
		return kept;
	}
	private void Emit(Vector3[] poly, int count, float meshY)
	{
		int first = _vertCount;
		int neededVerts = first + count;
		if (neededVerts > _verts.Length)
		{
			int newCap = Mathf.Max(_verts.Length * 2, neededVerts);
			Array.Resize(ref _verts, newCap);
			Array.Resize(ref _uvs, newCap);
			Array.Resize(ref _colors, newCap);
		}
		int neededTris = _triCount + (count - 2) * 3;
		if (neededTris > _tris.Length)
			Array.Resize(ref _tris, Mathf.Max(_tris.Length * 2, neededTris));
		for (int i = 0; i < count; i++)
		{
			Vector3 p = poly[i];
			float invW = 0.5f / Eval(_rowW, p);
			float u = Eval(_rowX, p) * invW + 0.5f, v = Eval(_rowY, p) * invW + 0.5f;
			int idx = _vertCount++;
			_verts[idx] = new Vector3(p.x, p.y + meshY, p.z);
			_colors[idx] = _reflect ? _shading.Shade(p.x, p.z, -p.y) : _hiddenColor;
			_uvs[idx] = new Vector2(u, v);
		}
		for (int i = 2; i < count; i++)
		{
			_tris[_triCount++] = first;
			_tris[_triCount++] = first + i - 1;
			_tris[_triCount++] = first + i;
		}
	}
}
internal sealed class InlandWaterSurface : IDisposable
{
	private const float MaxTiltDeg = 10f;
	private const float VisibilityCellM = 40f;
	private const float TopSurfaceToleranceM = 1.5f;
	private const float ReflYOffsetM = 0.04f;
	private static readonly int PropSrcBlend = Shader.PropertyToID("_SrcBlend");
	private static readonly int PropDstBlend = Shader.PropertyToID("_DstBlend");
	private static readonly int PropZTest = Shader.PropertyToID("_ZTest");
	private static readonly int PropZWrite = Shader.PropertyToID("_ZWrite");
	private static readonly int PropSoftEnabled = Shader.PropertyToID("_SoftParticlesEnabled");
	private static readonly int PropSoftParams = Shader.PropertyToID("_SoftParticleFadeParams");
	private static readonly int PropEdgeStrength = Shader.PropertyToID("_EdgeStrength");
	private sealed class Entry
	{
		public MeshRenderer VanillaRenderer;
		public Transform Transform;
		public Vector3[] Surface;
		public Matrix4x4 WorldToLocal, LocalToWorld;
		public bool[] Cells;
		public int CellsX, CellsZ;
		public Vector2 CellMin, CellInvStep;
		public Vector3 LocalAnchor, Normal, LocalCentre;
		public WaterSheet Sheet;
		public bool VisibleThisFrame, IsPool, Buried;
		public int FrameOwner;
	}
	private sealed class Mirror
	{
		public readonly NuclearOceanPlanarReflection Reflection = new NuclearOceanPlanarReflection();
		public LakeReflectionMesh Overlay;
		public Material Material;
		public bool HasFrame, Reflect;
		public WaterSheet Sheet;
		public int Target = WaterVisibility.None;
		public float AltFade;
	}
	private readonly List<Entry> _entries = new List<Entry>(8);
	private readonly Plane[] _frustumPlanes = new Plane[6];
	private readonly Mirror[] _mirrors = { new Mirror(), new Mirror(), new Mirror(), new Mirror() };
	private readonly Dictionary<long, Renderer[]> _farScenery = new Dictionary<long, Renderer[]>();
	private readonly Vector3[] _poolCentresScratch = new Vector3[64];
	private MeshRenderer[] _scenery;
	private Material _depthMat;
	private readonly bool _usesBaseMap;
	private int _lastWaterBlockCount = -1;
	internal int EntryCount => _entries.Count;
	internal InlandWaterSurface()
	{
		_depthMat = NuclearOceanRenderer.CreateTransparentUnlitMaterial("NO_InlandDepthMat", 2503, out _);
		if ((object)_depthMat != null)
		{
			if (_depthMat.HasProperty(PropSrcBlend)) _depthMat.SetFloat(PropSrcBlend, (float)BlendMode.Zero);
			if (_depthMat.HasProperty(PropDstBlend)) _depthMat.SetFloat(PropDstBlend, (float)BlendMode.One);
			if (_depthMat.HasProperty(PropZWrite)) _depthMat.SetInt(PropZWrite, 1);
		}
		for (int i = 0; i < _mirrors.Length; i++)
		{
			Material mat = NuclearOceanRenderer.CreateTransparentUnlitMaterial("NO_InlandReflMat", 2504, out _usesBaseMap);
			if ((object)mat != null)
			{
				if (mat.HasProperty(PropSrcBlend)) mat.SetFloat(PropSrcBlend, (float)BlendMode.SrcAlpha);
				if (mat.HasProperty(PropDstBlend)) mat.SetFloat(PropDstBlend, (float)BlendMode.One);
				if (mat.HasProperty(PropZTest)) mat.SetInt(PropZTest, (int)CompareFunction.LessEqual);
				if (mat.HasProperty(PropZWrite)) mat.SetInt(PropZWrite, 1);
			}
			_mirrors[i].Material = mat;
			_mirrors[i].Overlay = new LakeReflectionMesh("NO_InlandRefl" + i, _depthMat, mat);
		}
	}
	internal void Clear()
	{
		_entries.Clear();
		_farScenery.Clear();
		_scenery = null;
		for (int i = 0; i < _mirrors.Length; i++) _mirrors[i].HasFrame = false;
		HideWrappersAndRestoreVanilla();
	}
	internal void RegisterFromRescan(MeshRenderer mr)
	{
		if ((object)mr == null || (UnityEngine.Object)mr == null) return;
		for (int i = 0; i < _entries.Count; i++)
			if (ReferenceEquals(_entries[i].VanillaRenderer, mr)) return;
		Material[] origMats = mr.sharedMaterials;
		if (origMats == null || origMats.Length == 0) return;
		bool hasLakeSlot = false;
		for (int m = 0; m < origMats.Length; m++)
		{
			if (!NuclearOceanRenderer.IsLakeMaterial(origMats[m])) continue;
			hasLakeSlot = true;
			FadeShallowEdges(origMats[m]);
			break;
		}
		if (!hasLakeSlot) return;
		MeshFilter mf = mr.GetComponent<MeshFilter>();
		Mesh origMesh = (object)mf != null && (UnityEngine.Object)mf != null ? mf.sharedMesh : null;
		if ((object)origMesh == null || (UnityEngine.Object)origMesh == null) return;
		if (!ReadMeshData(origMesh, out Vector3[] localVerts, out int[][] subTris)) return;
		Transform tf = mr.transform;
		Matrix4x4 l2w = tf.localToWorldMatrix;
		var lakeTris = new List<int>(origMesh.vertexCount * 3);
		for (int s = 0; s < subTris.Length; s++)
		{
			bool isLakeSub = (origMats.Length <= 1 && s == 0)
				|| (s < origMats.Length && NuclearOceanRenderer.IsLakeMaterial(origMats[s]));
			if (isLakeSub && subTris[s] != null) lakeTris.AddRange(subTris[s]);
		}
		if (lakeTris.Count < 3) return;
		string goName = mr.gameObject.name;
		if (string.Equals(goName, "reservoir", StringComparison.Ordinal))
		{
			float minNormalY = Mathf.Cos(MaxTiltDeg * Mathf.Deg2Rad);
			var reaches = new List<(WaterSheet sheet, List<int> tris)>();
			var levels = new Dictionary<int, List<int>>();
			for (int t = 0; t + 2 < lakeTris.Count; t += 3)
			{
				int i0 = lakeTris[t], i1 = lakeTris[t + 1], i2 = lakeTris[t + 2];
				Vector3 w0 = l2w.MultiplyPoint3x4(localVerts[i0]);
				Vector3 w1 = l2w.MultiplyPoint3x4(localVerts[i1]);
				Vector3 w2 = l2w.MultiplyPoint3x4(localVerts[i2]);
				float low = Mathf.Min(w0.y, Mathf.Min(w1.y, w2.y));
				float high = Mathf.Max(w0.y, Mathf.Max(w1.y, w2.y));
				Vector3 cross = Vector3.Cross(w1 - w0, w2 - w0);
				if (cross.y <= 1e-4f) continue;
				if (high - low > 0.5f)
				{
					WaterSheet sheet = new WaterSheet(w0, cross.normalized);
					if (sheet.Normal.y < minNormalY) continue;
					int r = -1;
					for (int ri = 0; ri < reaches.Count; ri++)
					{
						WaterSheet rs = reaches[ri].sheet;
						if (rs.Matches(sheet) && Mathf.Abs(rs.Above(w1)) <= 1f && Mathf.Abs(rs.Above(w2)) <= 1f)
						{
							r = ri;
							break;
						}
					}
					List<int> dst;
					if (r < 0) { dst = new List<int>(12); reaches.Add((sheet, dst)); }
					else dst = reaches[r].tris;
					dst.Add(i0); dst.Add(i1); dst.Add(i2);
					continue;
				}
				int key = Mathf.RoundToInt(low);
				if (!levels.TryGetValue(key, out List<int> level)) levels[key] = level = new List<int>(24);
				level.Add(i0); level.Add(i1); level.Add(i2);
			}
			foreach (List<int> level in levels.Values) AddEntry(mr, tf, goName, localVerts, level, l2w);
			for (int i = 0; i < reaches.Count; i++) AddEntry(mr, tf, goName, localVerts, reaches[i].tris, l2w, reaches[i].sheet);
			return;
		}
		float topMinY = mr.bounds.max.y - TopSurfaceToleranceM;
		var topTris = new List<int>(lakeTris.Count);
		for (int t = 0; t + 2 < lakeTris.Count; t += 3)
		{
			int i0 = lakeTris[t], i1 = lakeTris[t + 1], i2 = lakeTris[t + 2];
			Vector3 w0 = l2w.MultiplyPoint3x4(localVerts[i0]);
			Vector3 w1 = l2w.MultiplyPoint3x4(localVerts[i1]);
			Vector3 w2 = l2w.MultiplyPoint3x4(localVerts[i2]);
			if (w0.y < topMinY || w1.y < topMinY || w2.y < topMinY) continue;
			if (Vector3.Cross(w1 - w0, w2 - w0).y <= 1e-4f) continue;
			topTris.Add(i0); topTris.Add(i1); topTris.Add(i2);
		}
		if (topTris.Count >= 3) AddEntry(mr, tf, goName, localVerts, topTris, l2w);
	}
	private void AddEntry(MeshRenderer mr, Transform tf, string goName, Vector3[] localVerts, List<int> topTris, Matrix4x4 l2w, WaterSheet? tilted = null)
	{
		int count = topTris.Count;
		float[] sortedYs = new float[count];
		Vector3[] surface = new Vector3[count];
		for (int i = 0; i < count; i++)
		{
			Vector3 lv = localVerts[topTris[i]];
			surface[i] = lv;
			sortedYs[i] = lv.y;
		}
		Array.Sort(sortedYs);
		float medianLocalY = sortedYs[count >> 1];
		WaterSheet sheet = tilted ?? new WaterSheet(l2w.MultiplyPoint3x4(new Vector3(0f, medianLocalY, 0f)), Vector3.up);
		Matrix4x4 w2l = tf.worldToLocalMatrix;
		Bounds localBounds = new Bounds(surface[0], Vector3.zero);
		for (int i = 1; i < count; i++) localBounds.Encapsulate(surface[i]);
		Entry entry = new Entry
		{
			VanillaRenderer = mr,
			Transform = tf,
			LocalAnchor = w2l.MultiplyPoint3x4(sheet.Point),
			Normal = sheet.Normal,
			Sheet = sheet,
			Surface = surface,
			WorldToLocal = w2l,
			LocalToWorld = l2w,
			IsPool = !tilted.HasValue && string.Equals(goName, "reservoir", StringComparison.Ordinal),
			Buried = tilted.HasValue || string.Equals(goName, "waterblock_river1", StringComparison.Ordinal),
			LocalCentre = localBounds.center
		};
		BuildCells(entry, l2w);
		_entries.Add(entry);
		if (NuclearOceanPlugin.IsDebugLogging)
			NuclearOceanPlugin.Log?.LogInfo($"[InlandWaterSurface] Overlay '{goName}' tris={count / 3} y={sheet.Point.y:F1} tilt={Vector3.Angle(sheet.Normal, Vector3.up):F2}");
	}
	private static void BuildCells(Entry e, Matrix4x4 l2w)
	{
		Vector3[] surf = e.Surface;
		Vector2 min = new Vector2(float.MaxValue, float.MaxValue), max = new Vector2(float.MinValue, float.MinValue);
		for (int i = 0; i < surf.Length; i++)
		{
			Vector3 v = surf[i];
			if (v.x < min.x) min.x = v.x;
			if (v.z < min.y) min.y = v.z;
			if (v.x > max.x) max.x = v.x;
			if (v.z > max.y) max.y = v.z;
		}
		float scaleX = Mathf.Sqrt(l2w.m00 * l2w.m00 + l2w.m10 * l2w.m10 + l2w.m20 * l2w.m20);
		float scaleZ = Mathf.Sqrt(l2w.m02 * l2w.m02 + l2w.m12 * l2w.m12 + l2w.m22 * l2w.m22);
		int nx = Mathf.Clamp(Mathf.CeilToInt((max.x - min.x) * scaleX * (1f / VisibilityCellM)), 1, 1024);
		int nz = Mathf.Clamp(Mathf.CeilToInt((max.y - min.y) * scaleZ * (1f / VisibilityCellM)), 1, 1024);
		Vector2 step = new Vector2(Mathf.Max(max.x - min.x, 1e-3f) / nx, Mathf.Max(max.y - min.y, 1e-3f) / nz);
		bool[] cells = new bool[nx * nz];
		for (int t = 0; t + 2 < surf.Length; t += 3)
		{
			Vector2 a = new Vector2(surf[t].x, surf[t].z);
			Vector2 b = new Vector2(surf[t + 1].x, surf[t + 1].z);
			Vector2 c = new Vector2(surf[t + 2].x, surf[t + 2].z);
			Vector2 lo = Vector2.Min(a, Vector2.Min(b, c)) - min;
			Vector2 hi = Vector2.Max(a, Vector2.Max(b, c)) - min;
			int z0 = Mathf.Max(0, (int)(lo.y / step.y)), z1 = Mathf.Min(nz - 1, (int)(hi.y / step.y));
			int x0 = Mathf.Max(0, (int)(lo.x / step.x)), x1 = Mathf.Min(nx - 1, (int)(hi.x / step.x));
			for (int iz = z0; iz <= z1; iz++)
			{
				float py = min.y + (iz + 0.5f) * step.y;
				int row = iz * nx;
				for (int ix = x0; ix <= x1; ix++)
					if (PointInTri2D(new Vector2(min.x + (ix + 0.5f) * step.x, py), a, b, c))
						cells[row + ix] = true;
			}
		}
		e.Cells = cells;
		e.CellsX = nx;
		e.CellsZ = nz;
		e.CellMin = min;
		e.CellInvStep = new Vector2(1f / step.x, 1f / step.y);
	}
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	private static bool PointInTri2D(Vector2 p, Vector2 a, Vector2 b, Vector2 c)
	{
		float d1 = (p.x - b.x) * (a.y - b.y) - (a.x - b.x) * (p.y - b.y);
		float d2 = (p.x - c.x) * (b.y - c.y) - (b.x - c.x) * (p.y - c.y);
		float d3 = (p.x - a.x) * (c.y - a.y) - (c.x - a.x) * (p.y - a.y);
		return !((d1 < 0f || d2 < 0f || d3 < 0f) && (d1 > 0f || d2 > 0f || d3 > 0f));
	}
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	private static bool Alive(Entry e) =>
		(object)e.VanillaRenderer != null && (UnityEngine.Object)e.VanillaRenderer != null && e.VanillaRenderer.gameObject.activeInHierarchy;
	internal bool SameSheet(int a, int b) =>
		(uint)a < (uint)_entries.Count && (uint)b < (uint)_entries.Count && _entries[a].Sheet.Matches(in _entries[b].Sheet);
	internal bool IsBuried(int index) =>
		(uint)index < (uint)_entries.Count && _entries[index].Buried;
	internal bool TryHit(Vector3 origin, Vector3 dir, ref float distance, out int index)
	{
		index = -1;
		if (!NuclearOceanPlugin.IsReservoirVisualEnabled) return false;
		int count = _entries.Count;
		for (int i = 0; i < count; i++)
		{
			Entry e = _entries[i];
			if (!Alive(e)) continue;
			float facing = dir.x * e.Sheet.Normal.x + dir.y * e.Sheet.Normal.y + dir.z * e.Sheet.Normal.z;
			if (facing >= -1e-4f) continue;
			float t = -e.Sheet.Above(origin) / facing;
			if (t <= 0f || t >= distance) continue;
			Vector3 p = e.WorldToLocal.MultiplyPoint3x4(new Vector3(origin.x + dir.x * t, origin.y + dir.y * t, origin.z + dir.z * t));
			int ix = Mathf.FloorToInt((p.x - e.CellMin.x) * e.CellInvStep.x);
			int iz = Mathf.FloorToInt((p.z - e.CellMin.y) * e.CellInvStep.y);
			if ((uint)ix >= (uint)e.CellsX || (uint)iz >= (uint)e.CellsZ || !e.Cells[iz * e.CellsX + ix]) continue;
			distance = t;
			index = i;
		}
		return index >= 0;
	}
	private void FadeShallowEdges(Material lake)
	{
		if (!lake.HasProperty(PropEdgeStrength)) return;
		float strength = lake.GetFloat(PropEdgeStrength);
		for (int i = 0; i < _mirrors.Length; i++)
		{
			Material m = _mirrors[i].Material;
			if ((object)m == null) continue;
			m.SetFloat(PropSoftEnabled, 1f);
			m.SetVector(PropSoftParams, new Vector4(0f, strength, 0f, 0f));
			m.EnableKeyword("_SOFTPARTICLES_ON");
		}
	}
	internal void SetBlockCountFromRescan(int blockCount) => _lastWaterBlockCount = blockCount;
	internal void RenderReflections(Camera cam, int[] targets)
	{
		for (int i = 0; i < _mirrors.Length; i++)
		{
			_mirrors[i].HasFrame = false;
			_mirrors[i].Target = targets[i];
		}
		if (!NuclearOceanPlugin.IsReservoirVisualEnabled || _entries.Count == 0
			|| (object)cam == null || (UnityEngine.Object)cam == null)
			return;
		Vector3 camPos = cam.transform.position;
		GeometryUtility.CalculateFrustumPlanes(cam, _frustumPlanes);
		int entryCount = _entries.Count;
		for (int i = 0; i < entryCount; i++)
		{
			Entry e = _entries[i];
			e.VisibleThisFrame = false;
			if (!Alive(e)) continue;
			Transform t = e.Transform;
			e.Sheet = new WaterSheet(t.TransformPoint(e.LocalAnchor), e.Normal);
			e.WorldToLocal = t.worldToLocalMatrix;
			e.VisibleThisFrame = e.Sheet.Above(camPos) > 0.25f && GeometryUtility.TestPlanesAABB(_frustumPlanes, e.VanillaRenderer.bounds);
		}
		for (int i = 0; i < _mirrors.Length; i++)
		{
			Mirror m = _mirrors[i];
			if ((uint)m.Target >= (uint)entryCount || !_entries[m.Target].VisibleThisFrame) continue;
			WaterSheet sheet = _entries[m.Target].Sheet;
			long pools = PoolsAt(sheet);
			Renderer[] far = FarScenery(pools, sheet.Point.y);
			SetRenderingOff(far, true);
			bool rendered;
			try
			{
				rendered = m.Reflection.RenderTimed(cam, sheet, forceObliqueClip: true, area: ScreenArea(cam, sheet), lowestDetail: pools != 0);
			}
			finally
			{
				SetRenderingOff(far, false);
			}
			if (!rendered) continue;
			RenderTexture rt = m.Reflection.ReflectionTexture;
			if ((object)rt == null || !rt.IsCreated()) continue;
			m.HasFrame = true;
			m.Sheet = sheet;
			NuclearOceanRenderer.SetMatTexture(m.Material, _usesBaseMap, rt);
		}
	}
	private long PoolsAt(WaterSheet sheet)
	{
		long pools = 0;
		int cap = Mathf.Min(_entries.Count, 64);
		for (int i = 0; i < cap; i++)
		{
			Entry e = _entries[i];
			if (!e.VisibleThisFrame || !sheet.Matches(in e.Sheet)) continue;
			if (!e.IsPool) return 0;
			pools |= 1L << i;
		}
		return pools;
	}
	private Renderer[] FarScenery(long pools, float planeY)
	{
		float radius = NuclearOceanPlugin.PoolSceneryRadiusM;
		if (radius <= 0f || pools == 0) return null;
		if (_farScenery.TryGetValue(pools, out Renderer[] cached)) return cached;
		if (_scenery == null)
		{
			MeshRenderer[] all = UnityEngine.Object.FindObjectsByType<MeshRenderer>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
			var list = new List<MeshRenderer>(all.Length / 2);
			for (int i = 0; i < all.Length; i++)
			{
				MeshRenderer r = all[i];
				if ((PhysicsLayers.StaticsMask & (1 << r.gameObject.layer)) != 0 && !r.forceRenderingOff)
					list.Add(r);
			}
			_scenery = list.ToArray();
		}
		int centreCount = 0;
		int cap = Mathf.Min(_entries.Count, 64);
		for (int i = 0; i < cap; i++)
			if ((pools & (1L << i)) != 0)
				_poolCentresScratch[centreCount++] = _entries[i].Transform.TransformPoint(_entries[i].LocalCentre);
		float radSq = radius * radius;
		var far = new List<Renderer>(_scenery.Length);
		for (int i = 0; i < _scenery.Length; i++)
		{
			MeshRenderer r = _scenery[i];
			if ((UnityEngine.Object)r == null) continue;
			Bounds bounds = r.bounds;
			bool outsideAll = true;
			for (int c = 0; c < centreCount; c++)
				if (bounds.SqrDistance(_poolCentresScratch[c]) <= radSq) { outsideAll = false; break; }
			if (outsideAll) far.Add(r);
		}
		Renderer[] result = far.ToArray();
		_farScenery[pools] = result;
		if (NuclearOceanPlugin.IsDebugLogging)
			NuclearOceanPlugin.Log?.LogInfo($"[PoolScenery] pools=0x{pools:X} y={planeY:F0} radius={radius:F0} hidden={result.Length} of {_scenery.Length} static renderers");
		return result;
	}
	private static void SetRenderingOff(Renderer[] renderers, bool off)
	{
		if (renderers == null) return;
		for (int i = 0; i < renderers.Length; i++)
			if ((UnityEngine.Object)renderers[i] != null) renderers[i].forceRenderingOff = off;
	}
	private Rect ScreenArea(Camera cam, WaterSheet sheet)
	{
		Matrix4x4 vp = cam.projectionMatrix * cam.worldToCameraMatrix;
		float near = cam.nearClipPlane;
		float minX = 1f, minY = 1f, maxX = 0f, maxY = 0f;
		int entryCount = _entries.Count;
		for (int i = 0; i < entryCount; i++)
		{
			Entry e = _entries[i];
			if (!e.VisibleThisFrame || !sheet.Matches(in e.Sheet)) continue;
			Matrix4x4 l2w = e.Transform.localToWorldMatrix;
			Vector3[] corners = e.Surface;
			for (int t = 0; t + 2 < corners.Length; t += 3)
			{
				Vector4 prev = ClipPoint(l2w, vp, sheet, corners[t + 2]);
				for (int k = 0; k < 3; k++)
				{
					Vector4 cur = ClipPoint(l2w, vp, sheet, corners[t + k]);
					if ((cur.w >= near) != (prev.w >= near))
					{
						Vector4 mid = Vector4.LerpUnclamped(prev, cur, (near - prev.w) / (cur.w - prev.w));
						IncludeClip(mid, ref minX, ref minY, ref maxX, ref maxY);
					}
					if (cur.w >= near) IncludeClip(cur, ref minX, ref minY, ref maxX, ref maxY);
					prev = cur;
				}
			}
		}
		return Rect.MinMaxRect(minX, minY, maxX, maxY);
	}
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	private static Vector4 ClipPoint(in Matrix4x4 l2w, in Matrix4x4 vp, in WaterSheet sheet, Vector3 local)
	{
		Vector3 w = l2w.MultiplyPoint3x4(local);
		float wy = sheet.HeightAt(w.x, w.z);
		return new Vector4(
			vp.m00 * w.x + vp.m01 * wy + vp.m02 * w.z + vp.m03,
			vp.m10 * w.x + vp.m11 * wy + vp.m12 * w.z + vp.m13,
			vp.m20 * w.x + vp.m21 * wy + vp.m22 * w.z + vp.m23,
			vp.m30 * w.x + vp.m31 * wy + vp.m32 * w.z + vp.m33);
	}
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	private static void IncludeClip(Vector4 c, ref float minX, ref float minY, ref float maxX, ref float maxY)
	{
		float invW = 0.5f / c.w;
		float vx = c.x * invW + 0.5f, vy = c.y * invW + 0.5f;
		if (vx < minX) minX = vx;
		if (vy < minY) minY = vy;
		if (vx > maxX) maxX = vx;
		if (vy > maxY) maxY = vy;
	}
	internal void HideWrappersAndRestoreVanilla()
	{
		for (int i = 0; i < _mirrors.Length; i++)
		{
			MeshRenderer mr = _mirrors[i].Overlay?.Renderer;
			if ((object)mr != null && (UnityEngine.Object)mr != null) mr.enabled = false;
		}
	}
	internal bool UpdateAndPrepare(Camera cam, Vector3 camPos, Color envReflTint, float envReflInt, float stormFactor)
	{
		WaterManager wm = SceneSingleton<WaterManager>.i;
		int blockCount = (object)wm != null && (UnityEngine.Object)wm != null ? WaterManager.GetWaterBlocks().waterBlocks.Length : 0;
		bool needsRescan = blockCount != _lastWaterBlockCount;
		if (needsRescan) _lastWaterBlockCount = blockCount;
		int entryCount = _entries.Count;
		if (entryCount == 0) return needsRescan;
		if (!NuclearOceanPlugin.IsReservoirVisualEnabled || !NuclearOceanPlugin.IsReflectionsEnabled
			|| (object)cam == null || (UnityEngine.Object)cam == null
			|| cam.cameraType != CameraType.Game || !ReferenceEquals(cam, Camera.main))
		{
			HideWrappersAndRestoreVanilla();
			return needsRescan;
		}
		float reflMaster = Mathf.Max(0f,
			NuclearOceanPlugin.ReflectionIntensityValue * (envReflInt / 0.75f) * (1f - stormFactor * 0.30f));
		for (int i = 0; i < _mirrors.Length; i++)
		{
			Mirror m = _mirrors[i];
			m.AltFade = m.HasFrame ? Mathf.Clamp01((m.Sheet.Above(camPos) - 0.25f) * 0.25f) : 0f;
			m.Reflect = false;
			if (m.AltFade <= 0.001f || (uint)m.Target >= (uint)entryCount || !Alive(_entries[m.Target])) continue;
			Entry target = _entries[m.Target];
			Vector3 anchor = target.Transform.TransformPoint(target.LocalAnchor);
			m.Reflect = Mathf.Abs(anchor.y - m.Sheet.Point.y) <= 1.0f;
		}
		bool anyVisible = false;
		for (int i = 0; i < entryCount; i++)
		{
			Entry e = _entries[i];
			if (!e.VisibleThisFrame || !Alive(e))
			{
				e.FrameOwner = -2;
				continue;
			}
			anyVisible = true;
			Transform t = e.Transform;
			e.Sheet = new WaterSheet(t.TransformPoint(e.LocalAnchor), e.Normal);
			e.LocalToWorld = t.localToWorldMatrix;
			int owner = -1;
			for (int k = 0; k < _mirrors.Length; k++)
				if (_mirrors[k].Reflect && _mirrors[k].Sheet.Matches(in e.Sheet)) { owner = k; break; }
			e.FrameOwner = owner;
		}
		if (!anyVisible)
		{
			HideWrappersAndRestoreVanilla();
			return needsRescan;
		}
		bool dbg = NuclearOceanPlugin.IsDebugLogging;
		long overlayStart = dbg ? Stopwatch.GetTimestamp() : 0L;
		bool any = false;
		for (int i = 0; i < _mirrors.Length; i++)
		{
			Mirror m = _mirrors[i];
			bool begun = false;
			float basePlaneY = 0f;
			for (int eIdx = 0; eIdx < entryCount; eIdx++)
			{
				Entry e = _entries[eIdx];
				if (e.FrameOwner < -1) continue;
				int targetSlot = e.FrameOwner >= 0 ? e.FrameOwner : 0;
				if (targetSlot != i) continue;
				if (!begun)
				{
					begun = any = true;
					basePlaneY = e.Sheet.Point.y + ReflYOffsetM;
					m.Overlay.Begin(cam, camPos, basePlaneY, envReflTint, reflMaster, m.AltFade);
				}
				WaterSheet raised = new WaterSheet(new Vector3(e.Sheet.Point.x, e.Sheet.Point.y + ReflYOffsetM, e.Sheet.Point.z), e.Normal);
				m.Overlay.Add(e.Surface, e.LocalToWorld, raised, basePlaneY, e.FrameOwner >= 0);
			}
			if (begun) m.Overlay.End();
			else m.Overlay.Renderer.enabled = false;
		}
		if (dbg && any) NuclearOceanPlanarReflection.CountOverlay(Stopwatch.GetTimestamp() - overlayStart);
		return needsRescan;
	}
	internal static bool ReadMeshData(Mesh srcMesh, out Vector3[] verts, out int[][] subTris)
	{
		int subCount = srcMesh.subMeshCount;
		subTris = new int[subCount][];
		if (srcMesh.isReadable)
		{
			verts = srcMesh.vertices;
			for (int s = 0; s < subCount; s++) subTris[s] = srcMesh.GetTriangles(s);
			return verts != null && verts.Length > 0;
		}
		if (!TryReadGpuMeshBuffers(srcMesh, out verts, out int[] fullIndices)) return false;
		for (int s = 0; s < subCount; s++)
		{
			SubMeshDescriptor sm = srcMesh.GetSubMesh(s);
			int[] tris = new int[sm.indexCount];
			for (int i = 0; i < sm.indexCount; i++) tris[i] = fullIndices[sm.indexStart + i] + sm.baseVertex;
			subTris[s] = tris;
		}
		return verts != null && verts.Length > 0;
	}
	private static bool TryReadGpuMeshBuffers(Mesh mesh, out Vector3[] verts, out int[] indices)
	{
		verts = null;
		indices = null;
		try
		{
			if (!mesh.HasVertexAttribute(VertexAttribute.Position) || mesh.GetVertexAttributeStream(VertexAttribute.Position) != 0)
				return false;
			int posOffset = mesh.GetVertexAttributeOffset(VertexAttribute.Position);
			VertexAttributeFormat fmt = mesh.GetVertexAttributeFormat(VertexAttribute.Position);
			int stride = mesh.GetVertexBufferStride(0);
			if (posOffset < 0 || stride < 6) return false;
			using GraphicsBuffer vb = mesh.GetVertexBuffer(0);
			using GraphicsBuffer ib = mesh.GetIndexBuffer();
			if (vb == null || ib == null || vb.count <= 0 || ib.count < 3) return false;
			byte[] vBytes = new byte[vb.count * stride];
			vb.GetData(vBytes);
			int vCount = vb.count;
			verts = new Vector3[vCount];
			if (fmt == VertexAttributeFormat.Float32)
			{
				for (int i = 0; i < vCount; i++)
				{
					int off = i * stride + posOffset;
					verts[i] = new Vector3(
						BitConverter.ToSingle(vBytes, off),
						BitConverter.ToSingle(vBytes, off + 4),
						BitConverter.ToSingle(vBytes, off + 8));
				}
			}
			else if (fmt == VertexAttributeFormat.Float16)
			{
				for (int i = 0; i < vCount; i++)
				{
					int off = i * stride + posOffset;
					verts[i] = new Vector3(
						Mathf.HalfToFloat(BitConverter.ToUInt16(vBytes, off)),
						Mathf.HalfToFloat(BitConverter.ToUInt16(vBytes, off + 2)),
						Mathf.HalfToFloat(BitConverter.ToUInt16(vBytes, off + 4)));
				}
			}
			else
			{
				verts = null;
				return false;
			}
			int idxCount = ib.count;
			indices = new int[idxCount];
			if (mesh.indexFormat == IndexFormat.UInt32 || ib.stride == 4)
			{
				ib.GetData(indices);
			}
			else
			{
				ushort[] u16 = new ushort[idxCount];
				ib.GetData(u16);
				for (int i = 0; i < idxCount; i++) indices[i] = u16[i];
			}
			return true;
		}
		catch (Exception ex)
		{
			if (NuclearOceanPlugin.IsDebugLogging)
				NuclearOceanPlugin.Log?.LogWarning($"[InlandWaterSurface] GPU buffer readback failed on '{mesh.name}': {ex.Message}");
			verts = null;
			indices = null;
			return false;
		}
	}
	public void Dispose()
	{
		Clear();
		DestroySafe(ref _depthMat);
		for (int i = 0; i < _mirrors.Length; i++)
		{
			_mirrors[i].Reflection.Dispose();
			_mirrors[i].Overlay.Dispose();
			DestroySafe(ref _mirrors[i].Material);
		}
	}
	private static void DestroySafe<T>(ref T obj) where T : UnityEngine.Object
	{
		if ((object)obj == null || (UnityEngine.Object)obj == null) return;
		UnityEngine.Object.Destroy(obj);
		obj = null;
	}
}