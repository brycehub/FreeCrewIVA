using System.Collections.Generic;
using FreeIva;
using UnityEngine;

namespace FreeCrewIVA
{
	public enum State { Seated, Leaving, Moving, Busy, Returning, Sitting }

	// One kerbal of the crew. For the game they never leave their seat, only their body moves.
	public class Agent
	{
		public readonly ProtoCrewMember Crew;
		public readonly Kerbal Kerbal;
		public readonly InternalSeat Seat;
		public readonly Body Body;
		public readonly Mood Mood;

		public Place Place;
		public State State = State.Seated;
		public Vector3 At, Speed; // the kerbal's middle, in the place's space
		public Quaternion Turn = Quaternion.identity;
		public Doing Doing;
		public float Weight; // 0 in the seat's pose, 1 in ours
		public Flood Flood;
		public float ReadyAt;
		public string Trouble; // why this one stays in the seat
		public string GaveUp; // why the last way somewhere wasn't finished

		List<Cell> path;
		int next;
		float since, wait, stuck, tumble;
		Vector3 leaveFrom, leaveOver, leaveTo, tumbleAxis;
		Quaternion leaveTurn, goalTurn;
		Vector3 flyUp = Vector3.up;
		float poseAt;
		float shovedFor, unseen, polite, closest = float.MaxValue;
		Portrait portrait;
		public static bool Always; // for checks with a camera of their own
		Doing planned;

		public Agent(ProtoCrewMember crew, Kerbal kerbal, InternalSeat seat)
		{
			Crew = crew;
			Kerbal = kerbal;
			Seat = seat;
			Body = new Body(kerbal, crew.gender);
			Mood = new Mood(crew);
			ReadyAt = Time.time + Random.Range(0.5f, 7);
		}

		public string Name { get { return Crew.name.Split(' ')[0]; } }
		public bool IsUp { get { return State != State.Seated; } }
		public bool IsFree { get { return State == State.Busy && Doing != null && Doing.CanInterrupt; } }
		public bool IsStanding { get { return Place != null && Place.Grid != null && Place.Grid.IsStanding; } }
		public bool IsThere { get { return Kerbal != null && Seat != null && Seat.kerbalRef == Kerbal; } }
		public bool IsValid { get { return IsThere && Kerbal.gameObject.activeInHierarchy; } }
		public float HiddenSince = -1; // the game switches cabins off for a moment when the view changes
		public Vector3 HeadAt { get { return Body.HeadAt; } }
		public Vector3 Up { get { return Turn * Vector3.up; } }
		public Vector3 Middle { get { return Place == null ? Kerbal.transform.position + Kerbal.transform.up * Grid.Middle : Place.Out(At); } }

		Vector3 SeatMiddle { get { return Seat.seatTransform.TransformPoint(Seat.kerbalOffset) + Seat.seatTransform.up * Grid.Middle; } }
		// The cell to get up into, and to sit down from
		int SeatDoor(Place place, HashSet<int> not = null, Flood within = null)
		{
			Vector3 up = place.InWay(Seat.seatTransform.up);
			return place.Grid.BySeat(place.In(SeatEyes), place.InWay(Seat.seatTransform.forward), up, place.Grid.IsStanding ? 1.35f : 1.1f, not, within);
		}

		const int Enough = 40; // cells to move about in. With less than that around a spot, there may be a better one to get up into
		readonly HashSet<int> tried = new HashSet<int>();
		Flood widest;

		void ForgetTried() { tried.Clear(); widest = null; }

		// Whether one is clearly the better place to stand up in: more room, and the floor rather than a table
		static bool IsBetter(Flood one, Flood other)
		{
			float rise = 0;
			if (one.Grid.IsStanding) rise = Height(one) - Height(other);
			return one.Reached.Count > other.Reached.Count * (rise < -0.12f ? 0.4f : rise > 0.12f ? 5 : 2);
		}

		static float Height(Flood flood)
		{
			Vector3 at = flood.Grid[flood.Reached[0]].At;
			return Vector3.Dot(at, flood.Grid.Place.UpAt(at));
		}

