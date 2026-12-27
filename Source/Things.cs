using System.Collections.Generic;
using System.Text.RegularExpressions;
using FreeIva;
using UnityEngine;

namespace FreeCrewIVA
{
	public enum Kind { Window, Panel, Device, Nature, Storage, Wall }

	// Something in a cabin that a kerbal can go to
	public class Thing
	{
		public Kind Kind;
		public string Name;
		public Vector3 At, Inward; // the place's space
		public float Size = 0.2f;
		public readonly List<Vector3> Buttons = new List<Vector3>();
		public Agent User;
	}

	public static class Things
	{
		static readonly Regex panels = new Regex("switch|button|knob|throttle|panel|mfd|monitor|screen|display|console|keyboard|navball|altimeter|gauge|indicator|compass|vsi|radar|laptop|computer|joystick", RegexOptions.IgnoreCase);
		static readonly Regex nature = new Regex("plant|garden|tomato|fern|flower|aqua|fish|greenhouse|algae|cactus", RegexOptions.IgnoreCase);
		static readonly Regex storage = new Regex("locker|bag|box|container|crate|drawer|cabinet|food|barrel|toolbox|extinguisher|rack|suit", RegexOptions.IgnoreCase);
		static readonly Regex nothing = new Regex("hatch|seat|harness|rail|ladder|invisible|blocker|light|label|sticker", RegexOptions.IgnoreCase);

		class Pane { public Vector3 At, Way; public float Area, Size; }
		static readonly Dictionary<int, List<Pane>> known = new Dictionary<int, List<Pane>>(); // by mesh, windows don't change

		public static void Find(Place place)
		{
			place.Stuff.Clear();
			foreach (InternalModel cabin in place.Cabins)
			{
				if (cabin == null) continue;
				Vector3 center = Center(cabin);
				Props(place, cabin, center);
				Windows(place, cabin, center);
				Devices(place, cabin);
			}
		}

		public static Vector3 Center(InternalModel cabin)
		{
			Bounds all = new Bounds();
			bool isFirst = true;
			foreach (Collider collider in cabin.GetComponentsInChildren<Collider>())
			{
				if (collider.gameObject.layer != 16 || collider.isTrigger || !(collider is MeshCollider)) continue;
				if (isFirst) all = collider.bounds;
				else all.Encapsulate(collider.bounds);
				isFirst = false;
			}
			return isFirst ? cabin.transform.position : all.center;
		}

		static void Props(Place place, InternalModel cabin, Vector3 center)
		{
			foreach (InternalProp prop in cabin.props)
			{
				if (prop == null || string.IsNullOrEmpty(prop.propName) || !prop.gameObject.activeInHierarchy || nothing.IsMatch(prop.propName)) continue;
				Kind kind;
				if (nature.IsMatch(prop.propName)) kind = Kind.Nature;
				else if (panels.IsMatch(prop.propName)) kind = Kind.Panel;
				else if (storage.IsMatch(prop.propName)) kind = Kind.Storage;
				else continue;
				Vector3 at = prop.transform.position;
				Renderer picture = prop.GetComponentInChildren<Renderer>();
				if (picture != null && picture.bounds.size.magnitude < 2) at = picture.bounds.center;
				Add(place, kind, prop.propName, at, center);
			}
		}

		static void Add(Place place, Kind kind, string name, Vector3 world, Vector3 center)
		{
			Vector3 at = place.In(world);
			foreach (Thing other in place.Stuff) // buttons next to each other are one panel
			{
				if (other.Kind != kind || Vector3.Distance(other.At, at) > 0.3f) continue;
				other.Buttons.Add(at);
				return;
			}
			Thing thing = new Thing { Kind = kind, Name = name, At = at, Inward = place.InWay((center - world).normalized) };
			thing.Buttons.Add(at);
			place.Stuff.Add(thing);
		}

		// FreeBuildIVA's equipment: the real part sits out of sight in the same spot as what's in the cabin
		static void Devices(Place place, InternalModel cabin)
		{
			if (cabin.part == null || cabin.part.internalModel != cabin) return;
			Vector3 center = Center(cabin);
			foreach (Part part in cabin.part.children)
			{
				PartModule module = part.Modules.Contains("ModuleCabinDevice") ? part.Modules["ModuleCabinDevice"] : null;
				if (module == null || module.Fields["inside"] == null || string.IsNullOrEmpty(module.Fields.GetValue("inside") as string)) continue;
				if (part.CrewCapacity > 0) continue; // a freezer: nobody plays with that
				Vector3 at = InternalSpace.WorldToInternal(part.transform.position);
				string name = part.partInfo.name;
				Kind kind = Regex.IsMatch(name, "garden|aqua|green", RegexOptions.IgnoreCase) ? Kind.Nature : Kind.Device;
				Vector3 up = InternalSpace.WorldToInternal(part.transform.rotation) * Vector3.up;
				Thing thing = new Thing { Kind = kind, Name = name, At = place.In(at + up * 0.15f), Inward = place.InWay((center - at).normalized), Size = 0.5f };
				place.Stuff.Add(thing);
			}
		}

