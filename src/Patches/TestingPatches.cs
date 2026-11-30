using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Nodes.TreasureRooms;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Nodes.Screens.TreasureRoomRelic;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;

namespace RockPaperScissors.Patches;

/// <summary>
/// <c>--rps-test</c>: every room except bosses is a treasure room, including the run's first room
/// (normally Neow), so a fresh run opens straight onto a chest. Rooms are rolled on every game, so
/// every game in the lobby must be launched with the flag.
/// </summary>
[HarmonyPatch(typeof(RunManager), "RollRoomTypeFor")]
public static class AllTreasureRoomsPatch
{
	public static void Postfix(MapPointType pointType, ref RoomType __result)
	{
		if (TestFlags.AllRoomsAreTreasure && pointType != MapPointType.Boss)
		{
			__result = RoomType.Treasure;
		}
	}
}

/// <summary><c>--rps-test-vote N</c>: opens the chest by itself.</summary>
[HarmonyPatch(typeof(NTreasureRoom), nameof(NTreasureRoom._Ready))]
public static class AutoOpenChestPatch
{
	private static readonly AccessTools.FieldRef<NTreasureRoom, NTreasureButton> _chestButton = AccessTools.FieldRefAccess<NTreasureRoom, NTreasureButton>("_chestButton");

	public static void Postfix(NTreasureRoom __instance)
	{
		if (!TestFlags.AutoVote.HasValue)
		{
			return;
		}
		SceneTreeTimer timer = __instance.GetTree().CreateTimer(1.5);
		timer.Timeout += delegate
		{
			if (!GodotObject.IsInstanceValid(__instance) || !__instance.IsInsideTree())
			{
				return;
			}
			Log.Info("[RockPaperScissors] Test: opening the chest");
			AccessTools.Method(typeof(NTreasureRoom), "OnChestButtonReleased").Invoke(__instance, new object[] { _chestButton(__instance) });
		};
	}
}

/// <summary><c>--rps-test-vote N</c>: votes for relic N once the relics are on screen.</summary>
[HarmonyPatch(typeof(NTreasureRoomRelicCollection), nameof(NTreasureRoomRelicCollection.AnimIn))]
public static class AutoVotePatch
{
	public static void Postfix(NTreasureRoomRelicCollection __instance)
	{
		if (!TestFlags.AutoVote.HasValue)
		{
			return;
		}
		SceneTreeTimer timer = __instance.GetTree().CreateTimer(1.5);
		timer.Timeout += delegate
		{
			TreasureRoomRelicSynchronizer synchronizer = RunManager.Instance.TreasureRoomRelicSynchronizer;
			if (!GodotObject.IsInstanceValid(__instance) || synchronizer?.CurrentRelics == null || synchronizer.CurrentRelics.Count == 0)
			{
				return;
			}
			int index = System.Math.Min(TestFlags.AutoVote.Value, synchronizer.CurrentRelics.Count - 1);
			Log.Info($"[RockPaperScissors] Test: voting for relic {index}");
			synchronizer.PickRelicLocally(index);
		};
	}
}

/// <summary><c>--rps-test-embark N</c>: presses Embark once N players are in the lobby.</summary>
[HarmonyPatch(typeof(MegaCrit.Sts2.Core.Nodes.Screens.CharacterSelect.NCharacterSelectScreen), nameof(MegaCrit.Sts2.Core.Nodes.Screens.CharacterSelect.NCharacterSelectScreen.OnSubmenuOpened))]
public static class AutoEmbarkPatch
{
	public static void Postfix(MegaCrit.Sts2.Core.Nodes.Screens.CharacterSelect.NCharacterSelectScreen __instance)
	{
		if (TestFlags.AutoEmbarkPlayers.HasValue)
		{
			Poll(__instance, 0);
		}
	}

	private static void Poll(MegaCrit.Sts2.Core.Nodes.Screens.CharacterSelect.NCharacterSelectScreen screen, int attempt)
	{
		if (!GodotObject.IsInstanceValid(screen) || !screen.IsInsideTree() || attempt > 300)
		{
			return;
		}
		screen.GetTree().CreateTimer(1.0).Timeout += delegate
		{
			if (!GodotObject.IsInstanceValid(screen) || !screen.IsVisibleInTree())
			{
				return;
			}
			if (screen.Lobby != null && screen.Lobby.Players.Count >= TestFlags.AutoEmbarkPlayers!.Value)
			{
				Log.Info($"[RockPaperScissors] Test: embarking with {screen.Lobby.Players.Count} players");
				AccessTools.Method(screen.GetType(), "OnEmbarkPressed").Invoke(screen, new object?[] { null });
				return;
			}
			Poll(screen, attempt + 1);
		};
	}
}
