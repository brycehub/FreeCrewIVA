using System.Collections.Generic;
using System.Diagnostics;
using FreeIva;
using UnityEngine;

namespace FreeCrewIVA
{
	// Somewhere kerbals can be: all cabins that stand still together, or one spinning ring.
	// Everything is kept in the place's own space, so a ring can turn without anyone sliding along its wall.
	public class Place
	{
		public const int Walls = 1 << 16, Things = 1 << 20;

		public readonly ICentrifuge Ring;
		public readonly Transform Frame;
		public readonly List<InternalModel> Cabins = new List<InternalModel>();
		public readonly List<Thing> Stuff = new List<Thing>();
		public Vector3 Down = Vector3.down;
		public Grid Grid;

		public Place(ICentrifuge ring)
		{
			Ring = ring;
			if (ring != null) Frame = ring.IVARotationRoot;
		}

		public bool IsGone { get { return Ring != null && Frame == null; } }

		public Vector3 Out(Vector3 at) { return Frame == null ? at : Frame.TransformPoint(at); }
		public Vector3 In(Vector3 at) { return Frame == null ? at : Frame.InverseTransformPoint(at); }
		public Vector3 OutWay(Vector3 way) { return Frame == null ? way : Frame.rotation * way; }
		public Vector3 InWay(Vector3 way) { return Frame == null ? way : Quaternion.Inverse(Frame.rotation) * way; }
		public Quaternion Out(Quaternion turn) { return Frame == null ? turn : Frame.rotation * turn; }
		public Quaternion In(Quaternion turn) { return Frame == null ? turn : Quaternion.Inverse(Frame.rotation) * turn; }

		public Vector3 UpAt(Vector3 at)
		{
			if (Ring == null) return -Down;
			Vector3 outward = new Vector3(at.x, at.y, 0);
			return outward.sqrMagnitude < 0.0001f ? Vector3.up : -outward.normalized;
		}

		// What it feels like in the seats of a ring
		public float RingGravity
		{
			get
			{
				float most = 0;
				if (Ring != null && Frame != null)
					foreach (InternalModel cabin in Cabins)
						if (cabin != null) foreach (InternalSeat seat in cabin.seats) if (seat != null && seat.seatTransform != null) most = Mathf.Max(most, GravityAt(In(seat.seatTransform.position)));
				return most;
			}
		}

		public float GravityAt(Vector3 at)
		{
			float omega = Ring == null ? 0 : Ring.CurrentSpinRate * Mathf.Deg2Rad;
			return omega * omega * new Vector2(at.x, at.y).magnitude;
		}

		public bool Has(InternalModel cabin) { return Cabins.Contains(cabin); }

		readonly List<Vector3> doorways = new List<Vector3>();

		public void FindDoorways()
		{
			doorways.Clear();
			foreach (InternalModel cabin in Cabins)
			{
				InternalModuleFreeIva module = InternalModuleFreeIva.GetForModel(cabin);
				if (module == null) continue;
				foreach (FreeIvaHatch hatch in module.Hatches) if (hatch != null && hatch.ConnectedHatch != null) doorways.Add(In(hatch.transform.position));
			}
		}

		// Nobody hangs around where others want to pass
		public bool IsDoorway(Vector3 at)
		{
			foreach (Vector3 door in doorways) if (Vector3.Distance(door, at) < 0.6f) return true;
			return false;
		}

		static readonly RaycastHit[] hits = new RaycastHit[32];

		// Nothing solid between two points (world space)
		public static bool IsClear(Vector3 from, Vector3 to, bool onlyWalls = false)
		{
			Vector3 way = to - from;
			float length = way.magnitude;
			if (length < 0.001f) return true;
			int count = Physics.RaycastNonAlloc(from, way / length, hits, length, Walls, QueryTriggerInteraction.Ignore);
			for (int i = 0; i < count; ++i)
			{
				if (IsLoose(hits[i].collider)) continue;
				if (onlyWalls && !(hits[i].collider is MeshCollider) && hits[i].collider.GetComponentInParent<FreeIvaHatch>() == null) continue;
				return false;
			}
			return true;
		}

