using System.Collections.Generic;
using MegaCrit.Sts2.Core.Entities.TreasureRelicPicking;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Logging;

namespace RockPaperScissors;

/// <summary>
/// Command-line testing aids. The ones that change the run (<c>--rps-test</c>) must be passed to
/// every game in the lobby, or the games will disagree about the map and desync.
/// </summary>
public static class TestFlags
{
	/// <summary><c>--rps-test</c>: every room except bosses is a treasure room, starting with the first one.</summary>
	public const string TreasureFlag = "rps-test";

	/// <summary><c>--rps-test-vote N</c>: open each chest and vote for relic N automatically.</summary>
	public const string VoteFlag = "rps-test-vote";

	/// <summary>
	/// <c>--rps-test-moves rock,none,click:paper,key:3</c>: one step per round this player chooses
	/// in, about half a second after the round starts. A move is submitted directly; <c>none</c>
	/// lets the timer run out; <c>click:</c> and <c>key:</c> inject a real mouse click on that
	/// button or a key press, to test the input path. Rounds after the list is used up are chosen by hand.
	/// </summary>
	public const string MovesFlag = "rps-test-moves";

	/// <summary><c>--rps-test-embark N</c>: press Embark on character select once N players are in the lobby.</summary>
	public const string EmbarkFlag = "rps-test-embark";

	public static readonly bool AllRoomsAreTreasure = CommandLineHelper.HasArg(TreasureFlag);

	public static readonly int? AutoVote = ParseIndex(VoteFlag);

	public static readonly int? AutoEmbarkPlayers = ParseIndex(EmbarkFlag);

	private static readonly Queue<ScriptStep>? _scriptedMoves = ParseMoves();

	/// <summary>One step of <c>--rps-test-moves</c>.</summary>
	public readonly record struct ScriptStep(ScriptStepKind Kind, RelicPickingFightMove Move, int Key)
	{
		public override string ToString()
		{
			return Kind switch
			{
				ScriptStepKind.Move => Move.ToString(),
				ScriptStepKind.Click => "click:" + Move,
				ScriptStepKind.Key => "key:" + Key,
				_ => "none"
			};
		}
	}

	public enum ScriptStepKind
	{
		/// <summary>Let the timer run out.</summary>
		None,
		/// <summary>Submit the move directly.</summary>
		Move,
		/// <summary>Inject a real mouse click on the move's button (tests the input path).</summary>
		Click,
		/// <summary>Inject a real key press (1-3).</summary>
		Key
	}

	/// <summary>Takes the next scripted step. Returns false when there is no script (or it's used up).</summary>
	public static bool TryTakeScriptedStep(out ScriptStep step)
	{
		step = default;
		if (_scriptedMoves == null || _scriptedMoves.Count == 0)
		{
			return false;
		}
		step = _scriptedMoves.Dequeue();
		return true;
	}

	public static void LogActive()
	{
		if (AllRoomsAreTreasure)
		{
			Log.Warn($"[RockPaperScissors] --{TreasureFlag} is set: every room except bosses is a treasure room");
		}
		if (AutoVote.HasValue)
		{
			Log.Warn($"[RockPaperScissors] --{VoteFlag} is set: chests open and vote for relic {AutoVote} automatically");
		}
		if (AutoEmbarkPlayers.HasValue)
		{
			Log.Warn($"[RockPaperScissors] --{EmbarkFlag} is set: embarking once {AutoEmbarkPlayers} players are in the lobby");
		}
		if (_scriptedMoves != null)
		{
			Log.Warn($"[RockPaperScissors] --{MovesFlag} is set: {string.Join(",", _scriptedMoves)}");
		}
	}

	private static int? ParseIndex(string flag)
	{
		string? value = CommandLineHelper.GetValue(flag);
		return int.TryParse(value, out int index) && index >= 0 ? index : null;
	}

	private static Queue<ScriptStep>? ParseMoves()
	{
		string? value = CommandLineHelper.GetValue(MovesFlag);
		if (string.IsNullOrWhiteSpace(value))
		{
			return null;
		}
		Queue<ScriptStep> steps = new Queue<ScriptStep>();
		foreach (string raw in value.Split(','))
		{
			string part = raw.Trim().ToLowerInvariant();
			ScriptStepKind kind = ScriptStepKind.Move;
			if (part.StartsWith("click:"))
			{
				kind = ScriptStepKind.Click;
				part = part.Substring(6);
			}
			else if (part.StartsWith("key:"))
			{
				if (int.TryParse(part.Substring(4), out int key) && key >= 1 && key <= 3)
				{
					steps.Enqueue(new ScriptStep(ScriptStepKind.Key, default, key));
				}
				else
				{
					Log.Error($"[RockPaperScissors] --{MovesFlag}: bad key step '{raw}' (use key:1, key:2 or key:3)");
				}
				continue;
			}
			RelicPickingFightMove? move = part switch
			{
				"rock" or "r" => RelicPickingFightMove.Rock,
				"paper" or "p" => RelicPickingFightMove.Paper,
				"scissors" or "s" => RelicPickingFightMove.Scissors,
				_ => null
			};
			if (move.HasValue)
			{
				steps.Enqueue(new ScriptStep(kind, move.Value, 0));
			}
			else if (kind == ScriptStepKind.Move && part is "none" or "timeout" or "-")
			{
				steps.Enqueue(new ScriptStep(ScriptStepKind.None, default, 0));
			}
			else
			{
				Log.Error($"[RockPaperScissors] --{MovesFlag}: unknown step '{raw}' (use rock, paper, scissors, none, click:<move> or key:<1-3>)");
			}
		}
		return steps;
	}
}
