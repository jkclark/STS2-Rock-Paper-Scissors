using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.TreasureRelicPicking;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Runs;
using RockPaperScissors.Core;

namespace RockPaperScissors;

/// <summary>
/// Connects the fight sessions to the game.
///
/// Vanilla plays every relic fight out with the run's RNG inside
/// TreasureRoomRelicSynchronizer.AwardRelics, then the treasure screen animates the result and
/// hands out the relics. The mod lets AwardRelics run as normal, except each fight comes back
/// undecided (<see cref="StageFight"/>, with a stand-in winner). The fights are then played
/// interactively on the treasure screen, and as each one ends the real winner (and who gets the
/// consolation relics) is written into the results the screen is animating. The relics are only
/// handed out after the animation, so they go to the right players.
/// </summary>
public static class RpsCoordinator
{
	private sealed class PendingAward
	{
		public required RpsSession Session { get; init; }

		public required Dictionary<int, RelicPickingResult> FightResults { get; init; }

		public required List<RelicPickingResult> AllResults { get; init; }

		public required List<RelicPickingResult> Consolations { get; init; }

		public required IReadOnlyList<Player> Players { get; init; }

		public required HashSet<Player> Skippers { get; init; }
	}

	private sealed class Transport : IRpsTransport
	{
		private readonly INetGameService _net;

		public Transport(INetGameService net)
		{
			_net = net;
		}

		public bool IsHost => _net.Type == NetGameType.Host;

		public void SendMoveToHost(MoveSubmission move)
		{
			_net.SendMessage(RpsMoveMessage.From(move));
		}

		public void BroadcastRound(RoundResult round)
		{
			_net.SendMessage(RpsRoundMessage.From(round));
		}
	}

	private static readonly AccessTools.FieldRef<TreasureRoomRelicSynchronizer, int> _currentRound = AccessTools.FieldRefAccess<TreasureRoomRelicSynchronizer, int>("_currentRound");

	private static readonly AccessTools.FieldRef<TreasureRoomRelicSynchronizer, IRunState> _runState = AccessTools.FieldRefAccess<TreasureRoomRelicSynchronizer, IRunState>("_runState");

	private static readonly ConditionalWeakTable<TreasureRoomRelicSynchronizer, object> _subscribed = new ConditionalWeakTable<TreasureRoomRelicSynchronizer, object>();

	private static readonly RpsRouter _router = new RpsRouter();

	private static readonly List<RelicPickingResult> _staged = new List<RelicPickingResult>();

	private static readonly HashSet<(int sessionKey, int relicIndex, int round)> _hostTimers = new HashSet<(int, int, int)>();

	private static INetGameService? _net;

	private static Transport? _transport;

	private static PendingAward? _pending;

	private static MessageHandlerDelegate<RpsMoveMessage>? _moveHandler;

	private static MessageHandlerDelegate<RpsRoundMessage>? _roundHandler;

	/// <summary>True during a real multiplayer run (not singleplayer or the debug fake multiplayer).</summary>
	public static bool IsActive
	{
		get
		{
			RunManager runManager = RunManager.Instance;
			return _net != null && runManager.IsInProgress && !runManager.IsSingleplayerOrFakeMultiplayer;
		}
	}

	public static RpsSession? CurrentSession => _pending?.Session;

	/// <summary>Called when a multiplayer run is set up (new or loaded).</summary>
	public static void RegisterRun(INetGameService net)
	{
		UnregisterRun();
		if (net.Type == NetGameType.Singleplayer)
		{
			return;
		}
		_net = net;
		_transport = new Transport(net);
		_moveHandler = OnMoveMessage;
		_roundHandler = OnRoundMessage;
		net.RegisterMessageHandler(_moveHandler);
		net.RegisterMessageHandler(_roundHandler);
		Log.Info($"[RockPaperScissors] Active for this run as {net.Type} (player {net.NetId})");
	}

	public static void UnregisterRun()
	{
		if (_net != null)
		{
			if (_moveHandler != null)
			{
				_net.UnregisterMessageHandler(_moveHandler);
			}
			if (_roundHandler != null)
			{
				_net.UnregisterMessageHandler(_roundHandler);
			}
		}
		_net = null;
		_transport = null;
		_moveHandler = null;
		_roundHandler = null;
		ResetTreasure();
		_router.Reset();
	}