		// The player and floating objects: they move, so they don't count as something in the way
		public static bool IsLoose(Collider collider)
		{
			Rigidbody body = collider.attachedRigidbody;
			return body != null && !body.isKinematic;
		}

		// First solid thing on the way, for a ball of this size (world space)
		public static bool Bump(Vector3 from, float radius, Vector3 way, float length, out RaycastHit first)
		{
			first = new RaycastHit();
			int count = Physics.SphereCastNonAlloc(from, radius, way, hits, length, Walls, QueryTriggerInteraction.Ignore);
			float nearest = float.MaxValue;
			for (int i = 0; i < count; ++i)
			{
				if (hits[i].distance <= 0 || hits[i].distance >= nearest || IsLoose(hits[i].collider)) continue;
				nearest = hits[i].distance;
				first = hits[i];
			}
			return nearest < float.MaxValue;
		}

		public static bool FindFloor(Vector3 from, Vector3 down, float length, out RaycastHit floor)
		{
			floor = new RaycastHit();
			int count = Physics.RaycastNonAlloc(from, down, hits, length, Walls, QueryTriggerInteraction.Ignore);
			float nearest = float.MaxValue;
			for (int i = 0; i < count; ++i)
			{
				if (hits[i].distance >= nearest || IsLoose(hits[i].collider)) continue;
				nearest = hits[i].distance;
				floor = hits[i];
			}
			return nearest < float.MaxValue;
		}
	}

	public class Cell
	{
		public bool IsFree;
		public Vector3 At; // where a kerbal's middle goes, in the place's space
		public FreeIvaHatch Door; // a closed door is in the way
	}

	// Free space in small steps, looked at only where somebody wants to go.
	// Floating, a cell is free if a ball fits. Standing, it also needs a floor under it and room for the head.
	public class Grid
	{
		public const float Step = 0.15f;
		public const float Middle = 0.37f; // from the feet to the point a kerbal turns around
		const float Ball = 0.19f, Girth = 0.14f, Height = 0.64f;

		public readonly Place Place;
		public readonly bool IsStanding;
		readonly Dictionary<int, Cell> cells = new Dictionary<int, Cell>();
		readonly List<KeyValuePair<Transform, Bounds>> rooms = new List<KeyValuePair<Transform, Bounds>>();
		static readonly Collider[] found = new Collider[48];

		public Grid(Place place, bool isStanding)
		{
			Place = place;
			IsStanding = isStanding;
			foreach (InternalModel cabin in place.Cabins) Measure(cabin);
		}

		public void Forget() { cells.Clear(); }

		void Measure(InternalModel cabin)
		{
			if (cabin == null) return;
			Transform root = cabin.transform;
			Bounds size = new Bounds();
			bool isFirst = true;
			foreach (Collider collider in cabin.GetComponentsInChildren<Collider>())
			{
				if (collider.gameObject.layer != 16 || collider.isTrigger || !collider.enabled || Place.IsLoose(collider)) continue;
				Bounds box = collider.bounds;
				for (int i = 0; i < 8; ++i)
				{
					Vector3 corner = root.InverseTransformPoint(box.center + Vector3.Scale(box.extents, new Vector3((i & 1) * 2 - 1, (i & 2) - 1, (i & 4) / 2 - 1)));
					if (isFirst) size = new Bounds(corner, Vector3.zero);
					else size.Encapsulate(corner);
					isFirst = false;
				}
			}
			if (isFirst) return;
			size.Expand(0.3f);
			rooms.Add(new KeyValuePair<Transform, Bounds>(root, size));
		}

		bool IsInside(Vector3 world)
		{
			foreach (KeyValuePair<Transform, Bounds> room in rooms) if (room.Key != null && room.Value.Contains(room.Key.InverseTransformPoint(world))) return true;
			return false;
		}

		public bool IsIn(InternalModel cabin, Vector3 world)
		{
			foreach (KeyValuePair<Transform, Bounds> room in rooms) if (room.Key == cabin.transform && room.Value.Contains(room.Key.InverseTransformPoint(world))) return true;
			return false;
		}

