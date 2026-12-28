using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace FreeCrewIVA
{
	// Part of something two do together, which decides who does what
	public class Meet : Doing
	{
		public readonly Meeting With;
		public bool IsHere;
		public override bool CanInterrupt { get { return false; } }
		public override bool IsOver { get { return With.IsOver; } }
		public Meet(Meeting with) { With = with; }
		public override void Begin(Agent agent) { IsHere = true; }
		public override void End(Agent agent) { With.Left(agent); }
	}

	// Two kerbals face to face. No words: talking is what the Lonapse mod is for, and it finds them wherever they are.
	public abstract class Meeting
	{
		public readonly List<Agent> Who = new List<Agent>();
		public bool IsOver;
		public virtual float Apart { get { return 0.72f; } }
		readonly float called = Time.time;
		readonly bool isUpsideDown = Random.value < 0.15f; // why not
		protected float started = -1;

		protected Agent One { get { return Who[0]; } }
		protected Agent Two { get { return Who[1]; } }
		public string Name { get { return GetType().Name; } }
		public bool HasStarted { get { return started >= 0; } }

		public void Left(Agent agent)
		{
			if (IsOver) return;
			IsOver = true;
			Clean();
		}

		protected virtual void Clean() { }
		protected abstract void Play(float time, float dt); // sets IsOver when done

		public void Tick(float dt)
		{
			if (IsOver) return;
			if (Who.Any(agent => !agent.IsValid)) { Left(null); return; }
			bool isEveryoneHere = Who.All(agent => agent.Doing is Meet && ((Meet)agent.Doing).IsHere && ((Meet)agent.Doing).With == this);
			if (!isEveryoneHere && Time.time - called > 14) { Left(null); return; }
			foreach (Agent agent in Who)
			{
				if (!(agent.Doing is Meet)) continue;
				Agent other = agent == One ? Two : One;
				agent.Body.Target = other.HeadAt;
				if (agent.IsUp) Face(agent, other);
			}
			if (!isEveryoneHere) return;
			if (started < 0) started = Time.time + 0.7f;
			if (Time.time < started) return;
			Play(Time.time - started, dt);
			if (IsOver) Clean();
		}

		void Face(Agent agent, Agent other)
		{
			Place place = agent.Place;
			Vector3 up = agent.IsStanding ? place.UpAt(agent.At) : place.InWay(agent.Seat.seatTransform.up);
			if (isUpsideDown && !agent.IsStanding && agent == One && Name == "Company") up = -up;
			Vector3 way = Vector3.ProjectOnPlane(place.In(other.HeadAt) - place.In(agent.HeadAt), up);
			if (way.sqrMagnitude < 0.0025f) return;
			Quaternion facing = Quaternion.LookRotation(way, up);
			if (!agent.IsStanding && place.Grid.IsReady && place.Grid.Bumps(agent.At, up) > 0) // the legs are in something: some other way around
			{
				if (agent.Doing.Facing.HasValue && place.Grid.Bumps(agent.At, agent.Doing.Facing.Value * Vector3.up) == 0) return;
				foreach (float roll in new[] { 40f, -40, 80, -80, 120, -120, 180 })
					if (place.Grid.Bumps(agent.At, facing * Quaternion.Euler(0, 0, roll) * Vector3.up) == 0) { agent.Doing.Facing = facing * Quaternion.Euler(0, 0, roll); return; }
				if (place.Grid.Bumps(agent.At, agent.Up) == 0) { agent.Doing.Facing = agent.Turn; return; } // then only the head turns
			}
			agent.Doing.Facing = facing;
		}
	}

	// Just being with each other
	public class Company : Meeting
	{
		readonly float lasts = Random.Range(9f, 18);
		static readonly string[] gestures = { "idle_a", "idle_c", "idle_g", "idle_i" };
		float gestureAt = 1.5f, nodAt = 1;
		Agent mover, nodder;

		protected override void Play(float time, float dt)
		{
			if (time > nodAt) { nodAt = time + Random.Range(1.5f, 4); nodder = Who[Random.Range(0, 2)]; }
			foreach (Agent agent in Who)
			{
				float left = nodAt - time;
				agent.Body.Nod = agent == nodder && left < 1 ? 7 * Mathf.Sin(left * 12.5f) * Mathf.Clamp01(left * 3) : 0;
			}
			if (time > gestureAt)
			{
				if (mover != null) { mover.Body.Upper(null); mover = null; gestureAt = time + Random.Range(1f, 3); }
				else
				{
					mover = Who[Random.Range(0, 2)];
					string gesture = gestures[Random.Range(0, gestures.Length)];
					if (mover.IsUp && mover.Body.Has(gesture)) mover.Body.Upper(gesture);
					gestureAt = time + Random.Range(2f, 4);
				}
			}
			IsOver = time > lasts;
		}
	}

	// One throws, the other catches with the mouth
	public class Catch : Meeting
	{
		const float Each = 3;
		readonly int count = Random.Range(2, 5);
		GameObject bag, bite;
		int thrown = -1;
		Vector3 from;

		protected override void Play(float time, float dt)
		{
			if (bag == null) { bag = Toys.InHand(One, 0, "snacks"); bite = Toys.Make("bite"); bite.SetActive(false); }
			Body thrower = One.Body, catcher = Two.Body;
			thrower.Reach[0] = thrower.Root.TransformPoint(new Vector3(-0.08f, 0.34f, 0.2f));
			thrower.ReachWeight[0] = Mathf.Clamp01(Mathf.Min(time, count * Each + 1 - time) * 2);
			int now = (int)(time / Each);
			float part = time - now * Each;
			if (now >= count) { bite.SetActive(false); catcher.Mouth = 0; thrower.ReachWeight[1] = 0; IsOver = time > count * Each + 0.8f; return; }
			// the other hand takes one out and lets it go
			Vector3 out_ = thrower.Root.TransformPoint(new Vector3(0.05f, 0.42f, 0.25f));
			thrower.Reach[1] = Vector3.Lerp(thrower.HandAt(0) + thrower.Root.up * 0.05f, out_, Mathf.SmoothStep(0, 1, (part - 0.4f) / 0.4f));
			thrower.ReachWeight[1] = Mathf.Clamp01(Mathf.Min(part, 1.25f - part) * 4);
			bool isFlying = part >= 0.8f && part < 2;
			if (part >= 0.8f && thrown != now) { thrown = now; from = thrower.HandAt(1); }
			bite.SetActive(part > 0.35f && part < 2);
			float way = Mathf.Clamp01((part - 0.8f) / 1.2f);
			Vector3 at = isFlying ? Vector3.Lerp(from, catcher.MouthAt, way) + (One.IsStanding ? One.Body.Root.up * 0.18f * 4 * way * (1 - way) : Vector3.zero) : thrower.HandAt(1);
			bite.transform.position = at;
			bite.transform.Rotate(90 * dt, 140 * dt, 0);
			if (isFlying) { catcher.Target = at; thrower.Target = at; }
			catcher.Mouth = part < 1.2f ? 0 : part < 2 ? Mathf.Clamp01((part - 1.2f) * 2.5f) : 0.35f * Mathf.Abs(Mathf.Sin((part - 2) * 11)) * Mathf.Clamp01((Each - part) * 2);
		}

		protected override void Clean()
		{
			if (bag != null) Object.Destroy(bag);
			if (bite != null) Object.Destroy(bite);
			foreach (Agent agent in Who) if (agent.Kerbal != null) { agent.Body.Mouth = 0; agent.Body.ReachWeight[0] = agent.Body.ReachWeight[1] = 0; }
		}
	}

	// Without gravity every action has a reaction
	public class HighFive : Meeting
	{
		public override float Apart { get { return 0.46f; } }
		bool isDone;

		protected override void Play(float time, float dt)
		{
			Vector3 middle = (One.Body.Shoulder(1) + Two.Body.Shoulder(1)) / 2 + One.Body.Root.up * 0.05f;
			foreach (Agent agent in Who)
			{
				Vector3 raised = agent.Body.Root.TransformPoint(new Vector3(0.14f, 0.47f, 0.1f));
				agent.Body.Reach[1] = Vector3.Lerp(raised, middle, Mathf.SmoothStep(0, 1, (time - 0.8f) / 0.22f));
				agent.Body.ReachWeight[1] = time < 1.1f ? Mathf.Clamp01(time * 2.5f) : Mathf.Clamp01(1.6f - time);
			}
			if (time > 1.02f && !isDone)
			{
				isDone = true;
				Vector3 apart = (One.At - Two.At).normalized;
				if (!One.IsStanding && One.IsUp) One.Speed += apart * 0.38f;
				if (!Two.IsStanding && Two.IsUp) Two.Speed -= apart * 0.38f;
			}
			IsOver = time > 2.6f;
		}

		protected override void Clean() { foreach (Agent agent in Who) if (agent.Kerbal != null) agent.Body.ReachWeight[1] = 0; }
	}

	// "Hello!" for the player
	public class Wave : Doing
	{
		public Wave() { Lasts = 2.8f; }
		public override void Tick(Agent agent, float dt)
		{
			base.Tick(agent, dt);
			if (InternalCamera.Instance != null)
			{
				Vector3 eyes = InternalCamera.Instance.transform.position;
				agent.Body.Target = eyes;
				Vector3 up = agent.IsStanding ? agent.Place.UpAt(agent.At) : agent.Turn * Vector3.up;
				Vector3 way = Vector3.ProjectOnPlane(agent.Place.In(eyes) - agent.At, up);
				if (way.sqrMagnitude > 0.01f) Facing = Quaternion.LookRotation(way, up);
			}
			agent.Body.Reach[1] = Before(agent, 0.2f + 0.05f * Mathf.Sin(age * 12), 0.52f, 0.07f); // next to the head, elbow down
			agent.Body.ReachWeight[1] = Mathf.Clamp01(Mathf.Min(age, Lasts - age) * 2.5f);
		}
	}

	public class Meetings
	{
		public readonly List<Meeting> All = new List<Meeting>();
		float greetAt;

		// The agent looks for company. If somebody is free, both are busy after this.
		public bool Begin(Crew crew, Agent agent, Meeting meeting = null)
		{
			if (!Settings.MeetEachOther || agent.Place == null || agent.Flood == null || !agent.Flood.IsDone) return false;
			if (meeting == null)
			{
				float dice = Random.value;
				meeting = dice < 0.3f && Settings.Toys ? new Catch() : dice < 0.5f ? new HighFive() : (Meeting)new Company();
			}
			Grid grid = agent.Place.Grid;
			bool needsHands = meeting is HighFive;
			List<Agent> partners = crew.Agents.Where(other => other != agent && other.IsValid && other.Body.IsUsable && !Crew.IsPlayer(other.Kerbal) && Time.time >= other.Mood.QuietUntil
				&& ((other.IsFree && other.Place == agent.Place && !agent.Place.IsDoorway(other.At)) || (!needsHands && other.State == State.Seated && other.Doing == null && agent.Place.Has(other.Seat.internalModel))))
				.OrderBy(other => Vector3.Distance(other.HeadAt, agent.HeadAt) * Random.Range(0.5f, 1.5f)).Take(3).ToList();
			foreach (Agent other in partners)
			{
				Vector3 there = agent.Place.In(other.Middle);
				int best = 0;
				float least = needsHands ? 0.2f : 0.45f;
				foreach (int key in agent.Flood.Reached)
				{
					Cell cell = grid[key];
					if (!cell.IsFree || cell.IsLow || cell.Door != null) continue;
					float distance = Vector3.Distance(cell.At, there), off = Mathf.Abs(distance - meeting.Apart) + Vector3.Distance(cell.At, agent.At) * 0.04f;
					if (distance < meeting.Apart - 0.12f || off >= least || agent.Place.IsDoorway(cell.At)) continue;
					if (Mathf.Abs(Vector3.Dot(cell.At - there, agent.IsStanding ? agent.Place.UpAt(there) : agent.Place.InWay(other.Kerbal.transform.up))) > 0.3f) continue;
					if (!agent.IsStanding && grid.Bumps(cell.At, agent.Place.InWay(other.Kerbal.transform.up)) > 0) continue;
					if (crew.IsTaken(agent.Place, cell.At, agent, 0.42f) || !Place.IsClear(agent.Place.Out(cell.At) + agent.Kerbal.transform.up * 0.2f, other.HeadAt)) continue;
					least = off;
					best = key;
				}
				if (best == 0) continue;
				meeting.Who.Add(agent);
				meeting.Who.Add(other);
				if (!agent.Go(new Meet(meeting) { Spot = best })) { meeting.Who.Clear(); continue; }
				if (other.State == State.Seated) { other.Doing = new Meet(meeting); other.Doing.Begin(other); }
				else other.Start(new Meet(meeting));
				All.Add(meeting);
				foreach (Agent each in meeting.Who) each.Mood.QuietUntil = Time.time + Random.Range(14f, 30);
				return true;
			}
			return false;
		}

		// Somebody notices the player
		public void Greet(Agent agent)
		{
			if (Time.time < greetAt || Time.time < agent.Mood.GreetAt || !agent.IsFree || !(agent.Doing is Rest)) return;
			greetAt = Time.time + 12;
			agent.Mood.GreetAt = Time.time + 180;
			agent.Start(new Wave());
		}

		public void Forget(Agent agent) { foreach (Meeting meeting in All.ToArray()) if (meeting.Who.Contains(agent)) meeting.Left(agent); }

		public void Stop()
		{
			foreach (Meeting meeting in All.ToArray()) meeting.Left(null);
			All.Clear();
		}

		public void Tick(float dt)
		{
			for (int i = 0; i < All.Count; ++i) All[i].Tick(dt);
			All.RemoveAll(meeting => meeting.IsOver);
		}
	}
}