		public Vector3 SeatEyes { get { return Seat.seatTransform.TransformPoint(Seat.kerbalOffset) + Seat.seatTransform.rotation * Kerbal.eyeInitialPos; } }

		// ---- in and out of the seat ----

		public bool CanLeave(Duty duty, Place place)
		{
			if (!Body.IsUsable) { Trouble = "unknown skeleton"; return false; }
			if (Crew.inactive || Crew.outDueToG) { Trouble = "unconscious"; return false; }
			if (Settings.KeepPilotSeated && Crew.trait == "Pilot") { Trouble = "stays at the controls"; return false; }
			if (duty == Duty.Stand && Vector3.Dot(Seat.seatTransform.up, place.OutWay(place.UpAt(place.In(SeatMiddle)))) < 0.9f) { Trouble = "the cabin isn't upright"; return false; }
			Trouble = null;
			return true;
		}

		// Puts the body somewhere at once, for whoever the player just walked around as
		public void Appear(Place place, Vector3 eyes, Quaternion turn)
		{
			Vector3 up = place.Grid.IsStanding ? place.OutWay(place.UpAt(place.In(eyes))) : turn * Vector3.up;
			if (!place.Grid.IsReady) return;
			int key = place.Grid.Nearest(place.In(eyes - up * 0.23f), 0.6f);
			if (key == 0) return;
			Place = place;
			At = place.Grid[key].At;
			Vector3 ahead = Vector3.ProjectOnPlane(turn * Vector3.forward, up);
			Turn = place.In(Quaternion.LookRotation(ahead.sqrMagnitude > 0.01f ? ahead : turn * Vector3.up, up));
			Speed = Vector3.zero;
			Weight = 1;
			Set(State.Busy);
			GetUp();
			Start(new Rest(Random.Range(2f, 4f)));
		}

		void GetUp()
		{
			if (portrait == null) portrait = new Portrait(this);
			Body.Loosen(true);
			Body.ShowHelmet(false);
			Body.Play(IsStanding ? "idle" : "suspended", IsStanding ? 1 : 0.6f, 0.1f);
		}

		void Set(State state)
		{
			State = state;
			since = 0;
			stuck = 0;
			closest = float.MaxValue;
		}

		// Back into the seat this moment
		public void Snap()
		{
			if (State == State.Seated && Weight == 0) return;
			Quit();
			State = State.Seated;
			Weight = 0;
			Flood = null;
			path = null;
			Body.Restore();
			if (portrait != null) portrait.Home();
			portrait = null;
			if (Kerbal != null && Seat != null && Seat.seatTransform != null && Kerbal.transform.parent == Seat.seatTransform)
			{
				Kerbal.transform.localPosition = Seat.kerbalOffset;
				Kerbal.transform.localRotation = Quaternion.identity;
			}
			ReadyAt = Time.time + Random.Range(1f, 8);
		}

		// Same spot, but the map of the cabin is a new one
		public void Settle(Place place)
		{
			Place = place;
			Flood = null; // whoever is on the way goes on, the way itself is still there
		}

		// Not going there after all
		void Drop()
		{
			Meet meet = planned as Meet;
			planned = null;
			if (meet != null) meet.With.Left(this);
		}

		public void Quit()
		{
			Drop();
			if (Doing == null) return;
			Doing old = Doing;
			Doing = null;
			old.End(this);
			Body.Upper(null);
			Body.Target = null;
			Body.Nod = 0;
			Body.ReachWeight[0] = Body.ReachWeight[1] = 0;
		}

		public void GoHome()
		{
			if (State == State.Seated || State == State.Returning || State == State.Sitting) return;
			Quit();
			path = null;
			Flood = null;
			if (State == State.Leaving && since < 0.6f) { Sit(); return; }
			Set(State.Returning);
		}

		void Sit()
		{
			Body.WantsToDuck = false;
			leaveFrom = At;
			leaveTurn = Turn;
			Set(State.Sitting);
		}

		// ---- what to do ----

