using System.Collections.Generic;
using System.Linq;
using FreeIva;
using UnityEngine;

namespace FreeCrewIVA
{
	// Everybody aboard the ship the player flies
	[KSPAddon(KSPAddon.Startup.Flight, false)]
	public class Crew : MonoBehaviour
	{
		public static Crew Instance;

		public readonly Ship Ship = new Ship();
		public readonly List<Agent> Agents = new List<Agent>();
		public readonly List<Place> Places = new List<Place>();
		public readonly Meetings Meetings = new Meetings();

		Vessel vessel;
		float refreshAt, forgetAt, holdUntil;
		string known = "";
		Duty duty = Duty.Strapped;
		Vector3 floorDown = Vector3.down;

		// the player goes on as somebody who's floating around, right there
		Kerbal takeOver;
		Vector3 takeAt;
		Quaternion takeTurn;
		float takeUntil;
		ProtoCrewMember playerWas;
		Vector3 playerAt;
		Quaternion playerTurn;
		float playerTime = -9;

		void Start()
		{
			Settings.Load();
			if (!Settings.Enabled) { Destroy(this); return; }
			Instance = this;
			GameEvents.onVesselChange.Add(OnShipChange);
			GameEvents.onVesselWasModified.Add(OnShipModified);
			GameEvents.onCrewOnEva.Add(OnEva);
			GameEvents.onGameSceneLoadRequested.Add(OnSceneChange);
		}

		void OnDestroy()
		{
			if (Instance != this) return;
			Everyone(agent => agent.Snap());
			Instance = null;
			GameEvents.onVesselChange.Remove(OnShipChange);
			GameEvents.onVesselWasModified.Remove(OnShipModified);
			GameEvents.onCrewOnEva.Remove(OnEva);
			GameEvents.onGameSceneLoadRequested.Remove(OnSceneChange);
		}

		void Everyone(System.Action<Agent> what)
		{
			foreach (Agent agent in Agents.ToArray())
			{
				if (!agent.IsValid) continue;
				what(agent);
			}
		}

		// The game is about to rebuild cabins: everyone back where it expects them, and a moment of peace
		public void Reset(float seconds)
		{
			Meetings.Stop();
			foreach (Agent agent in Agents) if (agent.Kerbal != null && agent.Seat != null) agent.Snap();
			Agents.Clear();
			Places.Clear();
			known = "";
			holdUntil = Time.time + seconds;
		}

		void OnShipChange(Vessel ship) { Reset(2); }
		void OnShipModified(Vessel ship) // staging, docking, building: look at the cabins again. Whoever the game made anew starts in the seat.
		{
			if (ship != vessel) return;
			known = "";
			refreshAt = 0;
		}
		void OnEva(GameEvents.FromToAction<Part, Part> parts) { Reset(1); }
		void OnSceneChange(GameScenes scene) { Reset(5); }

		static bool IsInside
		{
			get
			{
				CameraManager.CameraMode mode = CameraManager.Instance == null ? CameraManager.CameraMode.Flight : CameraManager.Instance.currentCameraMode;
				return mode == CameraManager.CameraMode.IVA || mode == CameraManager.CameraMode.Internal;
			}
		}

		public static bool IsPlayer(Kerbal kerbal) { return IsInside && CameraManager.Instance.IVACameraActiveKerbal == kerbal; }

		void FixedUpdate()
		{
			vessel = FlightGlobals.ActiveVessel;
			if (vessel != null) Ship.Tick(vessel, Time.fixedDeltaTime);
		}

		void Update()
		{
			if (takeOver != null) TakeOver();
		}

