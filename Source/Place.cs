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
		public Solids Solids, NewSolids; // the new one takes over once it's ready
		public int Searched; // cabins looked through for things to use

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
		public bool IsFree, IsRoomy;
		public bool IsLow; // only with the head down, or floating: too small for a whole kerbal
		public bool IsShifted; // a narrow place: a bit off the middle there is room
		public Vector3 At; // where a kerbal's middle goes, in the place's space
		public FreeIvaHatch Door; // a closed door is in the way
		public int Price { get { return (IsRoomy ? 1 : 4) + (Door != null ? 3 : 0) + (IsLow ? 4 : 0); } }
	}

	// Free space in small steps, looked at only where somebody wants to go.
	// Floating, a cell is free if a ball fits. Standing, it also needs a floor under it and room for the head.
	// It's roomy if nothing is even close: that's where they'd rather go.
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
		static readonly Vector2[] Shifts = { Vector2.zero, new Vector2(0.05f, 0), new Vector2(-0.05f, 0), new Vector2(0, 0.05f), new Vector2(0, -0.05f), new Vector2(0.05f, 0.05f), new Vector2(-0.05f, 0.05f), new Vector2(0.05f, -0.05f), new Vector2(-0.05f, -0.05f) };

		public Grid(Place place, bool isStanding)
		{
			Place = place;
			IsStanding = isStanding;
			foreach (InternalModel cabin in place.Cabins) Measure(cabin);
		}

		public bool IsReady { get { return Place.Solids != null && Place.Solids.IsReady; } }

		public void Forget() { cells.Clear(); }

		// True when a map has just been finished
		public bool Work(float milliseconds)
		{
			if (!IsReady) { Place.Solids.Work(milliseconds); return Place.Solids.IsReady; }
			if (Place.NewSolids == null) return false;
			Place.NewSolids.Work(milliseconds);
			if (!Place.NewSolids.IsReady) return false;
			Place.Solids = Place.NewSolids;
			Place.NewSolids = null;
			Forget();
			return true;
		}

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

		Cell Look(int key)
		{
			Cell cell = new Cell();
			int x, y, z;
			Split(key, out x, out y, out z);
			cell.At = new Vector3(x, y, z) * Step;
			if (Mathf.Abs(x) > 500 || Mathf.Abs(y) > 500 || Mathf.Abs(z) > 500) return cell;
			Vector3 world = Place.Out(cell.At);
			if (!IsInside(world)) return cell;
			Solids solids = Place.Solids;
			int count;
			if (IsStanding)
			{
				Vector3 upHere = Place.UpAt(cell.At), up = Place.OutWay(upHere);
				RaycastHit floor;
				// one layer of cells lies between these two heights, so every bit of floor belongs to one cell
				if (!Place.FindFloor(world, -up, Middle + Step / 2, out floor) || floor.distance < Middle - Step / 2 || Vector3.Dot(floor.normal, up) < 0.75f) return cell;
				Vector3 feet = floor.point, side = Vector3.Cross(up, Mathf.Abs(up.y) < 0.9f ? Vector3.up : Vector3.right).normalized * 0.09f;
				for (int i = 0; i < 4; ++i) // not on the edge of a hole
				{
					if (!Place.FindFloor(feet + side + up * 0.2f, -up, 0.32f, out floor)) return cell;
					side = Vector3.Cross(up, side);
				}
				Vector3 at = Place.In(feet), aside = Vector3.Cross(upHere, Mathf.Abs(upHere.y) < 0.9f ? Vector3.up : Vector3.right).normalized, along = Vector3.Cross(aside, upHere);
				bool isFit = false;
				for (int i = 0; i < 9 && !isFit; ++i)
				{
					Vector3 here = at + aside * Shifts[i].x + along * Shifts[i].y;
					// legs and body are slim, the head isn't
					if (solids.HasIn(here, upHere, 0.13f, 0.36f, 0.12f) || solids.HasIn(here, upHere, 0.4f, 0.58f, 0.14f)) continue;
					bool isLow = solids.HasIn(here, upHere, 0.6f, 0.76f, 0.15f);
					if (isLow && (i > 0 || solids.HasIn(here, upHere, 0.58f, 0.64f, 0.08f))) continue;
					isFit = true;
					cell.IsLow = isLow;
					cell.IsShifted = i > 0;
					cell.At = here + upHere * Middle;
					cell.IsRoomy = i == 0 && !isLow && !solids.HasIn(here, upHere, 0.13f, 0.74f, 0.2f);
				}
				if (!isFit) return cell;
				feet = Place.Out(cell.At - upHere * Middle);
				count = Physics.OverlapCapsuleNonAlloc(feet + up * (Girth + 0.07f), feet + up * (Height - Girth), Girth, found, Place.Walls | Place.Things, QueryTriggerInteraction.Ignore);
			}
			else
			{
				bool isFit = false;
				Vector3 middle = cell.At;
				for (int i = 0; i < 7 && !isFit; ++i)
				{
					Vector3 here = i == 0 ? middle : middle + new Vector3(i == 1 ? 0.05f : i == 2 ? -0.05f : 0, i == 3 ? 0.05f : i == 4 ? -0.05f : 0, i == 5 ? 0.05f : i == 6 ? -0.05f : 0);
					if (solids.HasBall(here, 0.15f)) continue;
					isFit = true;
					cell.At = here;
					cell.IsShifted = i > 0;
				}
				if (!isFit) return cell;
				cell.IsRoomy = !cell.IsShifted && !solids.HasBall(cell.At, 0.25f);
				cell.IsLow = true; // no way to be here without a part of the body in something
				for (int i = 0; i < 6 && cell.IsLow; ++i) cell.IsLow = Bumps(cell.At, new Vector3(i == 0 ? 1 : i == 1 ? -1 : 0, i == 2 ? 1 : i == 3 ? -1 : 0, i == 4 ? 1 : i == 5 ? -1 : 0)) > 0;
				count = Physics.OverlapSphereNonAlloc(Place.Out(cell.At), Ball, found, Place.Walls | Place.Things, QueryTriggerInteraction.Ignore);
			}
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

		static List<Vector3> Around()
		{
			if (around.Count > 0) return around;
			for (int x = -8; x <= 8; ++x) for (int y = -8; y <= 8; ++y) for (int z = -8; z <= 8; ++z) around.Add(new Vector3(x, y, z));
			around.Sort((a, b) => a.sqrMagnitude.CompareTo(b.sqrMagnitude));
			return around;
		}

		static Vector3 Rounded(Vector3 at) { return new Vector3(Mathf.Round(at.x / Step), Mathf.Round(at.y / Step), Mathf.Round(at.z / Step)); }

		// The free cell closest to a point (place's space), or 0
		public int Nearest(Vector3 at, float reach, bool needsSight = true)
		{
			Vector3 middle = Rounded(at), from = Place.Out(at);
			float most = reach / Step;
			foreach (Vector3 offset in Around())
			{
				if (offset.sqrMagnitude > most * most) break;
				Vector3 spot = middle + offset;
				int key = Key((int)spot.x, (int)spot.y, (int)spot.z);
				Cell cell = this[key];
				if (!cell.IsFree || cell.Door != null) continue;
				if (needsSight && (!Place.IsClear(from, Place.Out(cell.At), true) || Place.Solids.HasBetween(at, cell.At, 0.1f, 0.05f))) continue;
				return key;
			}
			return 0;
		}

		// Where to get out of a seat, and to come back to: in front of it or beside it, not over the backrest and not up on the table
		// not: cells that turned out to lead nowhere. within: only where one can get to
		public int BySeat(Vector3 eyes, Vector3 ahead, Vector3 up, float reach, HashSet<int> not = null, Flood within = null)
		{
			Vector3 middle = Rounded(eyes);
			float most = reach / Step, least = float.MaxValue;
			int best = 0;
			foreach (Vector3 offset in Around())
			{
				if (offset.sqrMagnitude > most * most) break;
				if (offset.magnitude * Step - 0.15f > least) break;
				Vector3 spot = middle + offset;
				int key = Key((int)spot.x, (int)spot.y, (int)spot.z);
				if ((not != null && not.Contains(key)) || (within != null && !within.Has(key))) continue;
				Cell cell = this[key];
				if (!cell.IsFree || cell.Door != null) continue;
				Vector3 way = cell.At - eyes, flat = Vector3.ProjectOnPlane(way, up);
				float front = flat.magnitude < 0.05f ? 1 : Vector3.Dot(flat.normalized, ahead);
				float cost = way.magnitude + (front < -0.35f ? 1.5f : front < 0.1f ? 0.12f : 0) + (cell.IsRoomy ? 0 : 0.1f);
				if (IsStanding) cost += Mathf.Clamp(Vector3.Dot(way, up) + 0.2f, 0, 0.3f) * 1.5f; // the floor rather than the table
				if (!IsStanding && cost < least) cost += Bumps(cell.At, up) * 0.12f; // room for the legs as well
				if (cost >= least) continue;
				Vector3 head = cell.At + (IsStanding ? up * 0.23f : Vector3.zero);
				if (!IsOpen(eyes, head, 0.12f))
				{
					Vector3 over = cell.At + up * Vector3.Dot(eyes - cell.At, up); // over the armrest and down
					cost += 0.25f;
					if (cost >= least || !IsOpen(eyes, over, 0.12f) || !IsOpen(over, head, 0)) continue;
				}
				least = cost;
				best = key;
			}
			return least > 1.7f ? 0 : best;
		}

		bool IsOpen(Vector3 from, Vector3 to, float skip) { return Place.IsClear(Place.Out(from), Place.Out(to), true) && !Place.Solids.HasBetween(from, to, skip, 0.05f); }

		// Whether a kerbal fits at exactly this point, not just in the cell
		bool Fits(Vector3 at)
		{
			if (!IsStanding) return !Place.Solids.HasBall(at, 0.14f);
			Vector3 up = Place.UpAt(at), feet = at - up * Middle;
			return !Place.Solids.HasIn(feet, up, 0.15f, 0.36f, 0.115f) && !Place.Solids.HasIn(feet, up, 0.4f, 0.58f, 0.13f);
		}

		// How much of a floating kerbal is in something, from the boots to the hair (0: nothing)
		public int Bumps(Vector3 middle, Vector3 up)
		{
			int count = 0;
			if (Place.Solids.HasBall(middle - up * 0.27f, 0.1f)) count += 2;
			if (Place.Solids.HasBall(middle - up * 0.12f, 0.1f)) count += 2;
			if (Place.Solids.HasBall(middle + up * 0.03f, 0.12f)) count += 2;
			if (Place.Solids.HasBall(middle + up * 0.24f, 0.15f)) count += 3;
			return count;
		}

		// Between two cells next to each other
		public bool IsPassable(Cell one, Cell two)
		{
			if (!one.IsShifted && !two.IsShifted) return true;
			Vector3 middle = (one.At + two.At) / 2;
			return Fits(middle) && Place.IsClear(Place.Out(one.At), Place.Out(two.At));
		}

		// What a straight line costs, in the same coin as the cells on the way, or -1 if it isn't free
		public float Straight(Vector3 from, Vector3 to)
		{
			float length = Vector3.Distance(from, to), sum = 0;
			int steps = Mathf.Max(1, Mathf.CeilToInt(length / 0.06f));
			for (int i = 0; i <= steps; ++i)
			{
				Vector3 at = Vector3.Lerp(from, to, (float)i / steps);
				Cell cell = this[KeyAt(at)];
				if (!cell.IsFree || cell.Door != null || (!cell.IsRoomy && !Fits(at))) return -1;
				sum += cell.Price;
			}
			return sum / (steps + 1) * length / Step * 10;
		}
	}

	// Everywhere somebody can get to from one spot and the best way there, worked out a little at a time
	public class Flood
	{
		const int Most = 7000, Slots = 256;

		public readonly Grid Grid;
		public readonly List<int> Reached = new List<int>(); // the cheapest first
		public bool IsDone;
		readonly Dictionary<int, int> from = new Dictionary<int, int>(), cost = new Dictionary<int, int>();
		readonly HashSet<int> isSettled = new HashSet<int>();
		readonly List<int>[] waiting = new List<int>[Slots];
		readonly int start;
		readonly List<Vector3> people = new List<Vector3>();
		int now, left;

		static readonly List<KeyValuePair<int, int>> steps = Steps();
		static readonly Stopwatch watch = new Stopwatch();

		static List<KeyValuePair<int, int>> Steps()
		{
			List<KeyValuePair<int, int>> all = new List<KeyValuePair<int, int>>();
			for (int x = -1; x <= 1; ++x) for (int y = -1; y <= 1; ++y) for (int z = -1; z <= 1; ++z)
			{
				int far = Mathf.Abs(x) + Mathf.Abs(y) + Mathf.Abs(z);
				if (far == 1 || far == 2) all.Add(new KeyValuePair<int, int>(x + (y << 10) + (z << 20), far == 1 ? 10 : 14));
			}
			return all;
		}

		// others: who stands around, better not to walk through them
		public Flood(Grid grid, int start, IEnumerable<Vector3> others = null)
		{
			Grid = grid;
			this.start = start;
			if (others != null) people.AddRange(others);
			IsDone = start == 0;
			if (IsDone) return;
			from[start] = start;
			cost[start] = 0;
			Put(start, 0);
		}

		void Put(int key, int at)
		{
			List<int> slot = waiting[at % Slots];
			if (slot == null) waiting[at % Slots] = slot = new List<int>();
			slot.Add(key);
			++left;
		}

		public bool Has(int key) { return isSettled.Contains(key); }

		int Price(Cell cell)
		{
			int price = cell.Price;
			foreach (Vector3 other in people) if ((other - cell.At).sqrMagnitude < 0.12f) price += 5;
			return Mathf.Min(price, 15);
		}

		public void Work(float milliseconds)
		{
			if (IsDone) return;
			watch.Reset();
			watch.Start();
			while (left > 0 && Reached.Count < Most)
			{
				List<int> slot = waiting[now % Slots];
				if (slot == null || slot.Count == 0) { ++now; continue; }
				int key = slot[slot.Count - 1];
				slot.RemoveAt(slot.Count - 1);
				--left;
				if (!isSettled.Add(key)) continue;
				Reached.Add(key);
				Cell here = Grid[key];
				foreach (KeyValuePair<int, int> step in steps)
				{
					int other = key + step.Key;
					if (isSettled.Contains(other)) continue;
					Cell cell = Grid[other];
					if (!cell.IsFree || !Grid.IsPassable(here, cell)) continue;
					int total = now + step.Value * Price(cell), known;
					if (cost.TryGetValue(other, out known) && known <= total) continue;
					cost[other] = total;
					from[other] = key;
					Put(other, total);
				}
				if (watch.Elapsed.TotalMilliseconds > milliseconds) return;
			}
			IsDone = true;
		}

		// The way there, with the corners cut where that isn't a worse way
		public List<Cell> PathTo(int key)
		{
			if (!Has(key)) return null;
			List<int> all = new List<int>();
			for (int at = key; ; at = from[at])
			{
				all.Add(at);
				if (at == start || all.Count > Most) break;
			}
			all.Reverse();
			List<Cell> path = new List<Cell> { Grid[all[0]] };
			int here = 0;
			while (here < all.Count - 1)
			{
				int to = here + 1;
				for (int far = Mathf.Min(all.Count - 1, here + 18); far > here + 1; --far)
				{
					bool hasDoor = false;
					for (int i = here; i <= far && !hasDoor; ++i) hasDoor = Grid[all[i]].Door != null;
					if (hasDoor) continue;
					float line = Grid.Straight(Grid[all[here]].At, Grid[all[far]].At);
					if (line < 0 || line > cost[all[far]] - cost[all[here]] + 12) continue;
					to = far;
					break;
				}
				here = to;
				path.Add(Grid[all[here]]);
			}
			return path;
		}
	}
}