		public void Start(Doing doing)
		{
			Quit();
			Body.WantsToDuck = false;
			Doing = doing;
			Set(State.Busy);
			doing.Begin(this);
			if (IsUp && !doing.Facing.HasValue && !doing.TurnsItself && !(doing is Meet)) doing.Facing = ToTheRoom();
		}

		// Not with the nose in the wall: turns to where there's space in front, if there's none now
		Quaternion? ToTheRoom()
		{
			if (Place == null || Place.Grid == null || !Place.Grid.IsReady) return null;
			Vector3 up = IsStanding ? Place.UpAt(At) : Up, head = At + up * 0.2f;
			float[] turns = { 0, 40, -40, 80, -80, 125, -125, 180 };
			foreach (float turn in turns)
			{
				Quaternion way = Quaternion.AngleAxis(turn, up) * Turn;
				if (!Place.Solids.HasBetween(head, head + way * Vector3.forward * 0.5f, 0, 0) && !Place.Solids.HasBall(head + way * Vector3.forward * 0.26f, 0.12f)) return turn == 0 ? (Quaternion?)null : way;
			}
			return null;
		}

		// Drops everything for this, and goes there first if it's somewhere else
		public bool Go(Doing doing)
		{
			if (Flood == null || !Flood.IsDone) return false;
			if (doing.Spot == 0) { Start(doing); return true; }
			List<Cell> way = Flood.PathTo(doing.Spot);
			if (way == null) return false;
			Quit();
			planned = doing;
			path = way;
			next = 0; // to the first point as well: in a narrow aisle a few centimetres matter
			Flood = null; // starts at the old spot, a new one is made on arrival
			Set(State.Moving);
			return true;
		}

		// After the furniture has changed: is the rest of the way still free?
		public void CheckWay()
		{
			Flood = null;
			if (path == null || Place == null || State != State.Moving) return;
			Vector3 from = At;
			for (int i = next; i < path.Count; ++i)
			{
				if (path[i].Door == null && Place.Grid.Straight(from, path[i].At) < 0) { Start(new Rest(0.5f)); return; }
				from = path[i].At;
			}
		}

		public Doing Planned { get { return planned; } }

		public bool IsWith(Agent other)
		{
			Meet meet = (planned ?? Doing) as Meet;
			return meet != null && meet.With.Who.Contains(other);
		}

		void Think()
		{
			if (Flood == null) { Flood = NewFlood(); return; }
			if (!Flood.IsDone) return;
			Doing doing = Crew_.Choose(this);
			if (State != State.Busy || Doing != null) return; // with somebody else, or back to the seat
			if (doing == null || !Go(doing)) Start(new Rest(Random.Range(3f, 7f)));
		}

		static Crew Crew_ { get { return FreeCrewIVA.Crew.Instance; } }

		Flood NewFlood()
		{
			if (!Place.Grid.IsReady) return null;
			int here = Place.Grid.Nearest(At, 0.5f);
			if (here == 0) here = Place.Grid.Nearest(At, 1.2f, false);
			return here == 0 ? null : new Flood(Place.Grid, here, Crew_.Standing(this, Place));
		}

		// ---- every frame ----

		public void Tick(Ship ship, Duty duty, Place place, float dt)
		{
			since += dt;
			switch (State)
			{
				case State.Seated: Wait(duty, place); break;
				case State.Leaving: Leave(duty); break;
				case State.Moving: Move(ship, duty, dt); break;
				case State.Busy: Work(ship, duty, dt); break;
				case State.Returning: Return(ship, duty, dt); break;
				case State.Sitting: SitDown(); break;
			}
			if (State == State.Seated)
			{
				if (Doing != null) { Doing.Tick(this, dt); if (Doing != null && Doing.IsOver) Quit(); }
				if (Body.IsUsable && (Doing != null || Body.Target.HasValue || Body.IsSettling || Body.Mouth > 0 || Weight > 0)) Body.Apply(0, dt);
				return;
			}
			Show();
			unseen += dt;
			if (!Always && !Body.IsVisible && Weight >= 1 && unseen < 0.12f) return; // nobody's looking, now and then is enough
			Body.Apply(Weight, Mathf.Min(unseen, 0.3f));
			if (portrait != null) portrait.Follow(unseen);
			unseen = 0;
		}

