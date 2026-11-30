using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using MegaCrit.Sts2.Core.Multiplayer.Game.Lobby;
using MegaCrit.Sts2.Core.Runs;

namespace RockPaperScissors.Patches;

// The net service is taken from the lobby, not RunManager.NetService: SetUpSavedMultiplayer is
// async, and RunManager.NetService isn't set yet when a prefix runs.
[HarmonyPatch(typeof(RunManager), nameof(RunManager.SetUpNewMultiplayer))]
public static class SetUpNewMultiplayerPatch
{
	public static void Prefix(StartRunLobby lobby)
	{
		RpsCoordinator.RegisterRun(lobby.NetService);
	}
}

[HarmonyPatch(typeof(RunManager), nameof(RunManager.SetUpSavedMultiplayer))]
public static class SetUpSavedMultiplayerPatch
{
	public static void Prefix(LoadRunLobby lobby)
	{
		RpsCoordinator.RegisterRun(lobby.NetService);
	}
}

[HarmonyPatch]
public static class SingleplayerSetUpPatch
{
	public static IEnumerable<MethodBase> TargetMethods()
	{
		yield return AccessTools.Method(typeof(RunManager), nameof(RunManager.SetUpNewSingleplayer));
		yield return AccessTools.Method(typeof(RunManager), nameof(RunManager.SetUpSavedSingleplayer));
		yield return AccessTools.Method(typeof(RunManager), nameof(RunManager.SetUpReplay));
		yield return AccessTools.Method(typeof(RunManager), nameof(RunManager.SetUpTest));
	}

	public static void Prefix()
	{
		RpsCoordinator.UnregisterRun();
	}
}

[HarmonyPatch(typeof(RunManager), nameof(RunManager.CleanUp))]
public static class RunCleanUpPatch
{
	public static void Prefix()
	{
		RpsCoordinator.UnregisterRun();
	}
}
