using System;
using FreeIva;
using HarmonyLib;
using UnityEngine;

[assembly: KSPAssembly("FreeCrewIVA", 0, 1, 1)]
[assembly: KSPAssemblyDependency("FreeIva", 0, 2, 0)]

namespace FreeCrewIVA
{
	[KSPAddon(KSPAddon.Startup.Instantly, true)]
	public class Boot : MonoBehaviour
	{
		public const string Version = "0.1.1";

		void Start()
		{
			Hook();
			Log(Version + " ready");
		}

		public static void Hook()
		{
			try { new Harmony("FreeCrewIVA").PatchAll(typeof(Boot).Assembly); }
			catch (Exception error) { Debug.LogError("[FreeCrewIVA] couldn't hook into the game: " + error); }
		}

		public static void Log(string text) { Debug.Log("[FreeCrewIVA] " + text); }
	}

	// The player looks through somebody's eyes: that kerbal is the player's now, and sits where the game expects
	[HarmonyPatch(typeof(CameraManager), "SetCameraIVA", new[] { typeof(Kerbal), typeof(bool) })]
	static class PlayerTakes
	{
		static void Prefix(Kerbal __0) { if (Crew.Instance != null) Crew.Instance.PlayerTakes(__0); }
	}

	// Walking around inside, look at someone who's up and press V to go on as them, right where they are.
	// FreeIva does that for kerbals in their seats, so it's told that the seat is what you're looking at.
	[HarmonyPatch(typeof(KerbalIvaAddon), "TargetSeats")]
	static class LookAtSomeone
	{
		static void Postfix(KerbalIvaAddon __instance)
		{
			if (Crew.Instance == null || InternalCamera.Instance == null) return;
			if (__instance.TargetedSeat != null && (!__instance.TargetedSeat.taken || __instance.TargetedSeat.crew == __instance.ActiveKerbal)) return;
			Agent agent = Crew.Instance.InView(InternalCamera.Instance.transform, 1.6f);
			if (agent != null) __instance.TargetedSeat = agent.Seat;
			else if (__instance.TargetedSeat != null && Crew.Instance.IsUp(__instance.TargetedSeat.crew)) __instance.TargetedSeat = null; // an empty seat whose owner is somewhere else
			else return;
			if (agent != null) ScreenMessages.PostScreenMessage(KSP.Localization.Localizer.Format("#FreeIVA_Message_CamerSwitchtoKerbal", GameSettings.CAMERA_NEXT.primary, agent.Crew.name), 0.1f, ScreenMessageStyle.LOWER_CENTER);
		}
	}

	// Where the player was walking around as this kerbal, so they can go on from there by themselves
	[HarmonyPatch(typeof(KerbalIvaAddon), "ReturnToSeatInternal")]
	static class PlayerLeaves
	{
		static void Prefix(KerbalIvaAddon __instance)
		{
			if (Crew.Instance == null || __instance.buckled || __instance.KerbalIva == null || __instance.ActiveKerbal == null) return;
			Crew.Instance.PlayerWas(__instance.ActiveKerbal, __instance.KerbalIva.CameraAnchor);
		}
	}
}