		void LateUpdate()
		{
			float dt = Time.deltaTime;
			if (vessel == null || dt <= 0 || FreeIva.FreeIva.Paused) return;
			if (Time.time < holdUntil) return;
			if (Time.time > refreshAt) { refreshAt = Time.time + 0.5f; Refresh(); }

			if (Ship.Duty != duty) ChangeDuty();
			float budget = IsInside ? 1.8f : 0.8f;
			bool isMapping = false;
			foreach (Place place in Places)
			{
				if (place.Grid.IsReady && place.NewSolids == null) continue;
				if (place.Grid.Work(IsInside ? 2.5f : 1.5f)) foreach (Agent agent in Agents) if (agent.Place == place && agent.IsUp) agent.CheckWay();
				isMapping = true;
				break;
			}
			if (!isMapping) foreach (Place place in Places) if (!Things.FindNext(place)) break;
			foreach (Agent agent in Agents) // one at a time is enough
				if (agent.Flood != null && !agent.Flood.IsDone) { agent.Flood.Work(budget); break; }

			for (int i = Agents.Count - 1; i >= 0; --i)
			{
				Agent agent = Agents[i];
				if (agent.IsThere && !agent.IsValid)
				{
					if (agent.HiddenSince < 0) agent.HiddenSince = Time.time;
					if (Time.time - agent.HiddenSince < 2) continue;
				}
				else agent.HiddenSince = -1;
				if (!agent.IsValid) { Meetings.Forget(agent); if (agent.Kerbal != null && agent.Seat != null) agent.Snap(); Agents.RemoveAt(i); continue; }
				if (IsPlayer(agent.Kerbal)) { if (agent.IsUp) agent.Snap(); else if (agent.Doing != null) agent.Quit(); agent.ReadyAt = Time.time + 2; continue; }
				Place place = agent.IsUp ? agent.Place : PlaceOf(agent.Seat.internalModel);
				if (agent.IsUp && (place == null || place.IsGone || !Places.Contains(place))) { Move(agent); place = agent.Place; }
				if (place == null) continue;
				if (playerWas == agent.Crew && !agent.IsUp && DutyIn(place) != Duty.Strapped && Time.time - playerTime < 0.7f && place.Grid != null) { playerWas = null; agent.Appear(place, playerAt, playerTurn); }
				Duty now = DutyIn(place);
				if (now == Duty.Strapped) agent.GoHome();
				try { agent.Tick(Ship, now, place, dt); }
				catch (System.Exception error) // one kerbal in trouble sits down, the others go on
				{
					Debug.LogError("[FreeCrewIVA] " + agent.Crew.name + " had to sit down: " + error);
					Meetings.Forget(agent);
					agent.Snap();
					agent.ReadyAt = Time.time + 120;
				}
			}
			PlayerPushes(dt);
			Meetings.Tick(dt);
		}

		// A spinning ring has gravity of its own. When the ship is under way, that doesn't help anybody.
		public Duty DutyIn(Place place)
		{
			if (place.Ring == null || duty == Duty.Strapped) return duty;
			return place.IsGone || place.RingGravity < 0.3f ? Duty.Strapped : Duty.Stand; // still speeding up, or stopping
		}

		void ChangeDuty()
		{
			Duty before = duty;
			duty = Ship.Duty;
			if (duty == Duty.Strapped)
			{
				Meetings.Stop();
				Everyone(agent => agent.GoHome());
				return;
			}
			if (before != Duty.Strapped) { Everyone(agent => agent.Snap()); }
			Build(duty.ToString());
			Everyone(agent => { if (!agent.IsUp) agent.ReadyAt = Time.time + Random.Range(0.3f, 7); });
		}

		// ---- who and where ----

		void Refresh()
		{
			string now = "";
			foreach (Part part in vessel.parts)
			{
				InternalModel cabin = part.internalModel;
				if (cabin == null || !cabin.gameObject.activeInHierarchy) continue;
				InternalModuleFreeIva module = InternalModuleFreeIva.GetForModel(cabin);
				if (module == null) continue;
				now += "|" + cabin.GetInstanceID() + (IsSpinning(module) ? "s" : "");
				if (part.Modules.Contains("DeepFreezer")) continue; // they're not getting out of there by themselves
				foreach (ProtoCrewMember crew in part.protoModuleCrew)
				{
					Kerbal kerbal = crew.KerbalRef;
					InternalSeat seat = crew.seat;
					if (kerbal == null || seat == null || seat.kerbalRef != kerbal || seat.seatTransform == null || !kerbal.gameObject.activeInHierarchy) continue;
					if (Agents.Any(agent => agent.Kerbal == kerbal && agent.Seat == seat)) continue;
					Agents.Add(new Agent(crew, kerbal, seat));
				}
			}
			bool hasTipped = duty == Duty.Stand && Vector3.Angle(floorDown, Ship.Down) > 4;
			if (now == known) changing = null;
			else if (now != changing) { changing = now; changingSince = Time.time; }
			// cabins that are gone for a moment only are no reason to start over
			if (hasTipped || (now != known && (known == "" || Places.Count == 0 || Time.time - changingSince > 1)))
			{
				string before = known;
				known = now;
				changing = null;
				Build(hasTipped ? "tipped" : before == "" ? "ship changed" : "cabins changed");
			}
			else if (now == known && Places.Count > 0) CheckFurniture();
			if (now != known) return;
			if (Time.time > forgetAt)
			{
				forgetAt = Time.time + 20;
				foreach (Place place in Places) if (place.Grid.IsReady && place.NewSolids == null) place.Grid.Forget(); // doors can move
			}
		}

