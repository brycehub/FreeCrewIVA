using UnityEngine;

namespace FreeCrewIVA
{
	// The few small objects they carry around, made of simple shapes
	public static class Toys
	{
		static Material[] paints;
		static readonly Color[] colors = { new Color(0.85f, 0.32f, 0.12f), new Color(0.93f, 0.9f, 0.78f), new Color(0.72f, 0.5f, 0.2f), new Color(0.1f, 0.11f, 0.13f), new Color(0.6f, 0.63f, 0.68f), new Color(0.35f, 0.8f, 0.75f) };

		static Material Paint(int which)
		{
			if (paints == null) paints = new Material[colors.Length];
			if (paints[which] == null)
			{
				Shader shader = which == 5 ? Shader.Find("KSP/Unlit") : null;
				paints[which] = new Material(shader ?? Shader.Find("KSP/Diffuse"));
				Texture2D plain = new Texture2D(1, 1, TextureFormat.RGB24, false);
				plain.SetPixel(0, 0, colors[which]);
				plain.Apply();
				paints[which].mainTexture = plain;
			}
			return paints[which];
		}

		static void Shape(Transform parent, PrimitiveType type, int paint, Vector3 at, Vector3 size, Vector3 turn)
		{
			GameObject shape = GameObject.CreatePrimitive(type);
			Object.DestroyImmediate(shape.GetComponent<Collider>());
			shape.layer = 16;
			shape.transform.SetParent(parent, false);
			shape.transform.localPosition = at;
			shape.transform.localRotation = Quaternion.Euler(turn);
			shape.transform.localScale = size;
			shape.GetComponent<MeshRenderer>().sharedMaterial = Paint(paint);
		}

		public static GameObject Make(string what)
		{
			GameObject toy = new GameObject("FreeCrewIVA " + what) { layer = 16 };
			Transform root = toy.transform;
			switch (what)
			{
				case "snacks":
					Shape(root, PrimitiveType.Cube, 0, new Vector3(0, 0.035f, 0), new Vector3(0.075f, 0.095f, 0.028f), Vector3.zero);
					Shape(root, PrimitiveType.Cube, 1, new Vector3(0, 0.035f, 0), new Vector3(0.056f, 0.036f, 0.0295f), Vector3.zero);
					Shape(root, PrimitiveType.Cube, 0, new Vector3(0, -0.017f, 0), new Vector3(0.08f, 0.012f, 0.008f), Vector3.zero);
					break;
				case "bite":
					Shape(root, PrimitiveType.Sphere, 2, Vector3.zero, new Vector3(0.024f, 0.017f, 0.021f), Vector3.zero);
					break;
				case "tablet":
					Shape(root, PrimitiveType.Cube, 3, Vector3.zero, new Vector3(0.15f, 0.105f, 0.009f), Vector3.zero);
					Shape(root, PrimitiveType.Cube, 5, new Vector3(0, 0, -0.0022f), new Vector3(0.132f, 0.088f, 0.0085f), Vector3.zero);
					break;
				case "handle": // long bar around x, short stem: its middle axis is y
					Shape(root, PrimitiveType.Cylinder, 4, new Vector3(0, 0, 0.012f), new Vector3(0.014f, 0.055f, 0.014f), new Vector3(0, 0, 90));
					Shape(root, PrimitiveType.Cylinder, 0, new Vector3(0, 0, -0.022f), new Vector3(0.016f, 0.034f, 0.016f), new Vector3(90, 0, 0));
					break;
				case "wrench":
					Shape(root, PrimitiveType.Cube, 4, new Vector3(0, 0.03f, 0), new Vector3(0.014f, 0.1f, 0.007f), Vector3.zero);
					Shape(root, PrimitiveType.Cube, 4, new Vector3(-0.012f, 0.088f, 0), new Vector3(0.011f, 0.028f, 0.009f), new Vector3(0, 0, 12));
					Shape(root, PrimitiveType.Cube, 4, new Vector3(0.012f, 0.088f, 0), new Vector3(0.011f, 0.028f, 0.009f), new Vector3(0, 0, -12));
					break;
			}
			return toy;
		}

		// Between the fingers, upright as seen from the kerbal
		public static GameObject InHand(Agent agent, int side, string what)
		{
			GameObject toy = Make(what);
			toy.transform.SetParent(agent.Body.Hand(side), true);
			toy.transform.position = agent.Body.HandAt(side);
			toy.transform.rotation = agent.Body.Root.rotation;
			return toy;
		}
	}
}
