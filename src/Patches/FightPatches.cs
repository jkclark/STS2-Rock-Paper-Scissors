using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.TreasureRelicPicking;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Screens.TreasureRoomRelic;
using RockPaperScissors.Core;
using RockPaperScissors.UI;

namespace RockPaperScissors.Patches;

/// <summary>In a real multiplayer run, relic fights come back undecided; the players decide them on the treasure screen.</summary>
[HarmonyPatch(typeof(RelicPickingResult), nameof(RelicPickingResult.GenerateRelicFight))]
public static class GenerateRelicFightPatch
{
	public static bool Prefix(List<Player> players, RelicModel relic, int relicIndex, ref RelicPickingResult __result)
	{
		if (!RpsCoordinator.IsActive)
		{
			return true;
		}
		__result = RpsCoordinator.StageFight(players, relic, relicIndex);
		return false;
	}
}

/// <summary>Watches each synchronizer's results before the treasure screen does (it subscribes later, in _Ready).</summary>
[HarmonyPatch]
public static class SynchronizerConstructorPatch
{
	public static IEnumerable<MethodBase> TargetMethods()
	{
		return AccessTools.GetDeclaredConstructors(typeof(TreasureRoomRelicSynchronizer)).Where(c => !c.IsStatic);
	}

	public static void Postfix(TreasureRoomRelicSynchronizer __instance)
	{
		RpsCoordinator.Subscribe(__instance);
	}
}

[HarmonyPatch(typeof(TreasureRoomRelicSynchronizer), nameof(TreasureRoomRelicSynchronizer.BeginRelicPicking))]
public static class BeginRelicPickingPatch
{
	public static void Prefix(TreasureRoomRelicSynchronizer __instance)
	{
		RpsCoordinator.Subscribe(__instance);
		RpsCoordinator.ResetTreasure();
	}
}

/// <summary>Plays the mod's interactive fights instead of vanilla's pre-rolled ones.</summary>
[HarmonyPatch(typeof(NHandImageCollection), nameof(NHandImageCollection.DoFight))]
public static class DoFightPatch
{
	public static bool Prefix(NHandImageCollection __instance, RelicPickingResult result, NTreasureRoomRelicHolder holder, ref Task __result)
	{
		RpsSession? session = RpsCoordinator.CurrentSession;
		RpsFight? fight = RpsCoordinator.GetFight(result);
		if (session == null || fight == null)
		{
			return true;
		}
		__result = InteractiveFight.Run(__instance, result, holder, session, fight);
		return false;
	}
}

/// <summary>
/// The cursor is hidden during shared relic picking (each player's hand follows their mouse
/// instead). The hands are frozen during a fight, so bring the cursor back while there are buttons
/// to click. The game re-applies its choice whenever any player's input changes, hence a postfix.
/// </summary>
[HarmonyPatch(typeof(NHandImageCollection), "UpdateHandVisibility")]
public static class CursorPatch
{
	public static void Postfix()
	{
		if (RpsOverlay.WantsCursor)
		{
			NGame.Instance?.CursorManager.SetCursorShown(show: true);
		}
	}
}

/// <summary>
/// With controller navigation, focusing anything other than a relic sends the local hand away;
/// that would yank it out of the fight when a fight button takes focus.
/// </summary>
[HarmonyPatch(typeof(NHandImageCollection), "ProcessGuiFocus")]
public static class FocusPatch
{
	public static bool Prefix(Control focusedControl)
	{
		return !RpsOverlay.Owns(focusedControl);
	}
}