	/// <summary>Called when a new treasure room's relic voting starts.</summary>
	public static void ResetTreasure()
	{
		_staged.Clear();
		_pending = null;
		_hostTimers.Clear();
	}

	/// <summary>Subscribes ahead of the treasure screen, so the results are seen before the screen sorts them.</summary>
	public static void Subscribe(TreasureRoomRelicSynchronizer synchronizer)
	{
		if (_subscribed.TryGetValue(synchronizer, out _))
		{
			return;
		}
		_subscribed.Add(synchronizer, new object());
		synchronizer.RelicsAwarded += delegate(List<RelicPickingResult> results, bool _)
		{
			OnRelicsAwarded(synchronizer, results);
		};
	}

	/// <summary>
	/// Stands in for RelicPickingResult.GenerateRelicFight: a fight with no rounds yet and the first
	/// player as a stand-in winner, so AwardRelics hands out the same number of consolation relics.
	/// </summary>
	public static RelicPickingResult StageFight(List<Player> players, MegaCrit.Sts2.Core.Models.RelicModel relic, int relicIndex)
	{
		RelicPickingFight fight = new RelicPickingFight();
		fight.playersInvolved.AddRange(players);
		RelicPickingResult result = new RelicPickingResult
		{
			type = RelicPickingResultType.FoughtOver,
			player = players[0],
			relic = relic,
			relicIndex = relicIndex,
			fight = fight
		};
		_staged.Add(result);
		return result;
	}

	/// <summary>The interactive fight for a result the treasure screen is about to animate, if it is one.</summary>
	public static RpsFight? GetFight(RelicPickingResult result)
	{
		PendingAward? pending = _pending;
		if (pending == null || !pending.FightResults.TryGetValue(result.relicIndex, out RelicPickingResult? staged) || staged != result)
		{
			return null;
		}
		return pending.Session.GetFight(result.relicIndex);
	}

	public static Player? GetPlayer(ulong netId)
	{
		return _pending?.Players.FirstOrDefault(p => p.NetId == netId);
	}

	/// <summary>
	/// The treasure screen started the countdown for a round. On the host this also starts the
	/// clock after which missing moves are chosen at random.
	/// </summary>
	public static void OnRoundOpened(RpsFight fight)
	{
		StartHostTimer(fight, fight.State.NextRound);
	}

	private static void StartHostTimer(RpsFight fight, int round)
	{
		PendingAward? pending = _pending;
		if (pending == null || _transport == null || !_transport.IsHost || fight.State.NextRoundIsRandom || fight.State.IsFinished || round != fight.State.NextRound)
		{
			return;
		}
		RpsSession session = pending.Session;
		if (!_hostTimers.Add((session.Key, fight.RelicIndex, round)))
		{
			return;
		}
		double seconds = RpsRules.SecondsToChoose(fight.State.ConsecutiveTies) + RpsRules.HostGraceSeconds;
		SceneTreeTimer timer = ((SceneTree)Engine.GetMainLoop()).CreateTimer(seconds, processAlways: true, processInPhysics: false, ignoreTimeScale: true);
		timer.Timeout += delegate
		{
			if (_pending?.Session == session)
			{
				session.OnHostTimeout(fight, round);
			}
		};
	}

