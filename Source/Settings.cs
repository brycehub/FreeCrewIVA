using UnityEngine;

namespace FreeCrewIVA
{
	// Settings.cfg, in the mod's folder
	public static class Settings
	{
		public static bool Enabled = true;
		public static bool OnTheLaunchPad = false;
		public static bool KeepPilotSeated = false;
		public static bool VisitOtherCabins = true;
		public static bool OpenDoors = true;
		public static bool MeetEachOther = true;
		public static bool Toys = true;
		public static float CalmSeconds = 4;
		public static float SeatsBeforeBurn = 30;

		static bool isLoaded;

		public static void Load()
		{
			if (isLoaded || GameDatabase.Instance == null) return;
			ConfigNode[] nodes = GameDatabase.Instance.GetConfigNodes("FREECREWIVA");
			if (nodes.Length == 0) return;
			isLoaded = true;
			ConfigNode node = nodes[0];
			node.TryGetValue("enabled", ref Enabled);
			node.TryGetValue("onTheLaunchPad", ref OnTheLaunchPad);
			node.TryGetValue("keepPilotSeated", ref KeepPilotSeated);
			node.TryGetValue("visitOtherCabins", ref VisitOtherCabins);
			node.TryGetValue("openDoors", ref OpenDoors);
			node.TryGetValue("meetEachOther", ref MeetEachOther);
			node.TryGetValue("toys", ref Toys);
			node.TryGetValue("calmSeconds", ref CalmSeconds);
			node.TryGetValue("seatsBeforeBurn", ref SeatsBeforeBurn);
			CalmSeconds = Mathf.Clamp(CalmSeconds, 1, 600);
		}
	}
}