		public static int Key(int x, int y, int z) { return (x + 512) | (y + 512) << 10 | (z + 512) << 20; }
		public static void Split(int key, out int x, out int y, out int z)
		{
			x = (key & 1023) - 512;
			y = (key >> 10 & 1023) - 512;
			z = (key >> 20 & 1023) - 512;
		}
		public static int KeyAt(Vector3 at) { return Key(Mathf.RoundToInt(at.x / Step), Mathf.RoundToInt(at.y / Step), Mathf.RoundToInt(at.z / Step)); }

		public Cell this[int key]
		{
			get
			{
				Cell cell;
				if (!cells.TryGetValue(key, out cell)) cells[key] = cell = Look(key);
				return cell;
			}
		}

		public bool IsFree(Vector3 at)
		{
			Cell cell = this[KeyAt(at)];
			return cell.IsFree && cell.Door == null;
		}

		Cell Look(int key)
		{
			Cell cell = new Cell();
			int x, y, z;
			Split(key, out x, out y, out z);
			cell.At = new Vector3(x, y, z) * Step;
			if (Mathf.Abs(x) > 500 || Mathf.Abs(y) > 500 || Mathf.Abs(z) > 500) return cell;
			Vector3 world = Place.Out(cell.At);
			if (!IsInside(world)) return cell;
			int count;
			if (IsStanding)
			{
				Vector3 up = Place.OutWay(Place.UpAt(cell.At));
				RaycastHit floor;
				// one layer of cells lies between these two heights, so every bit of floor belongs to one cell
				if (!Place.FindFloor(world, -up, Middle + Step / 2, out floor) || floor.distance < Middle - Step / 2 || Vector3.Dot(floor.normal, up) < 0.75f) return cell;
				Vector3 feet = floor.point, side = Vector3.Cross(up, Mathf.Abs(up.y) < 0.9f ? Vector3.up : Vector3.right).normalized * 0.09f;
				for (int i = 0; i < 4; ++i) // not on the edge of a hole
				{
					if (!Place.FindFloor(feet + side + up * 0.2f, -up, 0.32f, out floor)) return cell;
					side = Vector3.Cross(up, side);
				}
				cell.At = Place.In(feet + up * Middle);
				count = Physics.OverlapCapsuleNonAlloc(feet + up * (Girth + 0.07f), feet + up * (Height - Girth), Girth, found, Place.Walls | Place.Things, QueryTriggerInteraction.Ignore);
			}
			else count = Physics.OverlapSphereNonAlloc(world, Ball, found, Place.Walls | Place.Things, QueryTriggerInteraction.Ignore);
			for (int i = 0; i < count; ++i)
			{
				FreeIvaHatch door;
				if (!IsInTheWay(found[i], out door)) continue;
				if (door == null) return cell;
				cell.Door = door;
			}
			cell.IsFree = true;
			return cell;
		}

		static bool IsInTheWay(Collider collider, out FreeIvaHatch door)
		{
			door = null;
			if (Place.IsLoose(collider)) return false;
			FreeIvaHatch hatch = collider.GetComponentInParent<FreeIvaHatch>();
			if (collider.gameObject.layer == 20)
			{
				Vector3 size = collider.bounds.size;
				return hatch == null && Mathf.Max(size.x, Mathf.Max(size.y, size.z)) < 1; // larger ones are for clicking on whole walls
			}
			if (hatch != null && CanOpen(hatch)) door = hatch;
			return true;
		}

		// Only doors that lead to another cabin. The ones to the outside are never touched.
		public static bool CanOpen(FreeIvaHatch hatch)
		{
			return Settings.OpenDoors && Settings.VisitOtherCabins && hatch.enabled && !hatch.CanEVA && !hatch.IsOpen && hatch.ConnectedHatch != null && !hatch.ConnectedHatch.CanEVA && hatch.GetInteraction() == FreeIvaHatch.Interaction.Open;
		}

		static readonly List<Vector3> around = new List<Vector3>();