		int looked;
		string changing;
		float changingSince;

		// One cabin at a time: was something built, moved or taken away?
		void CheckFurniture()
		{
			Place place = Places[looked++ % Places.Count];
			if (!place.Grid.IsReady || place.NewSolids != null || !Solids.HasChanged(place, looked / Places.Count)) return;
			Why = Time.time.ToString("0") + " furniture changed; " + Why;
			place.NewSolids = new Solids(place);
			place.Stuff.Clear();
			place.Searched = 0;
		}

		static bool IsSpinning(InternalModuleFreeIva module) { return module.Centrifuge != null && Mathf.Abs(module.Centrifuge.CurrentSpinRate) > 0.5f && module.Centrifuge.IVARotationRoot != null
			&& module.Centrifuge.IVARotationRoot.IsChildOf(module.internalModel.transform); } // the core in the middle stands still

		public string Why = ""; // the last few reasons for a new map

		void Build(string reason)
		{
			Why = Time.time.ToString("0") + " " + reason + "; " + (Why.Length > 300 ? Why.Substring(0, 300) : Why);
			Places.Clear();
			floorDown = Ship.Down;
			forgetAt = Time.time + 20;
			Place still = null;
			foreach (Part part in vessel.parts)
			{
				for (InternalModuleFreeIva module = InternalModuleFreeIva.GetForModel(part.internalModel); module != null; module = InternalModuleFreeIva.GetForModel(module.SecondaryInternalModel))
				{
					if (!module.gameObject.activeInHierarchy) continue;
					bool isSpinning = IsSpinning(module);
					if (isSpinning || still == null || !Settings.VisitOtherCabins)
					{
						Place place = new Place(isSpinning ? module.Centrifuge : null) { Down = Ship.Down };
						Places.Add(place);
						if (!isSpinning) still = place;
						place.Cabins.Add(module.internalModel);
					}
					else still.Cabins.Add(module.internalModel);
				}
			}
			foreach (Place place in Places)
			{
				place.Grid = new Grid(place, duty == Duty.Stand || place.Ring != null);
				place.Solids = new Solids(place);
				place.FindDoorways();
			}
			Everyone(agent => { agent.Flood = null; });
		}

		public Place PlaceOf(InternalModel cabin) { return Places.FirstOrDefault(place => place.Has(cabin)); }

		// The place was made anew while somebody was up
		void Move(Agent agent)
		{
			// the same kind of place, and it has to be where the kerbal is: a cabin may have started to spin
			Vector3 at = agent.Kerbal.transform.position + agent.Kerbal.transform.up * Grid.Middle;
			Place now = Places.FirstOrDefault(place => place.Ring == (agent.Place == null ? null : agent.Place.Ring) && place.Cabins.Any(cabin => cabin != null && place.Grid.IsIn(cabin, at)));
			if (now == null || now.Grid.IsStanding != (agent.Place != null && agent.Place.Grid.IsStanding)) { agent.Snap(); return; }
			agent.Settle(now);
		}

		public bool IsUp(ProtoCrewMember crew) { return Agents.Any(agent => agent.Crew == crew && agent.IsUp); }

