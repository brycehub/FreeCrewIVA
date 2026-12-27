using System.Collections.Generic;
using UnityEngine;

namespace FreeCrewIVA
{
	// One of the game's animations for kerbals outside, as a list of poses
	public class Clip
	{
		public const float Rate = 20;
		public float Length;
		public Quaternion[][] Turns; // per moment, per bone
		public Vector3[] Hips;

		public void Pose(float time, Quaternion[] turns, out Vector3 hips)
		{
			float at = Mathf.Repeat(time, Length) * Rate;
			int one = Mathf.Min((int)at, Turns.Length - 1), two = (one + 1) % Turns.Length;
			float part = at - (int)at;
			Quaternion[] a = Turns[one], b = Turns[two];
			for (int i = 0; i < turns.Length; ++i) turns[i] = Quaternion.Lerp(a[i], b[i], part);
			hips = Vector3.Lerp(Hips[one], Hips[two], part);
		}
	}

	// Kerbals in seats and kerbals outside have the same bones, but only the ones outside know how to walk and float.
	// So their animations are played on a set of bare bones nobody sees, and written down.
	public class Clips
	{
		static readonly Clips[] both = new Clips[2];

		public static Clips For(ProtoCrewMember.Gender gender)
		{
			int which = gender == ProtoCrewMember.Gender.Female ? 1 : 0;
			if (both[which] == null) both[which] = new Clips(which == 1 ? "kerbalEVAfemale" : "kerbalEVA");
			return both[which];
		}

		public readonly bool IsUsable;
		public Vector3 Nose = Vector3.forward; // where the face points, for the head's bone
		public Vector3 Crown = Vector3.up;
		public Quaternion? ClosedJaw;

		readonly GameObject puppet;
		readonly Dictionary<string, Transform> bones = new Dictionary<string, Transform>();
		readonly Dictionary<string, AnimationClip> source = new Dictionary<string, AnimationClip>();
		readonly Dictionary<string, Clip> ready = new Dictionary<string, Clip>();
		readonly List<KeyValuePair<Transform, Transform>> rest = new List<KeyValuePair<Transform, Transform>>();

		Clips(string partName)
		{
			AvailablePart part = PartLoader.getPartInfoByName(partName) ?? PartLoader.getPartInfoByName("kerbalEVA");
			Animation animation = part == null ? null : part.partPrefab.GetComponent<Animation>();
			if (animation == null) return;
			Transform joints = part.partPrefab.transform.Find("globalMove01");
			if (joints == null) return;
			puppet = new GameObject("FreeCrewIVA bones");
			Object.DontDestroyOnLoad(puppet);
			Copy(joints, puppet.transform);
			puppet.AddComponent<Animation>().playAutomatically = false;
			foreach (AnimationState state in animation) source[state.name] = state.clip;
			IsUsable = source.ContainsKey("idle") && source.ContainsKey("suspended") && bones.ContainsKey("bn_spA01");
			if (!IsUsable) return;
			Transform head;
			if (!bones.TryGetValue("bn_headPivot_a01", out head)) return;
			Rest();
			source["idle"].SampleAnimation(puppet, 0);
			Quaternion back = Quaternion.Inverse(head.rotation) * puppet.transform.rotation;
			Nose = back * Vector3.forward;
			Crown = back * Vector3.up;
			Transform jaw;
			if (bones.TryGetValue("bn_lowerJaw01", out jaw)) ClosedJaw = jaw.localRotation;
		}

		void Copy(Transform from, Transform parent)
		{
			if (from.name == "bn_jetpack01") return; // has arms of its own with the same names
			Transform copy = new GameObject(from.name).transform;
			copy.SetParent(parent, false);
			rest.Add(new KeyValuePair<Transform, Transform>(copy, from));
			if (!bones.ContainsKey(from.name)) bones[from.name] = copy;
			foreach (Transform child in from) if (child.name.StartsWith("bn_") || child.name.StartsWith("be_") || child.name == "joints01") Copy(child, copy);
		}

		void Rest()
		{
			foreach (KeyValuePair<Transform, Transform> pair in rest)
			{
				pair.Key.localPosition = pair.Value.localPosition;
				pair.Key.localRotation = pair.Value.localRotation;
				pair.Key.localScale = pair.Value.localScale;
			}
		}

		public bool Has(string name) { return source.ContainsKey(name); }
		public float Length(string name) { AnimationClip clip; return source.TryGetValue(name, out clip) ? clip.length : 1; }
		public bool IsReady(string name) { return ready.ContainsKey(name); }

		// The outside skeleton calls the upper arms "bn_l_arm01 1"
		Transform Bone(string name)
		{
			Transform bone;
			if (bones.TryGetValue(name + " 1", out bone) || bones.TryGetValue(name, out bone)) return bone;
			return null;
		}

		public Clip Get(string name, string[] names)
		{
			Clip clip;
			if (ready.TryGetValue(name, out clip)) return clip;
			AnimationClip animation;
			if (!source.TryGetValue(name, out animation)) animation = source["idle"];
			Transform[] from = new Transform[names.Length];
			for (int i = 0; i < names.Length; ++i) from[i] = Bone(names[i]);
			int count = Mathf.Max(1, Mathf.RoundToInt(animation.length * Clip.Rate));
			clip = new Clip { Length = count / Clip.Rate, Turns = new Quaternion[count][], Hips = new Vector3[count] };
			Rest();
			for (int moment = 0; moment < count; ++moment)
			{
				animation.SampleAnimation(puppet, moment / Clip.Rate);
				Quaternion[] turns = clip.Turns[moment] = new Quaternion[names.Length];
				for (int i = 0; i < names.Length; ++i) turns[i] = from[i] == null ? Quaternion.identity : from[i].localRotation;
				clip.Hips[moment] = bones["bn_spA01"].localPosition;
			}
			ready[name] = clip;
			return clip;
		}

		public bool Knows(string bone) { return Bone(bone) != null; }
	}
}
