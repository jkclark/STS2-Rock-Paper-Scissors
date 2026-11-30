using System;
using System.Collections.Generic;
using System.Linq;
using MegaCrit.Sts2.Core.Entities.TreasureRelicPicking;

namespace RockPaperScissors.Core;

/// <summary>A player's move for one round, sent to the host.</summary>
public readonly record struct MoveSubmission(int SessionKey, int RelicIndex, int Round, RelicPickingFightMove Move);

/// <summary>The host's final word on one round: every fight player's move (null for players already out).</summary>
public sealed record RoundResult(int SessionKey, int RelicIndex, int Round, IReadOnlyList<RelicPickingFightMove?> Moves);

/// <summary>How a session talks to the other games in the lobby.</summary>
public interface IRpsTransport
{
	bool IsHost { get; }

	/// <summary>Client only: send the local player's move to the host.</summary>
	void SendMoveToHost(MoveSubmission move);

	/// <summary>Host only: send a decided round to every client.</summary>
	void BroadcastRound(RoundResult round);
}

/// <summary>Logging hook for the core classes; the mod points it at the game's log.</summary>
public static class RpsLog
{
	public static Action<string> Info = delegate { };

	public static Action<string> Warn = delegate { };
}

/// <summary>One relic fight within a session, plus the network bookkeeping for it.</summary>
public sealed class RpsFight
{
	internal readonly Dictionary<ulong, RelicPickingFightMove> HostMoves = new Dictionary<ulong, RelicPickingFightMove>();

	internal readonly Dictionary<int, RelicPickingFightMove> LocalMoves = new Dictionary<int, RelicPickingFightMove>();

	internal readonly SortedDictionary<int, RoundResult> FutureRounds = new SortedDictionary<int, RoundResult>();

	internal RpsFight(int relicIndex, IReadOnlyList<ulong> players)
	{
		RelicIndex = relicIndex;
		State = new FightState(players);
	}

	public int RelicIndex { get; }

	public FightState State { get; }
}

/// <summary>
/// All the relic fights from one round of treasure relic voting. The host decides each round once it
/// has every remaining player's move (or a player's time is up past the grace period) and broadcasts
/// it; every game, the host included, applies the decided rounds in order, so everyone sees the same
/// fight. Rounds after <see cref="RpsRules.MaxManualTies"/> ties in a row are rolled by the host.
/// </summary>
public sealed class RpsSession
{
	private readonly IRpsTransport _transport;

	private readonly Func<RelicPickingFightMove> _randomMove;

	private readonly List<RpsFight> _fights;

	public RpsSession(int key, ulong localPlayerId, IEnumerable<(int relicIndex, IReadOnlyList<ulong> players)> fights, IRpsTransport transport, Func<RelicPickingFightMove> randomMove)
	{
		Key = key;
		LocalPlayerId = localPlayerId;
		_transport = transport;
		_randomMove = randomMove;
		_fights = fights.OrderBy(f => f.relicIndex).Select(f => new RpsFight(f.relicIndex, f.players)).ToList();
		if (_fights.Select(f => f.RelicIndex).Distinct().Count() != _fights.Count)
		{
			throw new ArgumentException("Two fights for the same relic.", nameof(fights));
		}
	}

	public int Key { get; }

	public ulong LocalPlayerId { get; }

	/// <summary>Fights in the order they are played: by relic index.</summary>
	public IReadOnlyList<RpsFight> Fights => _fights;

	public bool IsFinished => _fights.All(f => f.State.IsFinished);

	/// <summary>Raised on every game each time a round is applied.</summary>
	public event Action<RpsFight, RoundOutcome>? RoundPlayed;

	/// <summary>Raised once, when the last fight ends.</summary>
	public event Action? Finished;

	public RpsFight? GetFight(int relicIndex)
	{
		return _fights.FirstOrDefault(f => f.RelicIndex == relicIndex);
	}

	/// <summary>True when the local player has to choose a move for this round.</summary>
	public bool LocalPlayerChoosesIn(RpsFight fight, int round)
	{
		FightState state = fight.State;
		return !state.IsFinished && round == state.NextRound && !state.NextRoundIsRandom && state.IsAlive(LocalPlayerId);
	}