		// Windows have no name anybody could count on, but FreeIva draws them in a special order. Several can be one mesh.
		static void Windows(Place place, InternalModel cabin, Vector3 center)
		{
			foreach (MeshRenderer renderer in cabin.GetComponentsInChildren<MeshRenderer>())
			{
				if (renderer.sharedMaterial == null || renderer.GetComponentInParent<FreeIvaHatch>() != null) continue;
				string name = renderer.name.ToLowerInvariant();
				bool isWindow = renderer.sharedMaterial.renderQueue == InternalModuleFreeIva.WINDOW_RENDER_QUEUE || ((name.Contains("window") || name.Contains("glass")) && !name.Contains("frame") && renderer.GetComponentInParent<InternalProp>() == null);
				if (!isWindow || renderer.sharedMaterial.shader.name == "DepthMask") continue;
				MeshFilter filter = renderer.GetComponent<MeshFilter>();
				if (filter == null || filter.sharedMesh == null) continue;
				foreach (Pane pane in Panes(filter.sharedMesh))
				{
					Vector3 at = renderer.transform.TransformPoint(pane.At), way = renderer.transform.TransformDirection(pane.Way).normalized;
					if (pane.Area * renderer.transform.lossyScale.sqrMagnitude / 3 < 0.008f || pane.Size < 0.12f) continue;
					if (Vector3.Dot(way, center - at) < 0) way = -way;
					Vector3 here = place.In(at);
					bool isKnown = false;
					foreach (Thing other in place.Stuff) isKnown |= other.Kind == Kind.Window && Vector3.Distance(other.At, here) < 0.25f; // both sides of the same glass
					if (!isKnown) place.Stuff.Add(new Thing { Kind = Kind.Window, Name = renderer.name, At = here, Inward = place.InWay(way), Size = pane.Size });
				}
			}
		}

		static List<Pane> Panes(Mesh mesh)
		{
			List<Pane> panes;
			if (known.TryGetValue(mesh.GetInstanceID(), out panes)) return panes;
			known[mesh.GetInstanceID()] = panes = new List<Pane>();
			if (!mesh.isReadable)
			{
				Vector3 size = mesh.bounds.size;
				int thin = size.x < size.y && size.x < size.z ? 0 : size.y < size.z ? 1 : 2;
				Vector3 way = Vector3.zero;
				way[thin] = 1;
				if (size[thin] < 0.2f) panes.Add(new Pane { At = mesh.bounds.center, Way = way, Area = size[(thin + 1) % 3] * size[(thin + 2) % 3], Size = Mathf.Min(size[(thin + 1) % 3], size[(thin + 2) % 3]) });
				return panes;
			}
			Vector3[] points = mesh.vertices;
			int[] corners = mesh.triangles;
			if (points.Length > 4000) return panes;
			// corners in the same spot belong together, and so do triangles that share one
			int[] group = new int[points.Length];
			Dictionary<Vector3, int> spots = new Dictionary<Vector3, int>();
			for (int i = 0; i < points.Length; ++i)
			{
				Vector3 rounded = new Vector3(Mathf.Round(points[i].x * 200), Mathf.Round(points[i].y * 200), Mathf.Round(points[i].z * 200));
				int first;
				if (!spots.TryGetValue(rounded, out first)) spots[rounded] = first = i;
				group[i] = first;
			}
			for (int i = 0; i + 2 < corners.Length; i += 3)
			{
				int a = Top(group, corners[i]);
				group[Top(group, corners[i + 1])] = a;
				group[Top(group, corners[i + 2])] = a;
			}
			Dictionary<int, Pane> sums = new Dictionary<int, Pane>();
			Dictionary<int, Bounds> boxes = new Dictionary<int, Bounds>();
			for (int i = 0; i + 2 < corners.Length; i += 3)
			{
				Vector3 a = points[corners[i]], b = points[corners[i + 1]], c = points[corners[i + 2]], cross = Vector3.Cross(b - a, c - a);
				float area = cross.magnitude / 2;
				int id = Top(group, corners[i]);
				Pane pane;
				if (!sums.TryGetValue(id, out pane)) { sums[id] = pane = new Pane(); boxes[id] = new Bounds(a, Vector3.zero); }
				if (Vector3.Dot(cross, pane.Way) < 0) cross = -cross; // glass with two sides would cancel itself out
				pane.Way += cross;
				pane.At += (a + b + c) / 3 * area;
				pane.Area += area;
				Bounds box = boxes[id];
				box.Encapsulate(a);
				box.Encapsulate(b);
				box.Encapsulate(c);
				boxes[id] = box;
			}
			foreach (KeyValuePair<int, Pane> pair in sums)
			{
				Pane pane = pair.Value;
				if (pane.Area < 1e-6f) continue;
				pane.At /= pane.Area;
				Vector3 size = boxes[pair.Key].size;
				pane.Size = Mathf.Max(size.x, Mathf.Max(size.y, size.z));
				panes.Add(pane);
			}
			return panes;
		}

		static int Top(int[] group, int i)
		{
			while (group[i] != i) i = group[i] = group[group[i]];
			return i;
		}
	}
}
