using System.Collections.Generic;
using UnityEngine;

namespace FreeCrewIVA
{
	// The bones of one kerbal. The game's own animation keeps the face alive, everything below the head gets a new pose.
	public class Body
	{
		public readonly Kerbal Kerbal;
		public readonly Transform Root;
		public readonly bool IsUsable;

		readonly Clips clips;
		readonly string[] names;
		readonly Transform[] bones;
		readonly bool[] isLeg;
		readonly Quaternion[] kept, given;
		Vector3 keptHips, givenHips;
		readonly Transform hips, neck, head, jaw, jawEnd;
		readonly Transform[] arm = new Transform[2], elbow = new Transform[2], wrist = new Transform[2], tip = new Transform[2];
		readonly SkinnedMeshRenderer[] skins;
		readonly SkinnedMeshRenderer suit;
		Quaternion closedJaw;
		float jawSign = 1;
		bool wasEating;

		// what to play: the whole body, and maybe something else from the waist up
		class Track
		{
			public Clip Clip;
			public string Name;
			public float Time, Speed = 1;
		}
		Track whole = new Track(), before = new Track(), upper = new Track(), upperBefore = new Track();
		float fade = 1, fadeSpeed = 4, upperFade = 1, upperWeight, upperWeightBefore;
		readonly Quaternion[] poseA, poseB;

		// what to look at (world space), or nothing
		public Vector3? Target;
		public float Nod; // up and down, degrees
		Quaternion glance = Quaternion.identity;
		float interest;

		public float Mouth; // how far open for something to eat, 0 to 1
		public readonly Vector3[] Reach = new Vector3[2]; // where the hands go: left, right (world space)
		public readonly float[] ReachWeight = new float[2];

		public Body(Kerbal kerbal, ProtoCrewMember.Gender gender)
		{
			Kerbal = kerbal;
			Root = kerbal.transform;
			clips = Clips.For(gender);
			skins = kerbal.GetComponentsInChildren<SkinnedMeshRenderer>(true);
			foreach (SkinnedMeshRenderer skin in skins) if (suit == null || skin.name.StartsWith("body")) suit = skin;
			Transform joints = kerbal.transform.Find("globalMove01/joints01");
			if (joints == null || !clips.IsUsable) return;
			List<Transform> all = new List<Transform>();
			Gather(joints, all);
			List<string> allNames = new List<string>();
			foreach (Transform bone in all) allNames.Add(bone.name);
			names = allNames.ToArray();
			bones = all.ToArray();
			kept = new Quaternion[bones.Length];
			given = new Quaternion[bones.Length];
			poseA = new Quaternion[bones.Length];
			poseB = new Quaternion[bones.Length];
			isLeg = new bool[bones.Length];
			for (int i = 0; i < bones.Length; ++i)
			{
				string name = names[i];
				isLeg[i] = name == "bn_spA01" || name.Contains("_hip") || name.Contains("_knee") || name.Contains("_foot") || name.Contains("_ball");
				if (name == "bn_spA01") hips = bones[i];
				if (name == "bn_neck01") neck = bones[i];
				if (name == "bn_headPivot_a01") head = bones[i];
				for (int side = 0; side < 2; ++side)
				{
					string start = side == 0 ? "bn_l_" : "bn_r_";
					if (name == start + "arm01") arm[side] = bones[i];
					if (name == start + "elbow_a01") elbow[side] = bones[i];
					if (name == start + "wrist01") wrist[side] = bones[i];
					if (name == start + "mid_b01") tip[side] = bones[i];
				}
				kept[i] = given[i] = bones[i].localRotation;
			}
			if (hips == null || neck == null || head == null || arm[0] == null || arm[1] == null || wrist[0] == null || wrist[1] == null) return;
			keptHips = givenHips = hips.localPosition;
			foreach (Transform below in head.GetComponentsInChildren<Transform>(true))
			{
				if (below.name == "bn_lowerJaw01") jaw = below;
				if (below.name == "be_lowerJawEnd01") jawEnd = below;
			}
			if (jaw != null && jawEnd != null)
			{
				closedJaw = clips.ClosedJaw ?? jaw.localRotation; // from the game's model, whoever is talking right now
				// open is where the chin moves away from the top of the head
				Vector3 crown = head.TransformDirection(clips.Crown), chin = jawEnd.position - jaw.position;
				Vector3 turned = Quaternion.AngleAxis(20, jaw.forward) * chin;
				jawSign = Vector3.Dot(turned - chin, crown) < 0 ? 1 : -1;
			}
			IsUsable = true;
		}

		void Gather(Transform from, List<Transform> all)
		{
			foreach (Transform child in from)
			{
				if (child.name.StartsWith("bn_") && clips.Knows(child.name)) all.Add(child);
				if (child.name != "bn_headPivot_a01") Gather(child, all); // the face is the game's
			}
		}

