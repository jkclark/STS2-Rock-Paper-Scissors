using System;
using System.Collections.Generic;
using System.Linq;
using MegaCrit.Sts2.Core.Entities.TreasureRelicPicking;

namespace RockPaperScissors.Core;

/// <summary>The mod's rules for a relic fight round, and the vanilla rules for who wins one.</summary>
public static class RpsRules
{
	/// <summary>After this many ties in a row, the rest of the fight is played out randomly, as in vanilla.</summary>
	public const int MaxManualTies = 3;

	/// <summary>
	/// How long the host waits for a player's move past the end of their timer before choosing one for
	/// them (e.g. the player disconnected). Normally every player's own game sends a random move when
	/// their timer runs out, so this only matters when a move never arrives.
	/// </summary>
	public const float HostGraceSeconds = 3f;

	private static readonly int[] SecondsPerRound = { 10, 7, 5 };

	/// <summary>Seconds to choose a move after <paramref name="consecutiveTies"/> ties in a row: 10, 7, 5.</summary>
	public static int SecondsToChoose(int consecutiveTies)
	{
		if (consecutiveTies < 0 || consecutiveTies >= MaxManualTies)
		{
			throw new ArgumentOutOfRangeException(nameof(consecutiveTies), consecutiveTies, "Rounds after the last manual tie are random.");
		}
		return SecondsPerRound[consecutiveTies];
	}

	/// <summary>
	/// The vanilla rule (RelicPickingResult.GenerateRelicFight): a round is a tie unless exactly two
	/// distinct moves were thrown, in which case everyone who threw the losing move is out.
	/// Returns null for a tie.
	/// </summary>
	public static RelicPickingFightMove? LosingMove(IEnumerable<RelicPickingFightMove> thrown)
	{
		List<RelicPickingFightMove> distinct = thrown.Distinct().ToList();
		if (distinct.Count != 2)
		{
			return null;
		}
		return LosingMove(distinct[0], distinct[1]);
	}

	/// <summary>Same as the private RelicPickingResult.GetLosingMove: rock loses to paper, paper to scissors, scissors to rock.</summary>
	public static RelicPickingFightMove LosingMove(RelicPickingFightMove move1, RelicPickingFightMove move2)
	{
		if ((int)(move1 + 1) % 3 == (int)move2)
		{
			return move1;
		}
		return move2;
	}

	public static readonly RelicPickingFightMove[] AllMoves = { RelicPickingFightMove.Rock, RelicPickingFightMove.Paper, RelicPickingFightMove.Scissors };
}
