using System;
using System.Collections.Generic;
using System.Linq;

namespace RockPaperScissors.Core;

public static class Consolation
{
	/// <summary>
	/// Who gets each consolation relic, the way TreasureRoomRelicSynchronizer.AwardRelics assigns
	/// them: the players who won nothing and didn't skip, in player order, take the unvoted relics
	/// in the (already shuffled) order they were handed out.
	///
	/// Vanilla knows the fight winners when it does this. The mod hands out consolation relics
	/// before the fights are played (using a stand-in winner), then calls this once the real
	/// winners are known. The number of consolation relics doesn't depend on who wins a fight
	/// (each fight has exactly one winner), so only who receives them changes.
	/// </summary>
	/// <param name="playersInOrder">Every player, in slot order.</param>
	/// <param name="winners">Players who won a relic outright or by fighting.</param>
	/// <param name="skippers">Players who voted to skip.</param>
	/// <param name="consolationCount">Number of consolation relics handed out.</param>
	/// <returns>The recipient of each consolation relic, in hand-out order.</returns>
	public static IReadOnlyList<T> AssignRecipients<T>(IReadOnlyList<T> playersInOrder, IReadOnlyCollection<T> winners, IReadOnlyCollection<T> skippers, int consolationCount)
	{
		List<T> eligible = playersInOrder.Where(p => !winners.Contains(p) && !skippers.Contains(p)).ToList();
		if (consolationCount > eligible.Count)
		{
			throw new InvalidOperationException($"{consolationCount} consolation relics but only {eligible.Count} players without a relic.");
		}
		return eligible.Take(consolationCount).ToList();
	}
}