		public bool IsSettling { get { return interest > 0.01f; } }
		public bool Has(string name) { return clips.Has(name); }
		public string Playing { get { return whole.Name; } }

		// Writing down an animation takes a few milliseconds, so not in the frame where it's needed
		public bool Prepare(string name)
		{
			if (!clips.Has(name) || clips.IsReady(name)) return false;
			clips.Get(name, names);
			return true;
		}

		public void Play(string name, float speed = 1, float seconds = 0.35f, bool fromStart = false)
		{
			if (whole.Name == name) { whole.Speed = speed; return; }
			before = whole;
			whole = new Track { Name = name, Clip = clips.Get(name, names), Speed = speed, Time = fromStart ? 0 : Random.value * 3 };
			fade = before.Clip == null ? 1 : 0;
			fadeSpeed = 1 / Mathf.Max(0.05f, seconds);
		}

		// From the waist up only; nothing to go back to the whole body's animation
		public void Upper(string name, float speed = 1)
		{
			if (upper.Name == name) { upper.Speed = speed; return; }
			upperBefore = upper;
			upperWeightBefore = upperWeight;
			upper = new Track { Name = name, Clip = name == null ? null : clips.Get(name, names), Speed = speed };
			upperFade = 0;
		}

		public float UpperLength { get { return upper.Clip == null ? 0 : upper.Clip.Length; } }

		public Vector3 HeadAt { get { return head.position + head.TransformDirection(clips.Crown) * 0.12f * Root.lossyScale.y; } }
		public Vector3 MouthAt { get { return head.position + (head.TransformDirection(clips.Nose) * 0.17f + head.TransformDirection(clips.Crown) * 0.06f) * Root.lossyScale.y; } }
		public Vector3 HandAt(int side) { return tip[side] != null ? tip[side].position : wrist[side].position; }
		public Transform Hand(int side) { return wrist[side]; }
		public Vector3 Shoulder(int side) { return arm[side].position; }
		public bool IsVisible { get { return suit == null || suit.isVisible; } }

		public void ShowHelmet(bool show)
		{
			if (Kerbal.helmetTransform != null && Kerbal.helmetTransform.gameObject.activeSelf != show) Kerbal.helmetTransform.gameObject.SetActive(show);
		}

		// Legs that stretch out of the seat's box would vanish at the edge of the screen
		public void Loosen(bool isOut)
		{
			foreach (SkinnedMeshRenderer skin in skins)
			{
				if (skin == null) continue;
				skin.updateWhenOffscreen = isOut;
				if (isOut) skin.enabled = true; // FreeIva hides whoever the player walks around as, and may not have shown them again
			}
		}

		static void Advance(Track track, float dt) { if (track.Clip != null) track.Time += dt * track.Speed; }

		// After the game's animation: weight 0 leaves the pose in the seat alone, 1 is all ours
		public void Apply(float weight, float dt)
		{
			for (int i = 0; i < bones.Length; ++i) if (bones[i].localRotation != given[i]) kept[i] = bones[i].localRotation;
			if (hips.localPosition != givenHips) keptHips = hips.localPosition;

			Advance(whole, dt);
			Advance(before, dt);
			Advance(upper, dt);
			Advance(upperBefore, dt);
			fade = Mathf.Min(1, fade + dt * fadeSpeed);
			upperFade = Mathf.Min(1, upperFade + dt * 4);
			upperWeight = Mathf.MoveTowards(upperWeight, upper.Clip == null ? 0 : 1, dt * 4);

			if (weight > 0 && whole.Clip != null)
			{
				Vector3 hipsNow, hipsThen;
				whole.Clip.Pose(whole.Time, poseA, out hipsNow);
				if (fade < 1 && before.Clip != null)
				{
					float part = Mathf.SmoothStep(0, 1, fade);
					before.Clip.Pose(before.Time, poseB, out hipsThen);
					for (int i = 0; i < bones.Length; ++i) poseA[i] = Quaternion.Slerp(poseB[i], poseA[i], part);
					hipsNow = Vector3.Lerp(hipsThen, hipsNow, part);
				}
				Vector3 unused;
				if (upperFade < 1 && upperBefore.Clip != null)
				{
					upperBefore.Clip.Pose(upperBefore.Time, poseB, out unused);
					for (int i = 0; i < bones.Length; ++i) if (!isLeg[i]) poseA[i] = Quaternion.Slerp(poseA[i], poseB[i], upperWeightBefore * (1 - upperFade));
				}
				if (upper.Clip != null)
				{
					upper.Clip.Pose(upper.Time, poseB, out unused);
					for (int i = 0; i < bones.Length; ++i) if (!isLeg[i]) poseA[i] = Quaternion.Slerp(poseA[i], poseB[i], upperWeight);
				}
				for (int i = 0; i < bones.Length; ++i) bones[i].localRotation = Quaternion.Slerp(kept[i], poseA[i], weight);
				hips.localPosition = Vector3.Lerp(keptHips, hipsNow, weight);
			}
			else
			{
				for (int i = 0; i < bones.Length; ++i) if (bones[i].localRotation != kept[i]) bones[i].localRotation = kept[i];
				hips.localPosition = keptHips;
			}

			Look(dt);
			for (int side = 0; side < 2; ++side) if (ReachWeight[side] > 0.01f) Grab(side);
			for (int i = 0; i < bones.Length; ++i) given[i] = bones[i].localRotation;
			givenHips = hips.localPosition;
			Chew();
		}

