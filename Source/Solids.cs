using System;
using System.Collections.Generic;
using System.Threading;
using FreeIva;
using UnityEngine;

namespace FreeCrewIVA
{
	// Everything you can see in the cabins, in steps of 5 cm. In many cabins the seats and lockers are only drawn and
	// nothing solid is there, so asking the game what's in the way isn't enough.
	public class Solids
	{
		const float Size = 0.05f, Sample = 0.04f;

		// One cabin's surfaces, kept as long as nothing in it changes
		class Look
		{
			public int Signature;
			public Vector3[] Points; // in the space of the cabin, or of the ring
		}
		static readonly Dictionary<int, Look> known = new Dictionary<int, Look>();

		struct Surface
		{
			public Vector3[] Corners;
			public int[] Triangles;
			public Matrix4x4 Place;
		}

		class Job
		{
			public int Id;
			public Look Look;
			public Matrix4x4 ToPlace;
			public InternalModel Cabin; // still to be read
			public MeshRenderer[] Renderers;
			public int Next;
			public Matrix4x4 ToBase;
			public List<Surface> Surfaces;
		}

		readonly List<Job> jobs = new List<Job>();
		readonly Dictionary<int, Surface> meshes = new Dictionary<int, Surface>();
		volatile bool isReady, hasFailed;
		bool isStarted;
		Vector3 low;
		int nx, ny, nz;
		uint[] bits;

		public bool IsReady { get { return isReady; } }
		public int Count { get; private set; }

		public Solids(Place place)
		{
			foreach (InternalModel cabin in place.Cabins)
			{
				if (cabin == null) continue;
				Transform origin = place.Frame ?? cabin.transform;
				Job job = new Job { Id = cabin.GetInstanceID(), Cabin = cabin, ToBase = origin.worldToLocalMatrix };
				job.ToPlace = place.Frame != null ? Matrix4x4.identity : origin.localToWorldMatrix;
				int signature = Sign(cabin, origin);
				Look look;
				if (known.TryGetValue(job.Id, out look) && look.Signature == signature && look.Points != null) { job.Look = look; job.Cabin = null; }
				else
				{
					job.Look = known[job.Id] = new Look { Signature = signature };
					job.Surfaces = new List<Surface>();
				}
				jobs.Add(job);
			}
		}

		static bool IsVisible(MeshRenderer renderer)
		{
			if (renderer == null || !renderer.enabled || renderer.shadowCastingMode == UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly) return false;
			Material paint = renderer.sharedMaterial;
			if (paint == null || paint.shader == null) return false;
			string shader = paint.shader.name;
			if (shader.StartsWith("DepthMask") || shader.Contains("Additive") || shader.Contains("Particle")) return false;
			if (renderer.GetComponentInParent<Kerbal>() != null || renderer.GetComponentInParent<FreeIvaHatch>() != null) return false; // people move, and doors open
			return renderer.GetComponentInParent<PhysicalProp>() == null; // so do loose objects
		}

		// Where everything stands, roughly. Only the objects themselves: their needles and levers move all the time.
		static int Sign(InternalModel cabin, Transform origin)
		{
			unchecked
			{
				int sum = cabin.props.Count;
				foreach (InternalProp prop in cabin.props) if (prop != null && prop.gameObject.activeSelf && !IsLoose(prop)) sum += Spot(origin, prop.transform);
				foreach (Transform child in cabin.transform)
				{
					if (!child.gameObject.activeSelf) continue;
					sum += Spot(origin, child) + child.childCount;
				}
				return sum;
			}
		}

		static bool IsLoose(InternalProp prop)
		{
			foreach (InternalModule module in prop.internalModules) if (module is PhysicalProp) return true;
			return false;
		}

		static int Spot(Transform origin, Transform thing)
		{
			unchecked
			{
				Vector3 at = origin.InverseTransformPoint(thing.position);
				return Mathf.RoundToInt(at.x * 10 + 0.013f) * 73 + Mathf.RoundToInt(at.y * 10 + 0.013f) * 641 + Mathf.RoundToInt(at.z * 10 + 0.013f) * 40961;
			}
		}

		// Whether something was built, moved or taken away since
		public static bool HasChanged(Place place, int which)
		{
			if (place.Cabins.Count == 0) return false;
			InternalModel cabin = place.Cabins[which % place.Cabins.Count];
			Look look;
			return cabin != null && known.TryGetValue(cabin.GetInstanceID(), out look) && look.Signature != Sign(cabin, place.Frame ?? cabin.transform);
		}

