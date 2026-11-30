using System.Collections.Generic;
using MegaCrit.Sts2.Core.Entities.TreasureRelicPicking;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Multiplayer.Serialization;
using MegaCrit.Sts2.Core.Multiplayer.Transport;
using RockPaperScissors.Core;

namespace RockPaperScissors;

/// <summary>Client → host: the local player's move for one round of a relic fight.</summary>
public struct RpsMoveMessage : INetMessage, IPacketSerializable
{
	public int sessionKey;

	public int relicIndex;

	public int round;

	public RelicPickingFightMove move;

	public bool ShouldBroadcast => false;

	public NetTransferMode Mode => NetTransferMode.Reliable;

	public LogLevel LogLevel => LogLevel.Debug;

	public bool ShouldBuffer => false;

	public static RpsMoveMessage From(MoveSubmission submission)
	{
		return new RpsMoveMessage
		{
			sessionKey = submission.SessionKey,
			relicIndex = submission.RelicIndex,
			round = submission.Round,
			move = submission.Move
		};
	}

	public MoveSubmission ToSubmission()
	{
		return new MoveSubmission(sessionKey, relicIndex, round, move);
	}

	public void Serialize(PacketWriter writer)
	{
		writer.WriteInt(sessionKey);
		writer.WriteInt(relicIndex, 8);
		writer.WriteInt(round, 16);
		writer.WriteInt((int)move, 8);
	}

	public void Deserialize(PacketReader reader)
	{
		sessionKey = reader.ReadInt();
		relicIndex = reader.ReadInt(8);
		round = reader.ReadInt(16);
		move = (RelicPickingFightMove)reader.ReadInt(8);
	}

	public override string ToString()
	{
		return $"RpsMoveMessage(session {sessionKey}, relic {relicIndex}, round {round})";
	}
}

/// <summary>Host → clients: every fight player's move for one round (null for players already out).</summary>
public struct RpsRoundMessage : INetMessage, IPacketSerializable
{
	private const int NoMove = 255;

	public int sessionKey;

	public int relicIndex;

	public int round;

	public List<RelicPickingFightMove?>? moves;

	public bool ShouldBroadcast => false;

	public NetTransferMode Mode => NetTransferMode.Reliable;

	public LogLevel LogLevel => LogLevel.Debug;

	public bool ShouldBuffer => false;

	public static RpsRoundMessage From(RoundResult result)
	{
		return new RpsRoundMessage
		{
			sessionKey = result.SessionKey,
			relicIndex = result.RelicIndex,
			round = result.Round,
			moves = new List<RelicPickingFightMove?>(result.Moves)
		};
	}

	public RoundResult ToResult()
	{
		return new RoundResult(sessionKey, relicIndex, round, moves ?? new List<RelicPickingFightMove?>());
	}

	public void Serialize(PacketWriter writer)
	{
		writer.WriteInt(sessionKey);
		writer.WriteInt(relicIndex, 8);
		writer.WriteInt(round, 16);
		List<RelicPickingFightMove?> list = moves ?? new List<RelicPickingFightMove?>();
		writer.WriteInt(list.Count, 8);
		foreach (RelicPickingFightMove? move in list)
		{
			writer.WriteInt(move.HasValue ? (int)move.Value : NoMove, 8);
		}
	}

	public void Deserialize(PacketReader reader)
	{
		sessionKey = reader.ReadInt();
		relicIndex = reader.ReadInt(8);
		round = reader.ReadInt(16);
		int count = reader.ReadInt(8);
		moves = new List<RelicPickingFightMove?>(count);
		for (int i = 0; i < count; i++)
		{
			int value = reader.ReadInt(8);
			moves.Add(value == NoMove ? null : (RelicPickingFightMove)value);
		}
	}

	public override string ToString()
	{
		return $"RpsRoundMessage(session {sessionKey}, relic {relicIndex}, round {round})";
	}
}
