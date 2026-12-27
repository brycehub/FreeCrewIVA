using UnityEngine;

namespace FreeCrewIVA
{
	public enum Duty { Strapped, Float, Stand }

	// Whether it's safe to be out of a seat right now, and which way things fall
	public class Ship
	{
		const float Shove = 0.6f; // m/s of push that adds up to "hold on to something"; a short RCS puff is less

		public Duty Duty = Duty.Strapped;
		public Vector3 Felt; // where loose things are pushed, in the cabin's space, m/s²
		public Vector3 Down = Vector3.down;
		public float Gravity;
		public float Push, Spin;
		public float CalmFor;
		public bool IsBurnSoon, IsOnPad, IsLanded;

		public static Vector3 ToCabin(Vector3 direction)
		{
			float size = direction.magnitude;
			return size < 1e-5f ? Vector3.zero : InternalSpace.WorldToInternal(Quaternion.LookRotation(direction)) * Vector3.forward * size;
		}

		public void Tick(Vessel ship, float dt)
		{
			IsLanded = ship.LandedOrSplashed;
			IsOnPad = ship.situation == Vessel.Situations.PRELAUNCH;
			Vector3 pull = ToCabin((Vector3)ship.graviticAcceleration);
			Gravity = pull.magnitude;
			if (Gravity > 0.001f) Down = pull / Gravity;

			Vector3 felt = ship.packed || IsLanded ? Vector3.zero : ToCabin(-(Vector3)ship.perturbation);
			Felt = Vector3.Lerp(Felt, felt, 1 - Mathf.Exp(-dt / 0.12f));
			Push = Push * Mathf.Exp(-dt / 1.5f) + felt.magnitude * dt;
			Spin = ship.packed ? 0 : ship.angularVelocity.magnitude;
			IsBurnSoon = !IsLanded && BurnSoon(ship);

			bool isRough = IsLanded ? ship.srfSpeed > 0.3 || Spin > 0.15f : Push > Shove || Spin > 0.35f;
			if (isRough) CalmFor = 0;
			else CalmFor += dt;

			if (CalmFor < Settings.CalmSeconds || IsBurnSoon || (IsOnPad && !Settings.OnTheLaunchPad)) Duty = Duty.Strapped;
			else Duty = IsLanded && Gravity > 0.3f ? Duty.Stand : Duty.Float;
		}

		static bool BurnSoon(Vessel ship)
		{
			if (Settings.SeatsBeforeBurn <= 0 || ship.patchedConicSolver == null || ship.patchedConicSolver.maneuverNodes == null || ship.patchedConicSolver.maneuverNodes.Count == 0) return false;
			ManeuverNode node = ship.patchedConicSolver.maneuverNodes[0];
			double left = node.UT - Planetarium.GetUniversalTime();
			if (left < -60 || node.GetBurnVector(ship.orbit).magnitude < 0.5) return false;
			double early = System.Math.Max(0, left - node.startBurnIn); // half of a long burn comes before the node
			if (double.IsNaN(early) || double.IsInfinity(early) || early > 1200) early = 0;
			return left - early < Settings.SeatsBeforeBurn;
		}
	}
}