		// Reading the models has to happen in the game's own thread, a few at a time. The counting is done in another one.
		public void Work(float milliseconds)
		{
			if (isStarted) return;
			System.Diagnostics.Stopwatch watch = System.Diagnostics.Stopwatch.StartNew();
			foreach (Job job in jobs)
			{
				if (job.Cabin == null) continue;
				if (job.Renderers == null) job.Renderers = job.Cabin.GetComponentsInChildren<MeshRenderer>();
				while (job.Next < job.Renderers.Length)
				{
					MeshRenderer renderer = job.Renderers[job.Next++];
					if (IsVisible(renderer)) Read(job, renderer);
					if (watch.Elapsed.TotalMilliseconds > milliseconds) return;
				}
				job.Renderers = null;
				job.Cabin = null;
			}
			isStarted = true;
			meshes.Clear();
			ThreadPool.QueueUserWorkItem(ignored =>
			{
				try { Fill(); }
				catch (Exception error) { hasFailed = true; Debug.LogError("[FreeCrewIVA] couldn't look at the cabin: " + error); }
				isReady = true; // without a map they go by what's solid
			});
		}

		void Read(Job job, MeshRenderer renderer)
		{
			MeshFilter filter = renderer.GetComponent<MeshFilter>();
			Mesh mesh = filter == null ? null : filter.sharedMesh;
			if (mesh == null) return;
			Surface surface;
			if (!meshes.TryGetValue(mesh.GetInstanceID(), out surface))
			{
				if (mesh.isReadable) surface = new Surface { Corners = mesh.vertices, Triangles = mesh.triangles };
				else // only its size is known: a small one counts as a box
				{
					Vector3 a = mesh.bounds.min, b = mesh.bounds.max;
					surface = new Surface
					{
						Corners = new[] { a, new Vector3(b.x, a.y, a.z), new Vector3(a.x, b.y, a.z), new Vector3(b.x, b.y, a.z), new Vector3(a.x, a.y, b.z), new Vector3(b.x, a.y, b.z), new Vector3(a.x, b.y, b.z), b },
						Triangles = renderer.bounds.size.magnitude < 1.4f ? new[] { 0, 1, 2, 1, 2, 3, 4, 5, 6, 5, 6, 7, 0, 1, 4, 1, 4, 5, 2, 3, 6, 3, 6, 7, 0, 2, 4, 2, 4, 6, 1, 3, 5, 3, 5, 7 } : new int[0]
					};
				}
				meshes[mesh.GetInstanceID()] = surface;
			}
			surface.Place = job.ToBase * renderer.transform.localToWorldMatrix;
			job.Surfaces.Add(surface);
		}

		void Fill()
		{
			foreach (Job job in jobs)
			{
				if (job.Surfaces == null) continue;
				HashSet<long> seen = new HashSet<long>();
				List<Vector3> points = new List<Vector3>();
				foreach (Surface surface in job.Surfaces) Spread(surface, seen, points);
				job.Look.Points = points.ToArray();
				job.Surfaces = null;
			}
			Vector3 high = Vector3.one * float.MinValue;
			low = Vector3.one * float.MaxValue;
			foreach (Job job in jobs)
				foreach (Vector3 point in job.Look.Points)
				{
					Vector3 at = job.ToPlace.MultiplyPoint3x4(point);
					low = Vector3.Min(low, at);
					high = Vector3.Max(high, at);
				}
			if (low.x > high.x) return;
			low -= Vector3.one * Size;
			nx = (int)((high.x - low.x) / Size) + 3;
			ny = (int)((high.y - low.y) / Size) + 3;
			nz = (int)((high.z - low.z) / Size) + 3;
			if ((long)nx * ny * nz > 400000000) { nx = ny = nz = 0; hasFailed = true; return; } // 50 MB, a ship of absurd size
			uint[] all = new uint[(int)(((long)nx * ny * nz + 31) / 32)];
			int count = 0;
			foreach (Job job in jobs)
				foreach (Vector3 point in job.Look.Points)
				{
					Vector3 at = (job.ToPlace.MultiplyPoint3x4(point) - low) / Size;
					int i = ((int)at.z * ny + (int)at.y) * nx + (int)at.x;
					all[i >> 5] |= 1u << (i & 31);
					++count;
				}
			Count = count;
			bits = all;
		}