		void Show()
		{
			Quaternion turn = Place.Out(Turn);
			Vector3 middle = Place.Out(At);
			Kerbal.transform.SetPositionAndRotation(middle - turn * Vector3.up * Grid.Middle * Kerbal.transform.lossyScale.y, turn);
		}

		void Wait(Duty duty, Place place)
		{
			if (duty == Duty.Strapped || place == null || place.Grid == null || !place.Grid.IsReady || Time.time < ReadyAt || (Doing != null && !Doing.CanInterrupt)) return;
			if (!CanLeave(duty, place)) { ReadyAt = Time.time + 5; return; }
			if (Flood == null || Flood.Grid != place.Grid)
			{
				// FreeIva lets the player out at the seat's eyes too, so there is always some room there
				if (widest != null && widest.Grid != place.Grid) ForgetTried();
				int start = SeatDoor(place, tried);
				if (start != 0) { Flood = new Flood(place.Grid, start, Crew_.Standing(this, place)); return; }
				if (widest == null) { Trouble = "no room to get out"; ForgetTried(); ReadyAt = Time.time + 20; return; }
				if (widest.Reached.Count < 6) { Trouble = "no room to move"; ForgetTried(); ReadyAt = Time.time + 30; return; }
				Flood = widest; // a small cabin, that's all there is
			}
			if (!Flood.IsDone && Flood.Reached.Count < Enough) return; // enough to get up, the rest can wait
			if (Flood.Reached.Count < Enough && Flood != widest)
			{
				// a dead end, like the top of a table: look for a better spot, and take this one only if there is none
				if (widest == null || IsBetter(Flood, widest)) widest = Flood;
				tried.UnionWith(Flood.Reached);
				Flood = null;
				return;
			}
			if (Body.Prepare(duty == Duty.Stand ? "idle" : "suspended") || (duty == Duty.Stand && Body.Prepare("wkC_forward"))) return;
			Quit();
			Place = place;
			int first = Flood.Reached[0];
			if (Crew_.IsTaken(place, place.Grid[first].At, this, 0.4f, true)) { ReadyAt = Time.time + Random.Range(1f, 3); return; } // somebody is standing there
			leaveFrom = place.In(SeatMiddle);
			leaveTurn = place.In(Seat.seatTransform.rotation);
			leaveTo = place.Grid[first].At;
			Vector3 up = place.InWay(Seat.seatTransform.up), ahead = place.InWay(Seat.seatTransform.forward);
			leaveOver = Over(leaveFrom, leaveTo, up);
			At = leaveFrom;
			Turn = leaveTurn;
			Speed = Vector3.zero;
			Vector3 newUp = place.Grid.IsStanding ? place.UpAt(leaveTo) : up;
			Vector3 face = Vector3.ProjectOnPlane(leaveTo - leaveFrom, newUp);
			if (face.sqrMagnitude < 0.01f) face = Vector3.ProjectOnPlane(ahead, newUp);
			goalTurn = Quaternion.LookRotation(face, newUp);
			ForgetTried();
			if (!place.Grid.IsStanding && place.Grid.Bumps(leaveTo, newUp) > 0)
				foreach (float roll in new[] { 45f, -45, 90, -90, 135, -135, 180 })
				{
					Quaternion rolled = goalTurn * Quaternion.Euler(0, 0, roll);
					if (place.Grid.Bumps(leaveTo, rolled * Vector3.up) > 0) continue;
					goalTurn = rolled;
					break;
				}
			Set(State.Leaving);
			GetUp();
		}

		// Up first, then across and down: over the armrest, not through it
		static Vector3 Over(Vector3 seat, Vector3 beside, Vector3 up)
		{
			Vector3 way = beside - seat;
			float rise = Vector3.Dot(way, up);
			return seat + (way - up * rise) * 0.7f + up * (Mathf.Max(0, rise) + 0.22f);
		}

