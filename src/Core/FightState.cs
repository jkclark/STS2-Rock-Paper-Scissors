using System;
using System.Collections.Generic;
using System.Linq;
using MegaCrit.Sts2.Core.Entities.TreasureRelicPicking;

namespace RockPaperScissors.Core;

/// <summary>What happened in one round of a fight.</summary>
public sealed class RoundOutcome
{
	public required int Round { get; init; }

	/// <summary>One entry per fight player (in fight order); null for players already out.</summary>
	public required IReadOnlyList<RelicPickingFightMove?> Moves { get; init; }

	public required bool IsTie { get; init; }

	/// <summary>Players knocked out this round (fight order). Empty for a tie.</summary>
	public required IReadOnlyList<ulong> Eliminated { get; init; }

	/// <summary>Set when this round ended the fight.</summary>
	public ulong? Winner { get; init; }

	/// <summary>True when the players threw this round themselves; false for the random rounds after too many ties.</summary>
	public required bool WasManual { get; init; }
}

/// <summary>
/// The rounds of one relic fight between two or more players, applied in order. Same outcome rules
/// as vanilla; the moves come from the players instead of the run's RNG.
/// </summary>
public sealed class FightState
{
	private readonly List<RoundOutcome> _rounds = new List<RoundOutcome>();

	private readonly HashSet<ulong> _alive;

	public FightState(IReadOnlyList<ulong> players)
	{
		if (players.Count < 2)
		{
			throw new ArgumentException("A fight needs at least two players.", nameof(players));
		}
		if (players.Distinct().Count() != players.Count)
		{
			throw new ArgumentException("A player can't be in a fight twice.", nameof(players));
		}
		Players = players.ToList();
		_alive = new HashSet<ulong>(players);
	}

	/// <summary>Everyone in the fight, in the order vanilla lists them (player slot order).</summary>
	public IReadOnlyList<ulong> Players { get; }

	public IReadOnlyList<RoundOutcome> Rounds => _rounds;

	/// <summary>Index of the next round to be played.</summary>
	public int NextRound => _rounds.Count;

	public int ConsecutiveTies { get; private set; }

	public ulong? Winner { get; private set; }

	public bool IsFinished => Winner.HasValue;

	/// <summary>True when the next round is played out randomly because of too many ties in a row.</summary>
	public bool NextRoundIsRandom => ConsecutiveTies >= RpsRules.MaxManualTies;

	public IReadOnlyList<ulong> AlivePlayers => Players.Where(_alive.Contains).ToList();

	public bool IsAlive(ulong playerId)
	{
		return _alive.Contains(playerId);
	}

	public int IndexOf(ulong playerId)
	{
		for (int i = 0; i < Players.Count; i++)
		{
			if (Players[i] == playerId)
			{
				return i;
			}
		}
		return -1;
	}

	/// <summary>
	/// Plays the next round. <paramref name="moves"/> has one entry per fight player: a move for
	/// everyone still in, null for everyone already out.
	/// </summary>
	public RoundOutcome ApplyRound(IReadOnlyList<RelicPickingFightMove?> moves)
	{
		if (IsFinished)
		{
			throw new InvalidOperationException("The fight is already over.");
		}
		if (moves.Count != Players.Count)
		{
			throw new ArgumentException($"Expected {Players.Count} moves, got {moves.Count}.", nameof(moves));
		}
		for (int i = 0; i < Players.Count; i++)
		{
			bool alive = _alive.Contains(Players[i]);
			if (alive != moves[i].HasValue)
			{
				throw new ArgumentException($"Player {Players[i]} is {(alive ? "in the fight but has no move" : "out of the fight but has a move")}.", nameof(moves));
			}
		}
		bool wasManual = !NextRoundIsRandom;
		RelicPickingFightMove? losing = RpsRules.LosingMove(moves.OfType<RelicPickingFightMove>());
		List<ulong> eliminated = new List<ulong>();
		if (losing.HasValue)
		{
			for (int i = 0; i < Players.Count; i++)
			{
				if (moves[i] == losing)
				{
					eliminated.Add(Players[i]);
					_alive.Remove(Players[i]);
				}
			}
			ConsecutiveTies = 0;
		}
		else
		{
			ConsecutiveTies++;
		}
		if (_alive.Count == 1)
		{
			Winner = _alive.First();
		}
		RoundOutcome outcome = new RoundOutcome
		{
			Round = _rounds.Count,
			Moves = moves.ToList(),
			IsTie = !losing.HasValue,
			Eliminated = eliminated,
			Winner = Winner,
			WasManual = wasManual
		};
		_rounds.Add(outcome);
		return outcome;
	}

	/// <summary>Moves for a random round: one per player still in, null for the rest.</summary>
	public RelicPickingFightMove?[] RandomMoves(Func<RelicPickingFightMove> randomMove)
	{
		RelicPickingFightMove?[] moves = new RelicPickingFightMove?[Players.Count];
		for (int i = 0; i < Players.Count; i++)
		{
			if (_alive.Contains(Players[i]))
			{
				moves[i] = randomMove();
			}
		}
		return moves;
	}
}