		static void Spread(Surface surface, HashSet<long> seen, List<Vector3> points)
		{
			Vector3[] corners = new Vector3[surface.Corners.Length];
			for (int i = 0; i < corners.Length; ++i) corners[i] = surface.Place.MultiplyPoint3x4(surface.Corners[i]);
			int[] triangles = surface.Triangles;
			for (int i = 0; i + 2 < triangles.Length; i += 3)
			{
				Vector3 a = corners[triangles[i]], ab = corners[triangles[i + 1]] - a, ac = corners[triangles[i + 2]] - a;
				float longest = Mathf.Sqrt(Mathf.Max(ab.sqrMagnitude, Mathf.Max(ac.sqrMagnitude, (ab - ac).sqrMagnitude)));
				if (float.IsNaN(longest) || longest > 60) continue;
				int steps = Mathf.Max(1, (int)(longest / Sample) + 1);
				for (int u = 0; u <= steps; ++u) for (int v = 0; v <= steps - u; ++v)
				{
					Vector3 at = a + ab * ((float)u / steps) + ac * ((float)v / steps);
					long key = ((long)Mathf.RoundToInt(at.x / Sample) & 0xFFFFF) | ((long)Mathf.RoundToInt(at.y / Sample) & 0xFFFFF) << 20 | ((long)Mathf.RoundToInt(at.z / Sample) & 0xFFFFF) << 40;
					if (seen.Add(key)) points.Add(at);
				}
			}
		}

		// ---- asking (all in the place's space) ----

		public bool Has(Vector3 at)
		{
			if (bits == null) return false;
			float x = (at.x - low.x) / Size, y = (at.y - low.y) / Size, z = (at.z - low.z) / Size;
			if (x < 0 || y < 0 || z < 0 || x >= nx || y >= ny || z >= nz) return false;
			int i = ((int)z * ny + (int)y) * nx + (int)x;
			return (bits[i >> 5] >> (i & 31) & 1) != 0;
		}

		static readonly Dictionary<int, Vector2[]> discs = new Dictionary<int, Vector2[]>();

		static Vector2[] Disc(float radius)
		{
			int key = Mathf.RoundToInt(radius * 1000);
			Vector2[] disc;
			if (discs.TryGetValue(key, out disc)) return disc;
			List<Vector2> all = new List<Vector2>();
			int reach = Mathf.CeilToInt(radius / Size);
			for (int x = -reach; x <= reach; ++x) for (int y = -reach; y <= reach; ++y) if (new Vector2(x, y).magnitude * Size <= radius + 0.001f) all.Add(new Vector2(x, y) * Size);
			all.Sort((a, b) => a.sqrMagnitude.CompareTo(b.sqrMagnitude));
			return discs[key] = all.ToArray();
		}

		// An upright cylinder
		public bool HasIn(Vector3 feet, Vector3 up, float from, float to, float radius)
		{
			if (bits == null) return false;
			Vector3 right = Vector3.Cross(up, Mathf.Abs(up.y) < 0.9f ? Vector3.up : Vector3.right).normalized, ahead = Vector3.Cross(right, up);
			foreach (Vector2 spot in Disc(radius))
			{
				Vector3 at = feet + right * spot.x + ahead * spot.y;
				for (float height = from; height <= to; height += Size) if (Has(at + up * height)) return true;
			}
			return false;
		}

		public bool HasBall(Vector3 at, float radius)
		{
			if (bits == null) return false;
			int reach = Mathf.CeilToInt(radius / Size);
			for (int x = -reach; x <= reach; ++x) for (int y = -reach; y <= reach; ++y) for (int z = -reach; z <= reach; ++z)
			{
				Vector3 offset = new Vector3(x, y, z) * Size;
				if (offset.sqrMagnitude <= radius * radius && Has(at + offset)) return true;
			}
			return false;
		}

		// Whether something visible is between two points, apart from what's right at the ends
		public bool HasBetween(Vector3 from, Vector3 to, float skipStart, float skipEnd)
		{
			if (bits == null) return false;
			float length = Vector3.Distance(from, to);
			for (float at = skipStart; at < length - skipEnd; at += Size * 0.7f) if (Has(Vector3.Lerp(from, to, at / length))) return true;
			return false;
		}
	}
}
