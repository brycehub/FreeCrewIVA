using System.Collections.Generic;
using UnityEngine;

namespace FreeCrewIVA
{
	// Something to do for a while, maybe at a certain spot
	public abstract class Doing
	{
		public int Spot; // a cell to go to first, or 0 for right here
		public Quaternion? Facing; // in the place's space
		public float Lasts = 5;
		protected float age;

		public virtual bool CanInterrupt { get { return true; } }
		public virtual bool HoldsStill { get { return false; } } // has a hand on something
		public virtual bool TurnsItself { get { return false; } }
		public virtual bool HasOwnMoves { get { return false; } }
		public virtual bool IsOver { get { return age > Lasts; } }
		public string Name { get { return GetType().Name; } }
		public float Age { get { return age; } }

		public virtual void Begin(Agent agent) { }
		public virtual void End(Agent agent) { }
		public virtual void Tick(Agent agent, float dt) { age += dt; }

		// A hand that goes there, stays for a moment and comes back
		protected static float Poke(float time, float length) { return Mathf.Clamp01(Mathf.Sin(Mathf.Clamp01(time / length) * Mathf.PI) * 1.6f); }

		// Close enough and not above the head
		protected static bool CanReach(Body body, int side, Vector3 at)
		{
			Vector3 way = at - body.Shoulder(side);
			return way.magnitude < 0.36f * body.Root.lossyScale.y && body.Elevation(way) < 32;
		}

		// In front of the kerbal: right, up from the feet, ahead
		protected static Vector3 Before(Agent agent, float right, float up, float ahead) { return agent.Body.Root.TransformPoint(new Vector3(right, up, ahead)); }
	}

	// Doing nothing, looking around
	public class Rest : Doing
	{
		float glanceAt;
		public Rest(float lasts) { Lasts = lasts; }

		public override void Tick(Agent agent, float dt)
		{
			base.Tick(agent, dt);
			if (age < glanceAt) return;
			glanceAt = age + Random.Range(1.2f, 3);
			agent.Body.Target = Random.value < 0.6f ? Crew.Instance.SomeoneNear(agent) : null;
		}
	}

	// A whole animation of the game's idle kerbals: stretching, looking at the boots and so on. Only where there's gravity.
	public class Fidget : Doing
	{
		static readonly string[] all = { "idle_a", "idle_b", "idle_c", "idle_d", "idle_e", "idle_f", "idle_g", "idle_i" };
		string which;
		public override bool HasOwnMoves { get { return true; } }

		public override void Begin(Agent agent)
		{
			List<string> known = new List<string>();
			foreach (string name in all) if (agent.Body.Has(name)) known.Add(name);
			which = known.Count == 0 ? "idle" : known[Random.Range(0, known.Count)];
			agent.Body.Prepare(which);
			Lasts = Mathf.Min(8, Clips.For(agent.Crew.gender).Length(which)) - 0.35f;
			agent.Body.Play(which, 1, 0.35f, true);
		}

		public override void End(Agent agent) { agent.Body.Play("idle"); }
	}

	// At a window, looking out, holding on with both hands
	public class LookOut : Doing
	{
		readonly Thing window;
		public override bool HoldsStill { get { return true; } }

		public LookOut(Thing window, int spot, Quaternion facing) { this.window = window; Spot = spot; Facing = facing; Lasts = Random.Range(9f, 20); }

		public override void Begin(Agent agent) { window.User = agent; }

		public override void Tick(Agent agent, float dt)
		{
			base.Tick(agent, dt);
			Body body = agent.Body;
			Vector3 at = agent.Place.Out(window.At);
			body.Target = at - agent.Place.OutWay(window.Inward) * 2 + body.Root.right * Mathf.Sin(age * 0.35f) * 1.2f + body.Root.up * Mathf.Sin(age * 0.23f) * 0.6f;
			float wide = Mathf.Clamp(window.Size * 0.5f, 0.1f, 0.15f);
			Vector3 edge = at + agent.Place.OutWay(window.Inward) * 0.02f - body.Root.up * 0.1f;
			bool canReach = CanReach(body, 0, edge - body.Root.right * wide) && CanReach(body, 1, edge + body.Root.right * wide);
			for (int side = 0; side < 2; ++side)
			{
				body.Reach[side] = edge + body.Root.right * (side == 0 ? -wide : wide);
				body.ReachWeight[side] = Mathf.MoveTowards(body.ReachWeight[side], canReach && age < Lasts - 0.6f ? 1 : 0, dt * 2);
			}
		}

		public override void End(Agent agent) { if (window.User == agent) window.User = null; }
	}

	// Pushing buttons, checking a locker, working at a desk. It only looks that way: nothing on the ship is switched.
	public class Tinker : Doing
	{
		readonly Thing thing;
		float started = -1, length, pause = 0.4f;
		Vector3 target;
		readonly bool[] uses = new bool[2];
		GameObject tool;
		public override bool HoldsStill { get { return true; } }