		// Where the others are who aren't on their way somewhere
		public IEnumerable<Vector3> Standing(Agent except, Place place)
		{
			foreach (Agent other in Agents) if (other != except && other.Place == place && (other.State == State.Busy || other.State == State.Leaving)) yield return other.At;
		}

		// Somebody right in front, close enough to bump into
		public Agent Ahead(Agent agent, Vector3 way)
		{
			foreach (Agent other in Agents)
			{
				if (other == agent || !other.IsUp || other.Place != agent.Place || agent.IsWith(other)) continue;
				Vector3 gap = other.At - agent.At;
				float distance = gap.magnitude;
				if (distance > 0.42f || distance < 0.01f || Vector3.Dot(gap / distance, way) < 0.55f) continue;
				return other;
			}
			return null;
		}

		// people: only who is there now, not where somebody is going
		public bool IsTaken(Place place, Vector3 at, Agent except, float distance, bool people = false)
		{
			if (IsInside && InternalCamera.Instance != null) // right in the player's face is no good place either
			{
				Transform eyes = InternalCamera.Instance.transform;
				Vector3 way = place.Out(at) - eyes.position;
				if (way.magnitude < (Vector3.Angle(way, eyes.forward) < 50 ? 0.85f : 0.55f)) return true;
			}
			foreach (Agent other in Agents)
			{
				if (other == except || other.Place != place || !other.IsUp) continue;
				if (Vector3.Distance(other.At, at) < distance) return true;
				if (!people && other.Planned != null && other.Planned.Spot != 0 && Vector3.Distance(place.Grid[other.Planned.Spot].At, at) < distance) return true;
			}
			return false;
		}

		// Keeps floating kerbals from drifting into each other
		public Vector3 Space(Agent agent)
		{
			Vector3 away = Vector3.zero;
			foreach (Agent other in Agents)
			{
				if (other == agent || !other.IsUp || other.Place != agent.Place || agent.IsWith(other)) continue;
				Vector3 gap = agent.At - other.At;
				float distance = gap.magnitude;
				if (distance > 0.55f || distance < 0.001f) continue;
				away += gap / distance * (0.55f - distance) / 0.55f;
			}
			return away;
		}

		public Vector3? SomeoneNear(Agent agent)
		{
			if (IsInside && InternalCamera.Instance != null && Vector3.Distance(InternalCamera.Instance.transform.position, agent.HeadAt) < 1.8f && Random.value < 0.5f) return InternalCamera.Instance.transform.position;
			List<Agent> near = Agents.Where(other => other != agent && other.IsValid && other.Body.IsUsable && Vector3.Distance(other.HeadAt, agent.HeadAt) < 2.5f).ToList();
			return near.Count == 0 ? (Vector3?)null : near[Random.Range(0, near.Count)].HeadAt;
		}

		// ---- what to do next ----

		public Doing Choose(Agent agent)
		{
			bool isFloating = !agent.IsStanding;
			if (agent.Place.IsDoorway(agent.At))
			{
				int aside = AnySpot(agent, 1);
				if (aside != 0) return new Wander(aside);
			}
			Mood mood = agent.Mood;
			Dictionary<string, float> wishes = new Dictionary<string, float>
			{
				{ "meet", Settings.MeetEachOther && Time.time >= mood.QuietUntil ? 5 : 0 },
				{ "window", mood.IsPilot ? 4 : 3 },
				{ "panel", mood.IsPilot ? 4.5f : 2 },
				{ "device", mood.IsPilot ? 2 : 5 },
				{ "nature", mood.IsScientist ? 4 : 2 },
				{ "storage", mood.IsEngineer ? 2.5f : 1.5f },
				{ "wall", mood.IsEngineer ? 2.5f : 0.8f },
				{ "snack", Settings.Toys ? 1.2f + mood.Stupidity : 0 },
				{ "read", Settings.Toys ? (mood.IsScientist ? 2 : 0.9f) : 0 },
				{ "spinner", Settings.Toys && isFloating ? 1.3f : 0 },
				{ "flip", isFloating ? 0.7f + mood.Stupidity * 1.8f : 0 },
				{ "fidget", isFloating ? 0 : 2 },
				{ "wander", 1.6f },
				{ "seat", 0.4f }
			};
			for (int tries = 0; tries < 6; ++tries)
			{
				string wish = mood.Pick(wishes);
				if (wish == null) break;
				wishes[wish] = 0;
				Doing doing = Make(agent, wish);
				if (agent.State != State.Busy) return null; // on the way back to the seat, or to somebody
				if (doing == null) continue;
				mood.Did(wish);
				return doing;
			}
			return new Rest(Random.Range(2f, 6));
		}