	public RelicPickingFightMove? GetLocalMove(RpsFight fight, int round)
	{
		return fight.LocalMoves.TryGetValue(round, out RelicPickingFightMove move) ? move : null;
	}

	/// <summary>The local player picks (or their timer picked for them). Returns false if the move isn't accepted.</summary>
	public bool SubmitLocalMove(RpsFight fight, int round, RelicPickingFightMove move)
	{
		if (!LocalPlayerChoosesIn(fight, round) || fight.LocalMoves.ContainsKey(round))
		{
			return false;
		}
		fight.LocalMoves[round] = move;
		RpsLog.Info($"Local player {LocalPlayerId} throws {move} in fight for relic {fight.RelicIndex}, round {round}");
		if (_transport.IsHost)
		{
			HostAcceptMove(fight, LocalPlayerId, round, move);
		}
		else
		{
			_transport.SendMoveToHost(new MoveSubmission(Key, fight.RelicIndex, round, move));
		}
		return true;
	}

	/// <summary>Host: a client's move arrived.</summary>
	public void OnMoveReceived(ulong senderId, MoveSubmission submission)
	{
		if (!_transport.IsHost)
		{
			RpsLog.Warn($"Ignoring a move from {senderId}: only the host collects moves");
			return;
		}
		RpsFight? fight = GetFight(submission.RelicIndex);
		if (fight == null)
		{
			RpsLog.Warn($"Ignoring a move from {senderId} for relic {submission.RelicIndex}: no fight for that relic");
			return;
		}
		HostAcceptMove(fight, senderId, submission.Round, submission.Move);
	}

	/// <summary>
	/// Host: a player's time (plus grace) ran out on the host's clock. Anyone in the fight who still
	/// hasn't sent a move gets a random one, and the round is decided.
	/// </summary>
	public void OnHostTimeout(RpsFight fight, int round)
	{
		FightState state = fight.State;
		if (!_transport.IsHost || state.IsFinished || round != state.NextRound)
		{
			return;
		}
		foreach (ulong player in state.AlivePlayers)
		{
			if (!fight.HostMoves.ContainsKey(player))
			{
				RelicPickingFightMove move = _randomMove();
				RpsLog.Warn($"No move from player {player} in fight for relic {fight.RelicIndex}, round {round}; choosing {move} for them");
				fight.HostMoves[player] = move;
			}
		}
		HostTryDecide(fight);
	}

	/// <summary>Client: the host decided a round.</summary>
	public void OnRoundReceived(RoundResult round)
	{
		if (_transport.IsHost)
		{
			RpsLog.Warn("Ignoring a decided round: the host decides rounds itself");
			return;
		}
		RpsFight? fight = GetFight(round.RelicIndex);
		if (fight == null)
		{
			RpsLog.Warn($"Ignoring a decided round for relic {round.RelicIndex}: no fight for that relic");
			return;
		}
		if (round.Round < fight.State.NextRound || fight.State.IsFinished)
		{
			RpsLog.Warn($"Ignoring a repeated round {round.Round} for relic {round.RelicIndex}");
			return;
		}
		fight.FutureRounds[round.Round] = round;
		while (!fight.State.IsFinished && fight.FutureRounds.Remove(fight.State.NextRound, out RoundResult? next))
		{
			Apply(fight, next);
		}
	}

	private void HostAcceptMove(RpsFight fight, ulong playerId, int round, RelicPickingFightMove move)
	{
		FightState state = fight.State;
		if (state.IsFinished || round != state.NextRound)
		{
			RpsLog.Warn($"Ignoring a move from {playerId} for relic {fight.RelicIndex}, round {round}: the fight is on round {state.NextRound}{(state.IsFinished ? " and over" : "")}");
			return;
		}
		if (!state.IsAlive(playerId) || state.NextRoundIsRandom)
		{
			RpsLog.Warn($"Ignoring a move from {playerId} for relic {fight.RelicIndex}, round {round}: they don't choose this round");
			return;
		}
		if (!fight.HostMoves.TryAdd(playerId, move))
		{
			return;
		}
		HostTryDecide(fight);
	}