		public Tinker(Thing thing, int spot, Quaternion facing) { this.thing = thing; Spot = spot; Facing = facing; Lasts = thing.Kind == Kind.Device ? Random.Range(14f, 30) : Random.Range(6f, 13); }
		public Thing Thing { get { return thing; } }

		public override void Begin(Agent agent)
		{
			thing.User = agent;
			target = agent.Place.Out(thing.At);
			if (Settings.Toys && (thing.Kind == Kind.Wall || thing.Kind == Kind.Storage) && agent.Crew.trait == "Engineer") tool = Toys.InHand(agent, 1, "wrench");
		}

		public override void Tick(Agent agent, float dt)
		{
			base.Tick(agent, dt);
			Body body = agent.Body;
			if (started < 0 && age > pause && age < Lasts - 1) Next(agent);
			body.Target = target;
			for (int side = 0; side < 2; ++side)
			{
				if (started < 0 || !uses[side]) { body.ReachWeight[side] = Mathf.MoveTowards(body.ReachWeight[side], 0, dt * 6); continue; }
				bool isBoth = uses[0] && uses[1];
				body.Reach[side] = target + (isBoth ? body.Root.right * (side == 0 ? -0.05f : 0.05f) : Vector3.zero);
				body.ReachWeight[side] = Poke(age - started, length);
			}
			if (started < 0 || age - started <= length) return;
			started = -1;
			pause = age + Random.Range(0.15f, 1.1f);
		}

		// A quick push with one hand, or with both for something higher up. Too high or too far: just a look.
		void Next(Agent agent)
		{
			Body body = agent.Body;
			uses[0] = uses[1] = false;
			for (int tries = 0; tries < 4; ++tries)
			{
				Vector3 at = agent.Place.Out(thing.Buttons.Count > 0 ? thing.Buttons[Random.Range(0, thing.Buttons.Count)] : thing.At + Random.insideUnitSphere * 0.07f);
				target = at;
				bool left = CanReach(body, 0, at), right = CanReach(body, 1, at);
				if (!left && !right) continue;
				bool isHigh = body.Elevation(at - body.Shoulder(0)) > 0 || body.Elevation(at - body.Shoulder(1)) > 0;
				if (isHigh && !(left && right)) continue;
				int near = Vector3.Distance(at, body.Shoulder(0)) < Vector3.Distance(at, body.Shoulder(1)) ? 0 : 1;
				if (tool != null) near = 1;
				bool isBoth = left && right && (isHigh || Random.value < 0.3f);
				uses[0] = isBoth || near == 0;
				uses[1] = isBoth || near == 1;
				break;
			}
			started = age;
			length = uses[0] || uses[1] ? Random.Range(0.4f, 0.65f) : 0.9f;
		}

		public override void End(Agent agent)
		{
			if (thing.User == agent) thing.User = null;
			if (tool != null) Object.Destroy(tool);
		}
	}

	// A bag of snacks. Weightless they fly to the mouth by themselves, otherwise they're thrown and caught.
	public class Snack : Doing
	{
		const float Each = 2.6f;
		GameObject bag, bite;
		int count, done;
		public override bool CanInterrupt { get { return false; } } // or the bag would vanish out of the hand

		public override void Begin(Agent agent)
		{
			count = Random.Range(2, 5);
			Lasts = 1 + count * Each + 0.6f;
			bag = Toys.InHand(agent, 0, "snacks");
			bite = Toys.Make("bite");
			bite.SetActive(false);
			agent.Body.Upper(null);
		}

		public override void Tick(Agent agent, float dt)
		{
			base.Tick(agent, dt);
			Body body = agent.Body;
			body.Reach[0] = Before(agent, -0.07f, 0.36f, 0.2f);
			body.ReachWeight[0] = Mathf.Clamp01(Mathf.Min(age, Lasts - age) * 2);
			float time = age - 1 - done * Each;
			if (done >= count || time < 0) { if (bite != null) bite.SetActive(false); body.Target = done >= count ? (Vector3?)null : body.HandAt(0); body.Mouth = 0; return; }
			Vector3 from = body.HandAt(0) + body.Root.up * 0.07f, to = body.MouthAt;
			bite.SetActive(time < 1.3f);
			float part = Mathf.Clamp01(time / 1.3f);
			bool isFalling = agent.IsStanding;
			Vector3 at = Vector3.Lerp(from, to, isFalling ? part : Mathf.SmoothStep(0, 1, part)) + body.Root.up * (isFalling ? 0.22f : 0.05f) * 4 * part * (1 - part);
			bite.transform.position = at;
			bite.transform.Rotate(70 * dt, 110 * dt, 0);
			body.Target = time < 1.3f ? at : body.HandAt(0);
			if (time < 0.5f) body.Mouth = 0;
			else if (time < 1.3f) body.Mouth = Mathf.Clamp01((time - 0.5f) * 2.5f);
			else body.Mouth = 0.35f * Mathf.Abs(Mathf.Sin((time - 1.3f) * 11)) * Mathf.Clamp01((Each - time) * 2);
			if (time > Each) ++done;
		}