		public Doing Make(Agent agent, string wish)
		{
			switch (wish)
			{
				case "meet": Meetings.Begin(this, agent); return null;
				case "window": return At(agent, Kind.Window);
				case "panel": return At(agent, Kind.Panel);
				case "device": return At(agent, Kind.Device);
				case "nature": return At(agent, Kind.Nature);
				case "storage": return At(agent, Kind.Storage);
				case "wall": return AtWall(agent);
				case "snack": return new Snack();
				case "read": return new Read();
				case "spinner": return HasRoom(agent, 0.3f) ? new Spinner() : null;
				case "flip": return HasRoom(agent, 0.36f) ? new Flip(Random.value < 0.25f) : null;
				case "fidget": return new Fidget();
				case "wander":
				{
					int spot = AnySpot(agent, Random.Range(0.6f, 4));
					return spot == 0 ? null : new Wander(spot);
				}
				case "seat": agent.GoHome(); agent.ReadyAt = Time.time + Random.Range(20f, 60); return null;
			}
			return null;
		}

		bool HasRoom(Agent agent, float radius) { return !agent.Place.Solids.HasBall(agent.At, radius + 0.06f) && !Physics.OverlapSphere(agent.Place.Out(agent.At), radius, Place.Walls, QueryTriggerInteraction.Ignore).Any(collider => !Place.IsLoose(collider)) && !IsTaken(agent.Place, agent.At, agent, radius + 0.35f); }

		int AnySpot(Agent agent, float distance)
		{
			for (int tries = 0; tries < 30; ++tries)
			{
				int key = agent.Flood.Reached[Random.Range(0, agent.Flood.Reached.Count)];
				Cell cell = agent.Place.Grid[key];
				if (!cell.IsFree || cell.IsLow || (!cell.IsRoomy && tries < 14) || cell.Door != null || Vector3.Distance(cell.At, agent.At) > distance + tries * 0.4f || agent.Place.IsDoorway(cell.At) || IsTaken(agent.Place, cell.At, agent, 0.5f)) continue;
				if (!agent.IsStanding && agent.Place.Grid.Bumps(cell.At, agent.Place.InWay(agent.Seat.seatTransform.up)) > 0) continue;
				return key;
			}
			return 0;
		}

		Doing At(Agent agent, Kind kind)
		{
			List<Thing> all = agent.Place.Stuff.Where(thing => thing.Kind == kind && (thing.User == null || !thing.User.IsUp)).OrderBy(thing => Vector3.Distance(thing.At, agent.At) * Random.Range(0.4f, 1.6f)).Take(4).ToList();
			foreach (Thing thing in all)
			{
				Quaternion facing;
				int spot = SpotFor(agent, thing, out facing);
				if (spot == 0) continue;
				return kind == Kind.Window ? (Doing)new LookOut(thing, spot, facing) : new Tinker(thing, spot, facing);
			}
			return null;
		}

		// Some piece of wall within arm's length. In a cabin without anything on the walls it still looks like work.
		Doing AtWall(Agent agent)
		{
			for (int tries = 0; tries < 10; ++tries)
			{
				int key = AnySpot(agent, 2.5f);
				if (key == 0) continue;
				Vector3 at = agent.Place.Out(agent.Place.Grid[key].At), up = agent.Place.OutWay(agent.IsStanding ? agent.Place.UpAt(agent.Place.Grid[key].At) : agent.Up);
				Vector3 way = Vector3.ProjectOnPlane(Random.onUnitSphere, up).normalized;
				RaycastHit hit;
				if (way == Vector3.zero || !Place.FindFloor(at + up * 0.05f, way, 0.42f, out hit) || Vector3.Dot(hit.normal, -way) < 0.7f) continue;
				Thing wall = new Thing { Kind = Kind.Wall, Name = "wall", At = agent.Place.In(hit.point), Inward = agent.Place.InWay(hit.normal) };
				return new Tinker(wall, key, agent.Place.In(Quaternion.LookRotation(way, up)));
			}
			return null;
		}