	private void HostTryDecide(RpsFight fight)
	{
		FightState state = fight.State;
		if (state.IsFinished || state.AlivePlayers.Any(p => !fight.HostMoves.ContainsKey(p)))
		{
			return;
		}
		RelicPickingFightMove?[] moves = state.Players.Select(p => state.IsAlive(p) ? fight.HostMoves[p] : (RelicPickingFightMove?)null).ToArray();
		fight.HostMoves.Clear();
		HostPublish(fight, moves);
		while (!state.IsFinished && state.NextRoundIsRandom)
		{
			HostPublish(fight, state.RandomMoves(_randomMove));
		}
	}

	private void HostPublish(RpsFight fight, IReadOnlyList<RelicPickingFightMove?> moves)
	{
		RoundResult round = new RoundResult(Key, fight.RelicIndex, fight.State.NextRound, moves);
		_transport.BroadcastRound(round);
		Apply(fight, round);
	}

	private void Apply(RpsFight fight, RoundResult round)
	{
		bool wasFinished = IsFinished;
		RoundOutcome outcome = fight.State.ApplyRound(round.Moves);
		RpsLog.Info($"Fight for relic {fight.RelicIndex}, round {outcome.Round}{(outcome.WasManual ? "" : " (random)")}: {string.Join(", ", outcome.Moves.Select((m, i) => $"{fight.State.Players[i]}={(m.HasValue ? m.Value.ToString() : "-")}"))} -> {(outcome.IsTie ? "tie" : "out: " + string.Join(", ", outcome.Eliminated))}{(outcome.Winner.HasValue ? $", winner {outcome.Winner}" : "")}");
		RoundPlayed?.Invoke(fight, outcome);
		if (!wasFinished && IsFinished)
		{
			Finished?.Invoke();
		}
	}
}

/// <summary>
/// Hands network messages to the current session. Messages can arrive for a session that hasn't
/// started on this game yet (another game processed the votes first); those are kept until it does.
/// Session keys only grow during a run, so messages for older sessions are dropped.
/// </summary>
public sealed class RpsRouter
{
	private const int MaxEarlyMessages = 256;

	private readonly List<(ulong sender, MoveSubmission move)> _earlyMoves = new List<(ulong, MoveSubmission)>();

	private readonly List<RoundResult> _earlyRounds = new List<RoundResult>();

	public RpsSession? Current { get; private set; }

	public void Start(RpsSession session)
	{
		Current = session;
		List<(ulong sender, MoveSubmission move)> moves = _earlyMoves.Where(m => m.move.SessionKey == session.Key).ToList();
		List<RoundResult> rounds = _earlyRounds.Where(r => r.SessionKey == session.Key).ToList();
		_earlyMoves.RemoveAll(m => m.move.SessionKey <= session.Key);
		_earlyRounds.RemoveAll(r => r.SessionKey <= session.Key);
		foreach ((ulong sender, MoveSubmission move) in moves)
		{
			session.OnMoveReceived(sender, move);
		}
		foreach (RoundResult round in rounds)
		{
			session.OnRoundReceived(round);
		}
	}

	public void Reset()
	{
		Current = null;
		_earlyMoves.Clear();
		_earlyRounds.Clear();
	}

	public void OnMoveReceived(ulong sender, MoveSubmission move)
	{
		if (Current != null && Current.Key == move.SessionKey)
		{
			Current.OnMoveReceived(sender, move);
		}
		else if ((Current == null || move.SessionKey > Current.Key) && _earlyMoves.Count < MaxEarlyMessages)
		{
			_earlyMoves.Add((sender, move));
		}
		else
		{
			RpsLog.Warn($"Dropping a move from {sender} for old session {move.SessionKey}");
		}
	}

	public void OnRoundReceived(RoundResult round)
	{
		if (Current != null && Current.Key == round.SessionKey)
		{
			Current.OnRoundReceived(round);
		}
		else if ((Current == null || round.SessionKey > Current.Key) && _earlyRounds.Count < MaxEarlyMessages)
		{
			_earlyRounds.Add(round);
		}
		else
		{
			RpsLog.Warn($"Dropping a decided round for old session {round.SessionKey}");
		}
	}
}