		void Leave(Duty duty)
		{
			float time = Mathf.Clamp01(since / 1.7f), part = Mathf.SmoothStep(0, 1, time);
			At = Vector3.Lerp(Vector3.Lerp(leaveFrom, leaveOver, part), Vector3.Lerp(leaveOver, leaveTo, part), part);
			Turn = Quaternion.Slerp(leaveTurn, goalTurn, part);
			Weight = Mathf.SmoothStep(0, 1, time * 1.3f);
			if (time < 1) return;
			Weight = 1;
			Flood = null;
			Start(new Rest(Random.Range(0.3f, 1.5f)));
		}

		void SitDown()
		{
			float time = Mathf.Clamp01(since / 1.4f), part = Mathf.SmoothStep(0, 1, time);
			Vector3 to = Place.In(SeatMiddle), over = Over(to, leaveFrom, Place.InWay(Seat.seatTransform.up));
			At = Vector3.Lerp(Vector3.Lerp(leaveFrom, over, part), Vector3.Lerp(over, to, part), part);
			Turn = Quaternion.Slerp(leaveTurn, Place.In(Seat.seatTransform.rotation), part);
			Weight = 1 - Mathf.SmoothStep(0, 1, time);
			if (time < 1) return;
			Snap();
		}

		void Work(Ship ship, Duty duty, float dt)
		{
			if (Doing == null) { Think(); }
			else
			{
				Doing.Tick(this, dt);
				if (State != State.Busy) return;
				if (Doing != null && Doing.IsOver) { Quit(); Flood = null; }
				else if (Flood == null && since > 0.25f && Doing != null && Doing.CanInterrupt) Flood = NewFlood(); // knows its way around, in case somebody comes over
			}
			Drift(ship, dt, Vector3.zero, Doing == null || !Doing.HoldsStill);
			if (Doing != null && Doing.Facing.HasValue) TurnTo(Doing.Facing.Value, dt, 2.2f);
			else if (Doing == null || !Doing.TurnsItself) Straighten(dt);
			if (IsStanding && !Body.Playing.StartsWith("idle") && (Doing == null || !Doing.HasOwnMoves)) Body.Play("idle");
		}

		void Straighten(float dt)
		{
			if (!IsStanding) return;
			Vector3 up = Place.UpAt(At);
			TurnTo(Quaternion.FromToRotation(Turn * Vector3.up, up) * Turn, dt, 3);
		}

		public void TurnTo(Quaternion to, float dt, float speed) { Turn = Quaternion.Slerp(Turn, to, 1 - Mathf.Exp(-dt * speed)); }

		void Move(Ship ship, Duty duty, float dt)
		{
			if (!Follow(ship, dt, !IsStanding ? 0.42f : GravityHere < 3.5f ? 0.45f : 0.56f)) return; // as fast as the feet go in the animation
			Body.WantsToDuck = false;
			Doing doing = planned;
			planned = null;
			if (doing == null) { Start(new Rest(1)); return; }
			Start(doing);
		}

		void Return(Ship ship, Duty duty, float dt)
		{
			bool isUrgent = ship.Push > 0.6f;
			if (path == null)
			{
				Grid grid = Place.Grid;
				if (Flood == null || Flood.Grid != grid) { Flood = NewFlood(); if (Flood == null) { Drift(ship, dt, Vector3.zero, true); if (since > 1) Sit(); return; } }
				if (!Flood.IsDone) { Flood.Work(1.5f); Drift(ship, dt, Vector3.zero, true); return; }
				int seat = SeatDoor(Place, null, Flood);
				path = seat == 0 ? null : Flood.PathTo(seat);
				if (path == null) { Sit(); return; }
				next = 0;
			}
			// thrown about by the engines: it takes a while to climb back, but nobody hangs on the wall for the whole burn
			if (Follow(ship, dt, isUrgent ? 0.85f : 0.65f) || since > (isUrgent ? 9 : 25)) Sit();
		}