	private static void OnRelicsAwarded(TreasureRoomRelicSynchronizer synchronizer, List<RelicPickingResult> results)
	{
		List<RelicPickingResult> fights = results.Where(r => _staged.Contains(r)).ToList();
		_staged.Clear();
		if (fights.Count == 0 || _net == null || _transport == null)
		{
			return;
		}
		IRunState runState = _runState(synchronizer);
		// The same on every game: one treasure room per floor, and Blitz votes twice in it.
		int key = runState.TotalFloor * 16 + _currentRound(synchronizer);
		List<Player> players = runState.Players.ToList();
		HashSet<Player> skippers = new HashSet<Player>(players.Where(delegate(Player p)
		{
			TreasureRoomRelicSynchronizer.PlayerVote vote = synchronizer.GetPlayerVote(p);
			return vote.voteReceived && !vote.index.HasValue;
		}));
		RpsSession session = new RpsSession(key, _net.NetId, fights.Select(r => (r.relicIndex, (IReadOnlyList<ulong>)r.fight!.playersInvolved.Select(p => p.NetId).ToList())), _transport, RandomMove);
		PendingAward pending = new PendingAward
		{
			Session = session,
			FightResults = fights.ToDictionary(r => r.relicIndex),
			AllResults = new List<RelicPickingResult>(results),
			Consolations = results.Where(r => r.type == RelicPickingResultType.ConsolationPrize).ToList(),
			Players = players,
			Skippers = skippers
		};
		session.RoundPlayed += delegate(RpsFight fight, RoundOutcome outcome)
		{
			OnRoundPlayed(pending, fight, outcome);
		};
		session.Finished += delegate
		{
			OnSessionFinished(pending);
		};
		_pending = pending;
		Log.Info($"[RockPaperScissors] Session {key}: {fights.Count} relic fight(s): {string.Join("; ", session.Fights.Select(f => $"relic {f.RelicIndex}: {string.Join(" vs ", f.State.Players)}"))}");
		_router.Start(session);
	}

	private static void OnRoundPlayed(PendingAward pending, RpsFight fight, RoundOutcome outcome)
	{
		RelicPickingResult result = pending.FightResults[fight.RelicIndex];
		result.fight!.rounds.Add(new RelicPickingFightRound
		{
			moves = new List<RelicPickingFightMove?>(outcome.Moves)
		});
		if (outcome.Winner.HasValue)
		{
			result.player = pending.Players.First(p => p.NetId == outcome.Winner.Value);
		}
		else if (_transport != null && _transport.IsHost && !fight.State.NextRoundIsRandom)
		{
			// Clients may already be choosing; make sure the host gives up on them eventually even
			// if its own screen is slow to show the round.
			int round = fight.State.NextRound;
			SceneTreeTimer delay = ((SceneTree)Engine.GetMainLoop()).CreateTimer(8.0, processAlways: true, processInPhysics: false, ignoreTimeScale: true);
			delay.Timeout += delegate
			{
				if (_pending == pending)
				{
					StartHostTimer(fight, round);
				}
			};
		}
	}

	private static void OnSessionFinished(PendingAward pending)
	{
		List<Player> winners = pending.AllResults.Where(r => r.type == RelicPickingResultType.OnlyOnePlayerVoted || r.type == RelicPickingResultType.FoughtOver).Select(r => r.player!).ToList();
		IReadOnlyList<Player> recipients = Consolation.AssignRecipients(pending.Players, winners, pending.Skippers, pending.Consolations.Count);
		for (int i = 0; i < recipients.Count; i++)
		{
			pending.Consolations[i].player = recipients[i];
		}
		Log.Info($"[RockPaperScissors] Session {pending.Session.Key} finished. Winners: {string.Join(", ", pending.FightResults.Values.Select(r => $"relic {r.relicIndex} -> {r.player!.NetId}"))}. Consolation: {(recipients.Count == 0 ? "none" : string.Join(", ", pending.Consolations.Select(r => $"relic {r.relicIndex} -> {r.player!.NetId}")))}");
	}

	private static void OnMoveMessage(RpsMoveMessage message, ulong senderId)
	{
		MoveSubmission submission = message.ToSubmission();
		_router.OnMoveReceived(senderId, submission);
		// A move can arrive before the host's screen shows the round; start the host's clock anyway.
		RpsFight? fight = _router.Current?.Key == submission.SessionKey ? _router.Current.GetFight(submission.RelicIndex) : null;
		if (fight != null)
		{
			StartHostTimer(fight, submission.Round);
		}
	}

	private static void OnRoundMessage(RpsRoundMessage message, ulong senderId)
	{
		_router.OnRoundReceived(message.ToResult());
	}

	/// <summary>
	/// A random move for a player whose time ran out, or for the host's random rounds. Uses .NET's
	/// OS-seeded generator rather than the game's Rng.Chaotic: in testing, two games' Rng.Chaotic
	/// picks matched far more often than chance, which made timed-out players tie over and over.
	/// </summary>
	public static RelicPickingFightMove RandomMove()
	{
		return RpsRules.AllMoves[System.Random.Shared.Next(RpsRules.AllMoves.Length)];
	}
}