		// The free cell closest to a point (place's space) that can be reached from it in a straight line, or 0
		public int Nearest(Vector3 at, float reach, bool needsSight = true)
		{
			if (around.Count == 0)
			{
				for (int x = -8; x <= 8; ++x) for (int y = -8; y <= 8; ++y) for (int z = -8; z <= 8; ++z) around.Add(new Vector3(x, y, z));
				around.Sort((a, b) => a.sqrMagnitude.CompareTo(b.sqrMagnitude));
			}
			Vector3 middle = new Vector3(Mathf.Round(at.x / Step), Mathf.Round(at.y / Step), Mathf.Round(at.z / Step));
			float most = reach / Step;
			Vector3 from = Place.Out(at);
			foreach (Vector3 offset in around)
			{
				if (offset.sqrMagnitude > most * most) break;
				Vector3 spot = middle + offset;
				int key = Key((int)spot.x, (int)spot.y, (int)spot.z);
				Cell cell = this[key];
				if (!cell.IsFree || cell.Door != null) continue;
				if (needsSight && !Place.IsClear(from, Place.Out(cell.At), true)) continue;
				return key;
			}
			return 0;
		}

		// A straight line that stays in free cells, without closed doors
		public bool IsStraight(Vector3 from, Vector3 to)
		{
			float length = Vector3.Distance(from, to);
			int steps = Mathf.CeilToInt(length / 0.07f);
			for (int i = 1; i < steps; ++i) if (!IsFree(Vector3.Lerp(from, to, (float)i / steps))) return false;
			return true;
		}
	}

	// Everywhere somebody can get to from one spot, worked out a little at a time
	public class Flood
	{
		const int Most = 9000;

		public readonly Grid Grid;
		public readonly List<int> Reached = new List<int>();
		public bool IsDone;
		readonly Dictionary<int, int> from = new Dictionary<int, int>();
		readonly int start;
		int next;

		static readonly List<int> steps = Steps();
		static readonly Stopwatch watch = new Stopwatch();

		static List<int> Steps()
		{
			List<int> all = new List<int>();
			for (int far = 1; far <= 2; ++far) for (int x = -1; x <= 1; ++x) for (int y = -1; y <= 1; ++y) for (int z = -1; z <= 1; ++z)
				if (Mathf.Abs(x) + Mathf.Abs(y) + Mathf.Abs(z) == far) all.Add(x + (y << 10) + (z << 20));
			return all;
		}

		public Flood(Grid grid, int start)
		{
			Grid = grid;
			this.start = start;
			from[start] = start;
			Reached.Add(start);
			IsDone = start == 0;
		}

		public bool Has(int key) { return from.ContainsKey(key); }

		public void Work(float milliseconds)
		{
			if (IsDone) return;
			watch.Reset();
			watch.Start();
			while (next < Reached.Count && Reached.Count < Most)
			{
				int key = Reached[next++];
				foreach (int step in steps)
				{
					int other = key + step;
					if (from.ContainsKey(other)) continue;
					if (!Grid[other].IsFree) continue;
					from[other] = key;
					Reached.Add(other);
				}
				if (watch.Elapsed.TotalMilliseconds > milliseconds) return;
			}
			IsDone = true;
		}

		// The way there, with the corners cut
		public List<Cell> PathTo(int key)
		{
			if (!from.ContainsKey(key)) return null;
			List<Cell> all = new List<Cell>();
			for (int at = key; ; at = from[at])
			{
				all.Add(Grid[at]);
				if (at == start || all.Count > Most) break;
			}
			all.Reverse();
			List<Cell> path = new List<Cell> { all[0] };
			int here = 0;
			while (here < all.Count - 1)
			{
				int to = here + 1;
				for (int far = Mathf.Min(all.Count - 1, here + 16); far > here + 1; --far)
				{
					bool hasDoor = false;
					for (int i = here; i <= far && !hasDoor; ++i) hasDoor = all[i].Door != null;
					if (hasDoor || !Grid.IsStraight(all[here].At, all[far].At)) continue;
					to = far;
					break;
				}
				here = to;
				path.Add(all[here]);
			}
			return path;
		}
	}
}