		// Along the path. True when there.
		bool Follow(Ship ship, float dt, float speed)
		{
			if (path == null || next >= path.Count) return true;
			Cell to = path[next];
			for (int i = next; i < Mathf.Min(next + 3, path.Count); ++i) if (path[i].Door != null && Vector3.Distance(path[i].At, At) < 0.75f && !Pass(path[i].Door)) { Drift(ship, dt, Vector3.zero, true); Walk(0); return false; }
			Vector3 way = to.At - At;
			float left = way.magnitude;
			bool isLast = next == path.Count - 1;
			bool isTight = !to.IsRoomy || (next > 0 && !path[next - 1].IsRoomy);
			float near = isTight ? (IsStanding ? 0.02f : 0.06f) : isLast ? 0.05f : 0.09f;
			if (left < near || (!isLast && !isTight && Vector3.Dot(way, path[next + 1].At - to.At) < 0 && left < 0.2f)) { ++next; stuck = 0; closest = float.MaxValue; return next >= path.Count; }
			float total = left;
			for (int i = next + 1; i < path.Count; ++i) total += Vector3.Distance(path[i - 1].At, path[i].At);
			float pace = speed * Mathf.Clamp(total / 0.35f, 0.25f, 1) * (isTight && !IsStanding ? 0.7f : 1);
			if (left < closest - 0.02f) { closest = left; stuck = 0; } // getting closer isn't being stuck, however long the way
			stuck += dt;
			if (stuck > 1 && isLast && left < 0.16f) { ++next; return true; } // close enough
			if (stuck > 3) { GaveUp = "stuck " + left.ToString("0.00") + " before point " + next + " of " + path.Count; path = null; Flood = null; stuck = 0; if (State == State.Moving) Start(new Rest(1)); return false; }

			bool isOver;
			if (IsStanding)
			{
				Vector3 up = Place.UpAt(At), flat = Vector3.ProjectOnPlane(way, up);
				if (flat.sqrMagnitude > 0.0004f)
				{
					Quaternion ahead = Quaternion.LookRotation(flat, up);
					Turn = Quaternion.RotateTowards(Turn, ahead, 260 * dt);
					pace *= Mathf.Clamp01(1.3f - Quaternion.Angle(Turn, ahead) / 70);
				}
				if (Waits(flat.normalized, dt, out isOver)) { if (isOver) return false; pace = 0; }
				Body.WantsToDuck = false; // from a step before the low part until a step after it, the head is ahead of the feet
				for (float ahead2 = 0; ahead2 < 0.5f; ahead2 += 0.12f) Body.WantsToDuck |= Place.Grid[Grid.KeyAt(At + flat.normalized * ahead2)].IsLow;
				At = Vector3.MoveTowards(At, to.At, pace * dt);
				Stand(dt);
				Walk(pace);
				return false;
			}

			Vector3 direction = way / left;
			if (State != State.Returning && Waits(direction, dt, out isOver)) { if (isOver) return false; pace = 0; }
			// a long way is flown head first, a short one just sideways, and always the way the whole body fits
			Vector3 ownUp = Place.InWay(Seat.seatTransform.up);
			float lean = Mathf.Clamp01((total - 0.45f) / 0.8f) * 0.85f;
			if (Time.time > poseAt)
			{
				poseAt = Time.time + 0.2f;
				Vector3 soon = At + direction * Mathf.Min(left, 0.3f);
				int least = int.MaxValue;
				Vector3 across = Vector3.Cross(ownUp, direction).normalized, level = Vector3.Cross(ownUp, across).normalized;
				Vector3[] ways = { Vector3.Slerp(ownUp, direction, lean), direction, ownUp, Vector3.Slerp(ownUp, direction, 0.5f), level, -level, across, -across, -direction, -ownUp };
				for (int i = 0; i < ways.Length && least > 0; ++i)
				{
					if (ways[i].sqrMagnitude < 0.5f) continue;
					int bumps = (Place.Grid.Bumps(At, ways[i].normalized) + Place.Grid.Bumps(soon, ways[i].normalized) * 2) * 4 + (i == 0 ? 0 : 1) + (Vector3.Angle(ways[i], flyUp) > 60 ? 1 : 0);
					if (bumps < 4) bumps = 0;
					if (bumps >= least) continue;
					least = bumps;
					flyUp = ways[i].normalized;
				}
			}
			// first turn, then go through
			if (Vector3.Angle(Turn * Vector3.up, flyUp) > 12 && Place.Grid.Bumps(At + direction * Mathf.Min(left, 0.15f), Turn * Vector3.up) > 0) pace *= 0.15f;
			Drift(ship, dt, direction * pace, true);
			Vector3 front = Vector3.Slerp(direction, -ownUp, Mathf.Abs(Vector3.Dot(flyUp, direction)));
			front = Vector3.ProjectOnPlane(front, flyUp);
			if (front.sqrMagnitude < 0.02f) front = Vector3.ProjectOnPlane(Turn * Vector3.forward, flyUp);
			if (front.sqrMagnitude < 0.001f) front = Vector3.ProjectOnPlane(Place.InWay(Seat.seatTransform.forward), flyUp);
			TurnTo(Quaternion.LookRotation(front, flyUp), dt, 3);
			Body.Play("suspended", 0.8f);
			Body.Target = Place.Out(to.At + direction * 0.6f);
			return false;
		}