		void Look(float dt)
		{
			interest = Mathf.MoveTowards(interest, Target.HasValue ? 1 : 0, dt * 2.5f);
			Quaternion wanted = Quaternion.identity;
			if (Target.HasValue)
			{
				Vector3 way = Target.Value - (head.position + head.TransformDirection(clips.Crown) * 0.1f), nose = head.TransformDirection(clips.Nose);
				if (way.sqrMagnitude > 0.0001f)
				{
					wanted = Quaternion.RotateTowards(Quaternion.identity, Quaternion.FromToRotation(nose, way), 70);
					wanted = Quaternion.Inverse(Root.rotation) * wanted * Root.rotation; // kept in the kerbal's own space, so turning around doesn't shake the head
				}
			}
			glance = Quaternion.Slerp(glance, wanted, 1 - Mathf.Exp(-dt * 5));
			if (interest <= 0.01f && Mathf.Abs(Nod) < 0.1f) return;
			Quaternion turn = Root.rotation * Quaternion.Slerp(Quaternion.identity, glance, interest) * Quaternion.Euler(Nod, 0, 0) * Quaternion.Inverse(Root.rotation);
			Quaternion part = Quaternion.Slerp(Quaternion.identity, turn, 0.4f);
			neck.rotation = part * neck.rotation;
			head.rotation = turn * Quaternion.Inverse(part) * head.rotation;
		}

		// Two bones and a hand: bend the elbow until the distance is right, then swing the arm there
		void Grab(int side)
		{
			Vector3 shoulder = arm[side].position, joint = elbow[side].position, end = wrist[side].position;
			float hand = Vector3.Distance(end, HandAt(side));
			Vector3 way = Reach[side] - shoulder;
			Vector3 goal = Reach[side] - way.normalized * hand;
			goal = Vector3.Lerp(end, goal, Mathf.SmoothStep(0, 1, ReachWeight[side]));
			float upperArm = Vector3.Distance(shoulder, joint), foreArm = Vector3.Distance(joint, end);
			float length = Mathf.Clamp(Vector3.Distance(shoulder, goal), Mathf.Abs(upperArm - foreArm) + 0.005f, upperArm + foreArm - 0.002f);
			Vector3 axis = Vector3.Cross(shoulder - joint, end - joint);
			if (axis.sqrMagnitude < 1e-8f) axis = Root.right;
			float now = Vector3.Angle(shoulder - joint, end - joint);
			float cosine = (upperArm * upperArm + foreArm * foreArm - length * length) / (2 * upperArm * foreArm);
			float bend = Mathf.Acos(Mathf.Clamp(cosine, -1, 1)) * Mathf.Rad2Deg;
			elbow[side].rotation = Quaternion.AngleAxis(bend - now, axis.normalized) * elbow[side].rotation;
			arm[side].rotation = Quaternion.FromToRotation(wrist[side].position - shoulder, goal - shoulder) * arm[side].rotation;
			// the hand points where the arm goes
			Vector3 fingers = HandAt(side) - wrist[side].position;
			if (fingers.sqrMagnitude > 1e-8f) wrist[side].rotation = Quaternion.Slerp(Quaternion.identity, Quaternion.FromToRotation(fingers, way), 0.8f * ReachWeight[side]) * wrist[side].rotation;
		}

		void Chew()
		{
			bool isEating = Mouth > 0.01f;
			if (jaw == null || (!isEating && !wasEating)) return; // otherwise the mouth belongs to the game, and to Lonapse when they talk
			// always from the same closed mouth: what's there now may be Lonapse's, and would add up bite by bite
			jaw.localRotation = isEating ? closedJaw * Quaternion.AngleAxis(jawSign * 24 * Mouth, Vector3.forward) : closedJaw;
			wasEating = isEating;
		}

		// Back to what the game had
		public void Restore()
		{
			if (!IsUsable || hips == null) return;
			for (int i = 0; i < bones.Length; ++i) if (bones[i] != null) bones[i].localRotation = given[i] = kept[i];
			hips.localPosition = givenHips = keptHips;
			if (jaw != null && wasEating) jaw.localRotation = closedJaw;
			wasEating = false;
			ShowHelmet(true);
			Loosen(false);
			ReachWeight[0] = ReachWeight[1] = Mouth = Nod = 0;
			Target = null;
		}
	}
}