		// Where to be for using something: in front of it, close enough for short arms, with nothing in between
		int SpotFor(Agent agent, Thing thing, out Quaternion facing)
		{
			Place place = agent.Place;
			facing = Quaternion.identity;
			bool isWindow = thing.Kind == Kind.Window;
			Vector3 up = agent.IsStanding ? place.UpAt(thing.At) : place.InWay(agent.Seat.seatTransform.up);
			float away = isWindow ? 0.32f : thing.Kind == Kind.Device || thing.Kind == Kind.Nature ? 0.36f : 0.27f;
			// the eyes go in front of a window, the shoulders in front of a button
			Vector3 ideal = thing.At + thing.Inward * away - up * (isWindow ? 0.2f : 0.02f);
			int best = 0;
			float least = agent.IsStanding ? 0.55f : 0.42f;
			for (int pass = 0; pass < 3 && best == 0; ++pass)
			{
				float limit = least;
				int candidate = 0;
				foreach (int key in agent.Flood.Reached)
				{
					Cell cell = place.Grid[key];
					if (!cell.IsFree || cell.IsLow || cell.Door != null) continue;
					Vector3 gap = cell.At - ideal;
					if (agent.IsStanding)
					{
						float height = Vector3.Dot(gap, up);
						if (Mathf.Abs(height) > 0.45f) continue;
						gap -= up * height * 0.8f;
					}
					float distance = gap.magnitude + pass * Random.Range(0, 0.15f);
					if (distance >= limit || place.IsDoorway(cell.At) || IsTaken(place, cell.At, agent, 0.45f)) continue;
					limit = distance;
					candidate = key;
				}
				if (candidate == 0) return 0;
				Vector3 eyes = place.Out(place.Grid[candidate].At + up * 0.23f), target = place.Out(thing.At + thing.Inward * 0.06f);
				if (Place.IsClear(eyes, target, true) && !place.Solids.HasBetween(place.In(eyes), place.In(target), 0.2f, 0.12f)) best = candidate;
			}
			if (best == 0) return 0;
			Vector3 to = thing.At - (place.Grid[best].At + up * (isWindow ? 0.23f : 0.05f));
			if (isWindow) to = Vector3.Slerp(to.normalized, -thing.Inward, 0.5f);
			if (agent.IsStanding) to = Vector3.ProjectOnPlane(to, up);
			if (to.sqrMagnitude < 0.0001f) to = -thing.Inward;
			if (Vector3.Cross(to, up).sqrMagnitude < 0.0004f * to.sqrMagnitude) up = agent.Turn * Vector3.up; // straight above or below
			facing = Quaternion.LookRotation(to, up);
			if (agent.IsStanding) return best;
			float[] rolls = { Random.Range(-22f, 22), 0, 45, -45, 90, -90, 135, -135, 180 }; // whichever way the legs have room
			foreach (float roll in rolls)
			{
				Quaternion turned = facing * Quaternion.Euler(0, 0, roll);
				if (place.Grid.Bumps(place.Grid[best].At, turned * Vector3.up) > 0) continue;
				facing = turned;
				return best;
			}
			return 0;
		}

		// ---- the player ----

		public Agent InView(Transform eyes, float reach)
		{
			Agent best = null;
			float nearest = reach;
			foreach (Agent agent in Agents)
			{
				if (!agent.IsUp || !agent.IsValid || agent.State == State.Sitting) continue;
				Vector3 way = Vector3.Lerp(agent.HeadAt, agent.Middle, 0.3f) - eyes.position;
				float distance = way.magnitude;
				if (distance > nearest || Vector3.Angle(way, eyes.forward) > Mathf.Max(7, Mathf.Atan2(0.17f, distance) * Mathf.Rad2Deg) || !Place.IsClear(eyes.position, agent.HeadAt, true)) continue;
				nearest = distance;
				best = agent;
			}
			return best;
		}