		// No going through each other: wait a moment, ask for room, and if two meet head-on, one of them backs out
		bool Waits(Vector3 way, float dt, out bool isOver)
		{
			isOver = false;
			Agent other = Crew_.Ahead(this, way);
			if (other == null) { polite = Mathf.Max(0, polite - dt * 0.5f); return false; }
			if (polite > 5) return false;
			polite += dt;
			if (State == State.Moving && other.State == State.Moving && polite > 0.4f && Crew_.Agents.IndexOf(this) < Crew_.Agents.IndexOf(other) && other.IsComing(At))
			{
				Start(new Rest(6)); // finds out where to in a moment
				isOver = true;
				return true;
			}
			stuck -= dt;
			other.MakeWay(this);
			Body.Target = other.HeadAt;
			return true;
		}

		bool IsComing(Vector3 at) { return path != null && next < path.Count && Vector3.Dot(path[next].At - At, at - At) > 0; }

		void Walk(float pace)
		{
			if (!IsStanding) return;
			if (pace < 0.06f) { Body.Play("idle"); return; }
			bool isLight = GravityHere < 3.5f && Body.Has("wkC_loG_forward");
			if (isLight) Body.Play("wkC_loG_forward", Mathf.Clamp(pace / 0.29f, 0.6f, 1.7f), 0.25f);
			else Body.Play("wkC_forward", Mathf.Clamp(pace / 0.56f, 0.5f, 1.7f), 0.25f);
			if (polite <= 0) Body.Target = null;
		}

		public float GravityHere { get { return Place.Ring != null ? Place.GravityAt(At) : Crew_.Ship.Gravity; } }

		// Feet on the floor, whatever the floor does
		void Stand(float dt)
		{
			Vector3 up = Place.OutWay(Place.UpAt(At)), middle = Place.Out(At);
			RaycastHit floor;
			if (!Place.FindFloor(middle, -up, Grid.Middle + 0.2f, out floor)) return;
			Vector3 at = Place.In(floor.point + up * Grid.Middle);
			At = Vector3.Lerp(At, at, 1 - Mathf.Exp(-dt * 12));
		}

		// A closed door on the way: open it and wait. True when it's open.
		bool Pass(FreeIvaHatch door)
		{
			if (door == null || door.IsOpen) { foreach (Cell cell in path) if (cell.Door == door) cell.Door = null; Place.Grid.Forget(); return true; }
			Body.Target = door.transform.position;
			wait += Time.deltaTime;
			Body.Reach[1] = door.transform.position;
			Body.ReachWeight[1] = Mathf.Clamp01(Mathf.Sin(Mathf.Clamp01(wait) * Mathf.PI));
			if (wait < 0.5f) return false;
			if (!door.DesiredOpen) door.SetDesiredOpen(true);
			if (door.ConnectedHatch != null && !door.ConnectedHatch.DesiredOpen) door.ConnectedHatch.SetDesiredOpen(true);
			if (wait > 6) { GaveUp = "door"; wait = 0; path = null; Flood = null; if (State == State.Moving) Start(new Rest(1)); }
			if (!door.IsOpen) return false;
			wait = 0;
			Body.ReachWeight[1] = 0;
			return false;
		}

