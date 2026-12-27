using UnityEngine;

namespace FreeCrewIVA
{
	// The camera for the crew portrait is bolted to the seat. While somebody is up, it comes along.
	public class Portrait
	{
		readonly Agent agent;
		readonly Transform parent; // the seat camera's
		readonly Vector3 homePosition, offset;
		readonly Quaternion homeRotation, turn;
		readonly Transform own; // the camera that hangs on the kerbal, for seats without one
		readonly Vector3 ownPosition;
		readonly Quaternion ownTurn;

		public Portrait(Agent agent)
		{
			this.agent = agent;
			InternalSeat seat = agent.Seat;
			if (seat.portraitCamera != null)
			{
				seat.UpdatePortraitOffset(); // the game writes down the camera's place the first time
				parent = seat.portraitCamera.transform.parent;
				homePosition = seat.portraitCameraInitialPosition;
				homeRotation = seat.portraitCameraInitialRotation;
				Vector3 at = parent == null ? homePosition : parent.TransformPoint(homePosition);
				Quaternion back = Quaternion.Inverse(seat.seatTransform.rotation);
				offset = back * (at - seat.seatTransform.TransformPoint(seat.kerbalOffset));
				turn = back * (parent == null ? homeRotation : parent.rotation * homeRotation);
			}
			else if (agent.Kerbal.kerbalCam != null)
			{
				own = agent.Kerbal.kerbalCam.transform;
				ownPosition = own.localPosition;
				ownTurn = own.localRotation;
			}
		}

		static readonly float[] sides = { 0, 35, -35, 70, -70, 105, -105 };
		const float Least = 0.52f; // any closer, and it's inside the head
		float side, wantedSide, distance = -1, wantedDistance, lookAt;

		// Goes around the kerbal to where there is room, best right in front
		void Place_(ref Vector3 at, ref Quaternion look, float dt)
		{
			Vector3 head = agent.HeadAt, way = at - head, up = agent.Body.Root.up;
			float far = way.magnitude;
			if (far < 0.1f) return;
			way /= far;
			if (Time.time > lookAt)
			{
				lookAt = Time.time + 0.6f;
				float most = float.MinValue;
				foreach (float turned in sides)
				{
					RaycastHit hit;
					float free = Place.Bump(head, 0.06f, Quaternion.AngleAxis(turned, up) * way, far, out hit) ? hit.distance : far;
					float score = Mathf.Min(free / far, 1) * 2 - Mathf.Abs(turned) / 130 + (turned == wantedSide ? 0.2f : 0);
					if (free < Least) score -= 2;
					if (score <= most) continue;
					most = score;
					wantedSide = turned;
					wantedDistance = Mathf.Max(Least, free - 0.03f);
				}
			}
			if (distance < 0) { side = wantedSide; distance = wantedDistance; }
			side = Mathf.MoveTowards(side, wantedSide, dt * 90);
			distance = Mathf.MoveTowards(distance, wantedDistance, dt * 0.8f);
			Quaternion around = Quaternion.AngleAxis(side, up);
			at = head + around * way * distance;
			look = around * look;
		}

		public void Follow(float dt)
		{
			Transform root = agent.Body.Root;
			if (own != null)
			{
				Vector3 there = root.TransformPoint(ownPosition);
				Quaternion ahead = root.rotation * ownTurn;
				Place_(ref there, ref ahead, dt);
				own.position = there;
				own.rotation = ahead;
				return;
			}
			InternalSeat seat = agent.Seat;
			if (seat.portraitCamera == null) return;
			Vector3 at = root.position + root.rotation * offset;
			Quaternion look = root.rotation * turn;
			Place_(ref at, ref look, dt);
			seat.portraitCameraInitialPosition = parent == null ? at : parent.InverseTransformPoint(at);
			seat.portraitCameraInitialRotation = parent == null ? look : Quaternion.Inverse(parent.rotation) * look;
		}

		public void Home()
		{
			if (own != null) { own.localPosition = ownPosition; own.localRotation = ownTurn; }
			InternalSeat seat = agent.Seat;
			if (seat == null || seat.portraitCamera == null) return;
			seat.portraitCameraInitialPosition = homePosition;
			seat.portraitCameraInitialRotation = homeRotation;
			seat.portraitCamera.transform.localPosition = homePosition + seat.portraitOffset;
			seat.portraitCamera.transform.localRotation = homeRotation;
		}
	}
}