		public void PlayerTakes(Kerbal kerbal)
		{
			Agent agent = Agents.FirstOrDefault(other => other.Kerbal == kerbal);
			if (agent == null || !agent.IsValid) return;
			Meetings.Forget(agent);
			if (!agent.IsUp) return;
			bool wasWalking = Time.time - playerTime < 0.3f;
			Vector3 eyes = agent.Body.Root.TransformPoint(kerbal.eyeInitialPos);
			Quaternion turn = agent.Body.Root.rotation;
			agent.Snap();
			if (!wasWalking) return;
			takeOver = kerbal;
			takeAt = eyes;
			takeTurn = turn;
			takeUntil = Time.time + 1;
		}

		void TakeOver()
		{
			KerbalIvaAddon addon = KerbalIvaAddon.Instance;
			if (Time.time > takeUntil || addon == null) { takeOver = null; return; }
			if (!IsPlayer(takeOver)) return;
			takeOver = null;
			if (addon.buckled) addon.Unbuckle(false);
			if (addon.buckled || addon.KerbalIva == null) return;
			addon.KerbalIva.transform.position = addon.KerbalIva.KerbalRigidbody.position = takeAt;
			addon.KerbalIva.KerbalRigidbody.velocity = Vector3.zero;
			foreach (Place place in Places) foreach (InternalModel cabin in place.Cabins)
				if (cabin != null && place.Grid.IsIn(cabin, takeAt)) FreeIva.FreeIva.SetCurrentPart(cabin);
			addon.KerbalIva.SetCameraOrientation(takeTurn);
		}

		public void PlayerWas(ProtoCrewMember crew, Transform eyes)
		{
			playerWas = crew;
			playerAt = eyes.position;
			playerTurn = eyes.rotation;
			playerTime = Time.time;
		}

		// Nobody blocks the player's way: they're pushed aside gently
		void PlayerPushes(float dt)
		{
			KerbalIvaAddon addon = KerbalIvaAddon.Instance;
			if (!IsInside || addon == null || addon.buckled || addon.KerbalIva == null) return;
			Vector3 eyes = addon.KerbalIva.transform.position;
			foreach (Agent agent in Agents)
			{
				if (!agent.IsUp || agent.Place == null) continue;
				Vector3 up = agent.Place.Out(agent.Turn) * Vector3.up, middle = agent.Middle;
				Vector3 closest = middle + up * Mathf.Clamp(Vector3.Dot(eyes - middle, up), -0.25f, 0.25f);
				Vector3 gap = closest - eyes;
				float distance = gap.magnitude;
				if (distance > 0.42f) { if (distance < 1.1f) Meetings.Greet(agent); continue; }
				agent.Shove(distance < 0.01f ? addon.KerbalIva.CameraAnchor.forward : gap / distance * (1.4f - distance / 0.42f), dt);
			}
		}

	}

	// What somebody likes to do
	public class Mood
	{
		public readonly bool IsPilot, IsEngineer, IsScientist;
		public readonly float Stupidity, Courage;
		public float QuietUntil, GreetAt;
		readonly Queue<string> before = new Queue<string>();

		public Mood(ProtoCrewMember crew)
		{
			IsPilot = crew.trait == "Pilot";
			IsEngineer = crew.trait == "Engineer";
			IsScientist = crew.trait == "Scientist";
			Stupidity = crew.stupidity;
			Courage = crew.courage;
		}

		public void Did(string what)
		{
			before.Enqueue(what);
			while (before.Count > 2) before.Dequeue();
		}

		public string Pick(Dictionary<string, float> wishes)
		{
			float sum = 0;
			foreach (KeyValuePair<string, float> wish in wishes) sum += wish.Value * (before.Contains(wish.Key) ? 0.25f : 1);
			if (sum <= 0) return null;
			float at = Random.value * sum;
			foreach (KeyValuePair<string, float> wish in wishes)
			{
				at -= wish.Value * (before.Contains(wish.Key) ? 0.25f : 1);
				if (at <= 0 && wish.Value > 0) return wish.Key;
			}
			return null;
		}
	}
}