		public override void End(Agent agent)
		{
			agent.Body.Mouth = 0;
			if (bag != null) Object.Destroy(bag);
			if (bite != null) Object.Destroy(bite);
		}
	}

	// Reading on a tablet
	public class Read : Doing
	{
		GameObject tablet;
		float tap = 1.5f;
		public override bool CanInterrupt { get { return false; } }
		public Read() { Lasts = Random.Range(8f, 18); }
		public override void Begin(Agent agent) { tablet = Toys.InHand(agent, 0, "tablet"); }

		public override void Tick(Agent agent, float dt)
		{
			base.Tick(agent, dt);
			Body body = agent.Body;
			float raised = Mathf.Clamp01(Mathf.Min(age, Lasts - age) * 1.8f);
			body.Reach[0] = Before(agent, -0.03f, 0.37f, 0.21f);
			body.ReachWeight[0] = raised;
			if (tablet != null)
			{
				body.Target = tablet.transform.position;
				Vector3 face = body.HeadAt - tablet.transform.position;
				tablet.transform.rotation = Quaternion.LookRotation(-face, body.Root.up);
				if (age > tap) { body.Reach[1] = tablet.transform.position + body.Root.right * 0.02f; body.ReachWeight[1] = Poke(age - tap, 0.7f) * raised; if (age - tap > 0.7f) tap = age + Random.Range(0.4f, 2.5f); }
			}
		}

		public override void End(Agent agent) { if (tablet != null) Object.Destroy(tablet); }
	}

	// Give a T-shaped handle a spin and watch it turn itself over, again and again. Weightless only.
	public class Spinner : Doing
	{
		GameObject handle;
		Quaternion turn;
		Vector3 spin; // around the handle's own axes
		static readonly Vector3 inertia = new Vector3(1.0f, 1.75f, 2.4f);
		public override bool CanInterrupt { get { return false; } }
		public Spinner() { Lasts = Random.Range(12f, 18); }

		public override void Begin(Agent agent)
		{
			handle = Toys.Make("handle");
			turn = agent.Body.Root.rotation;
			spin = new Vector3(0.05f, 9, 0.02f);
		}

		public override void Tick(Agent agent, float dt)
		{
			base.Tick(agent, dt);
			Body body = agent.Body;
			Vector3 at = Before(agent, 0.02f, 0.43f, 0.32f);
			body.Target = at;
			body.Reach[1] = at;
			bool isHeld = age < 0.9f || age > Lasts - 0.7f;
			body.ReachWeight[1] = Mathf.MoveTowards(body.ReachWeight[1], isHeld ? 1 : 0, dt * 3);
			if (handle == null) return;
			handle.transform.position = isHeld ? Vector3.Lerp(body.HandAt(1), at, age < 1 ? Mathf.Clamp01(age - 0.4f) * 2 : 0.5f) : at;
			if (!isHeld)
				for (int i = 0; i < 8; ++i) // Euler's equations: spinning around the middle axis never stays that way
				{
					float step = dt / 8;
					Vector3 turning = Vector3.Scale(inertia, spin), change = -Vector3.Cross(spin, turning);
					spin += new Vector3(change.x / inertia.x, change.y / inertia.y, change.z / inertia.z) * step;
					if (spin.sqrMagnitude > 0) turn = turn * Quaternion.AngleAxis(spin.magnitude * step * Mathf.Rad2Deg, spin.normalized);
				}
			handle.transform.rotation = turn;
		}

		public override void End(Agent agent) { if (handle != null) Object.Destroy(handle); }
	}

	// A somersault, because they can
	public class Flip : Doing
	{
		readonly float rounds, speed;
		readonly Vector3 axis;
		float turned;
		public override bool TurnsItself { get { return true; } }
		public override bool CanInterrupt { get { return false; } }
		public override bool IsOver { get { return turned >= 360 * rounds; } }

		public Flip(bool sideways)
		{
			rounds = Random.value < 0.35f ? 2 : 1;
			speed = Random.Range(95f, 150) * (Random.value < 0.5f ? -1 : 1);
			axis = sideways ? Vector3.forward : Vector3.right;
		}

		public override void Tick(Agent agent, float dt)
		{
			base.Tick(agent, dt);
			float left = 360 * rounds - turned;
			float now = Mathf.Min(left, Mathf.Abs(speed) * Mathf.Clamp(Mathf.Min(turned, left) / 60 + 0.15f, 0.15f, 1) * dt);
			turned += now;
			if (left - now < 0.05f) turned = 360 * rounds;
			agent.Turn = agent.Turn * Quaternion.AngleAxis(now * Mathf.Sign(speed), axis);
			agent.Body.Target = null;
		}
	}

	// Hanging around somewhere else
	public class Wander : Rest
	{
		public Wander(int spot) : base(Random.Range(2f, 6)) { Spot = spot; }
	}
}
