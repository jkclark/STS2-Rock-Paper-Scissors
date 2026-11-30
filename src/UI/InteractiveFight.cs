using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.TreasureRelicPicking;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.Screens.TreasureRoomRelic;
using MegaCrit.Sts2.Core.Platform;
using MegaCrit.Sts2.Core.Runs;
using RockPaperScissors.Core;

namespace RockPaperScissors.UI;

/// <summary>
/// Plays one relic fight on the treasure screen, in place of NHandImageCollection.DoFight. Each
/// round the fighters get rock/paper/scissors buttons and a countdown; once the host has decided the
/// round, the hands throw the chosen moves with the same animation vanilla uses. Rounds after too
/// many ties in a row are rolled by the host and just animate.
/// </summary>
public static class InteractiveFight
{
	/// <summary>How long after a round starts a <c>--rps-test-moves</c> move is thrown.</summary>
	private const double ScriptedMoveDelay = 0.6;

	private static readonly string RandomTitle = $"{RpsRules.MaxManualTies} ties in a row!";

	private const string RandomStatus = "The rest of this fight is decided at random.";

	private static readonly AccessTools.FieldRef<NHandImageCollection, CancellationTokenSource> _handsCts = AccessTools.FieldRefAccess<NHandImageCollection, CancellationTokenSource>("_cts");

	public static async Task Run(NHandImageCollection hands, RelicPickingResult result, NTreasureRoomRelicHolder holder, RpsSession session, RpsFight fight)
	{
		CancellationToken ct = _handsCts(hands).Token;
		Player? localPlayer = LocalContext.GetMe(result.fight!.playersInvolved[0].RunState.Players);
		if (localPlayer == null)
		{
			Log.Error("[RockPaperScissors] No local player for the relic fight");
			return;
		}
		RpsOverlay overlay = RpsOverlay.Create(hands.GetParent(), localPlayer);
		try
		{
			for (int round = 0; ; round++)
			{
				if (fight.State.NextRound <= round)
				{
					if (fight.State.NextRoundIsRandom)
					{
						overlay.ShowMessage(RandomTitle, RandomStatus);
						while (fight.State.NextRound <= round)
						{
							await hands.AwaitProcessFrame(ct);
						}
					}
					else
					{
						await PlayRound(hands, overlay, session, fight, round, ct);
					}
				}
				RoundOutcome outcome = fight.State.Rounds[round];
				if (outcome.WasManual)
				{
					overlay.Hide();
				}
				else
				{
					// The host rolls these instantly, so explain them while they animate.
					overlay.ShowMessage(RandomTitle, RandomStatus);
				}
				RefreshCursor(hands);
				await AnimateRound(hands, holder, fight, outcome, ct);
				if (outcome.Winner.HasValue)
				{
					break;
				}
			}
		}
		finally
		{
			overlay.Free();
			RefreshCursor(hands);
			if (GodotObject.IsInstanceValid(hands))
			{
				foreach (ulong player in fight.State.Players)
				{
					hands.GetHand(player)?.SetIsInFight(inFight: false);
				}
			}
		}
	}

	/// <summary>Shows the buttons and countdown for a round and waits until the host has decided it.</summary>
	private static async Task PlayRound(NHandImageCollection hands, RpsOverlay overlay, RpsSession session, RpsFight fight, int round, CancellationToken ct)
	{
		FightState state = fight.State;
		int seconds = RpsRules.SecondsToChoose(state.ConsecutiveTies);
		bool choosing = session.LocalPlayerChoosesIn(fight, round);
		bool afterTie = round > 0 && state.Rounds[round - 1].IsTie;
		List<ulong> fighters = state.AlivePlayers.ToList();
		string title;
		string status;
		if (choosing)
		{
			title = afterTie ? "Tie! Go again!" : "Rock, paper, scissors!";
			List<string> opponents = fighters.Where(p => p != session.LocalPlayerId).Select(Name).ToList();
			status = $"Against {JoinNames(opponents)}. A move is picked for you when time runs out.";
		}
		else
		{
			title = afterTie ? "Tie! They go again." : string.Join(" vs ", fighters.Select(Name));
			status = state.Players.Contains(session.LocalPlayerId) ? $"You're out. {JoinNames(fighters.Select(Name).ToList())} are choosing..." : $"{JoinNames(fighters.Select(Name).ToList())} are choosing...";
		}
		RpsCoordinator.OnRoundOpened(fight);
		overlay.ShowRound(title, status, choosing, delegate(RelicPickingFightMove move)
		{
			Submit(overlay, session, fight, round, move, "button");
		});
		RefreshCursor(hands);
		TestFlags.ScriptStep? script = null;
		if (choosing && TestFlags.TryTakeScriptedStep(out TestFlags.ScriptStep step))
		{
			script = step;
		}
		ulong start = Time.GetTicksMsec();
		while (state.NextRound <= round)
		{
			double elapsed = (Time.GetTicksMsec() - start) / 1000.0;
			double remaining = Math.Max(seconds - elapsed, 0.0);
			overlay.SetTime(remaining, seconds);
			if (choosing && session.GetLocalMove(fight, round) == null)
			{
				if (script.HasValue && script.Value.Kind != TestFlags.ScriptStepKind.None && elapsed >= ScriptedMoveDelay)
				{
					TestFlags.ScriptStep run = script.Value;
					script = null;
					switch (run.Kind)
					{
					case TestFlags.ScriptStepKind.Move:
						Submit(overlay, session, fight, round, run.Move, "--rps-test-moves");
						break;
					case TestFlags.ScriptStepKind.Click:
						overlay.InjectClick(run.Move);
						break;
					case TestFlags.ScriptStepKind.Key:
						RpsOverlay.InjectKey(run.Key);
						break;
					}
					RefreshCursor(hands);
				}
				else if (remaining <= 0.0)
				{
					Submit(overlay, session, fight, round, RpsCoordinator.RandomMove(), Timeout);
					RefreshCursor(hands);
				}
			}
			await hands.AwaitProcessFrame(ct);
		}
	}