		// ---- weightless ----

		// The ship's push moves whoever isn't holding on. Walls stop them.
		void Drift(Ship ship, float dt, Vector3 wanted, bool isLoose)
		{
			if (IsStanding) { Speed = Vector3.zero; Stand(dt); return; }
			if (dt <= 0) return;
			Vector3 push = Place.InWay(ship.Felt);
			float grip = State == State.Returning ? 1.2f + since * 0.9f : 0.9f;
			Speed += push * dt * (isLoose ? 1 : 0.4f);
			Speed = Vector3.MoveTowards(Speed, wanted + Crew_.Space(this) * 0.25f, grip * dt);
			Vector3 step = Speed * dt;
			float length = step.magnitude;
			if (length < 1e-6f) return;
			RaycastHit hit;
			float hard = push.magnitude;
			if (hard > 0.8f || Speed.magnitude > 0.9f)
			{
				tumble = Mathf.Min(200, tumble + hard * 25 * dt);
				if (tumbleAxis == Vector3.zero) tumbleAxis = Random.onUnitSphere;
			}
			else { tumble = Mathf.MoveTowards(tumble, 0, dt * 120); if (tumble == 0) tumbleAxis = Vector3.zero; }
			// along a planned path only the ship's push can take them into a wall
			if ((wanted == Vector3.zero || hard > 0.3f) && Place.Bump(Place.Out(At), 0.14f, Place.OutWay(step / length), length + 0.03f, out hit))
			{
				Vector3 normal = Place.InWay(hit.normal);
				float into = Vector3.Dot(Speed, normal);
				if (into < 0) Speed -= normal * into * 1.25f;
				At += step / length * Mathf.Max(0, Mathf.Min(length, hit.distance - 0.03f));
				tumble *= 0.6f;
			}
			else At += step;
			if (tumble > 1) Turn = Quaternion.AngleAxis(tumble * dt, tumbleAxis) * Turn;
		}

		// Somebody wants to pass: to the nearest spot that isn't on their way
		void MakeWay(Agent other)
		{
			if (State != State.Busy || Doing == null || !Doing.CanInterrupt || Flood == null || !Flood.IsDone || other.path == null) return;
			foreach (int key in Flood.Reached)
			{
				Cell cell = Place.Grid[key];
				if (!cell.IsFree || cell.IsLow || cell.Door != null || Vector3.Distance(cell.At, other.At) < 0.45f) continue;
				bool isOnTheWay = false;
				Vector3 from = other.At;
				for (int i = other.next; i < other.path.Count && !isOnTheWay; ++i)
				{
					Vector3 to = other.path[i].At, line = to - from;
					float along = line.sqrMagnitude < 1e-6f ? 0 : Mathf.Clamp01(Vector3.Dot(cell.At - from, line) / line.sqrMagnitude);
					isOnTheWay = Vector3.Distance(cell.At, from + line * along) < 0.4f;
					from = to;
				}
				if (isOnTheWay || Crew_.IsTaken(Place, cell.At, this, 0.38f)) continue;
				Go(new Rest(Random.Range(1.5f, 3)) { Spot = key });
				return;
			}
		}

		// The player bumps into someone
		public void Shove(Vector3 way, float dt)
		{
			if (Place == null || State == State.Seated || State == State.Sitting || State == State.Leaving) return;
			shovedFor += dt;
			if (!IsStanding) { Speed += Place.InWay(way) * 2.5f * dt; return; }
			if (shovedFor < 0.25f || State != State.Busy || Flood == null || !Flood.IsDone) return;
			shovedFor = 0;
			Vector3 at = At, side = Place.InWay(way);
			foreach (int key in Flood.Reached) // one step out of the way
			{
				if (Place.Grid[key].IsLow) continue;
				Vector3 to = Place.Grid[key].At - at;
				if (to.magnitude < 0.4f || Vector3.Dot(to.normalized, side) < -0.3f || Crew_.IsTaken(Place, at + to, this, 0.4f)) continue;
				Rest rest = new Rest(Random.Range(2f, 4f)) { Spot = key };
				Go(rest);
				return;
			}
		}
	}
}