	private const string Timeout = "timeout";

	private static void Submit(RpsOverlay overlay, RpsSession session, RpsFight fight, int round, RelicPickingFightMove move, string source)
	{
		if (!session.SubmitLocalMove(fight, round, move))
		{
			return;
		}
		bool timedOut = source == Timeout;
		Log.Info($"[RockPaperScissors] Move {move} chosen by {source}");
		int waitingOn = fight.State.AlivePlayers.Count(p => p != session.LocalPlayerId);
		string waiting = waitingOn == 1 ? "Waiting for your opponent..." : "Waiting for the others...";
		overlay.MarkChosen(move, timedOut ? $"Time's up! You throw {RpsOverlay.MoveName(move).ToLowerInvariant()}. {waiting}" : waiting);
	}

	/// <summary>Same animation as NHandImageCollection.DoFight, one round at a time.</summary>
	private static async Task AnimateRound(NHandImageCollection hands, NTreasureRoomRelicHolder holder, RpsFight fight, RoundOutcome outcome, CancellationToken ct)
	{
		FightState state = fight.State;
		float durationMultiplier = 1.5f / (outcome.Round + 1.5f);
		List<(NHandImage hand, Tween tween)> tweens = new List<(NHandImage, Tween)>();
		for (int i = 0; i < state.Players.Count; i++)
		{
			RelicPickingFightMove? move = outcome.Moves[i];
			NHandImage? hand = hands.GetHand(state.Players[i]);
			if (move.HasValue && hand != null)
			{
				tweens.Add((hand, hand.DoFightMove(move.Value, 1.5f * durationMultiplier)));
			}
		}
		await Task.WhenAll(tweens.Select(t => t.tween.AwaitFinished(t.hand, ct)));
		ct.ThrowIfCancellationRequested();
		List<Task> tasks = new List<Task>();
		foreach (ulong loser in outcome.Eliminated)
		{
			tasks.Add(DoLoseShake(hands, loser, Mathf.Max(1f * durationMultiplier, 0.5f)));
		}
		if (outcome.Winner.HasValue)
		{
			await Cmd.Wait(0.5f, ct);
			NHandImage? winnerHand = hands.GetHand(outcome.Winner.Value);
			if (winnerHand != null)
			{
				tasks.Add(winnerHand.GrabRelic(holder));
			}
		}
		if (tasks.Count == 0)
		{
			// A tie: give everyone a moment to see the matching hands before the next countdown.
			await Cmd.Wait(Mathf.Max(1f * durationMultiplier, outcome.WasManual ? 0.8f : 0f), ct);
			return;
		}
		await Task.WhenAll(tasks);
		ct.ThrowIfCancellationRequested();
	}

	private static async Task DoLoseShake(NHandImageCollection hands, ulong player, float duration)
	{
		NHandImage? hand = hands.GetHand(player);
		if (hand != null)
		{
			await hand.DoLoseShake(duration);
			hand.SetIsInFight(inFight: false);
		}
	}

	private static readonly System.Reflection.MethodInfo? _updateHandVisibility = AccessTools.Method(typeof(NHandImageCollection), "UpdateHandVisibility");

	/// <summary>Lets the game decide on the cursor again (a patch keeps it visible while buttons are up).</summary>
	private static void RefreshCursor(NHandImageCollection hands)
	{
		if (!GodotObject.IsInstanceValid(hands) || !hands.IsInsideTree())
		{
			return;
		}
		try
		{
			_updateHandVisibility?.Invoke(hands, null);
		}
		catch (Exception ex)
		{
			Log.Warn($"[RockPaperScissors] Couldn't refresh the cursor: {ex.Message}");
		}
	}

	private static string Name(ulong playerId)
	{
		try
		{
			string name = PlatformUtil.GetPlayerName(RunManager.Instance.NetService.Platform, playerId);
			if (!string.IsNullOrWhiteSpace(name))
			{
				return name;
			}
		}
		catch (Exception)
		{
			// Fall through to the character name.
		}
		Player? player = RpsCoordinator.GetPlayer(playerId);
		return player?.Character.Title.GetFormattedText() ?? playerId.ToString();
	}

	private static string JoinNames(IReadOnlyList<string> names)
	{
		return names.Count switch
		{
			0 => "nobody",
			1 => names[0],
			2 => names[0] + " and " + names[1],
			_ => string.Join(", ", names.Take(names.Count - 1)) + " and " + names[names.Count - 1]
		};
	}
}
