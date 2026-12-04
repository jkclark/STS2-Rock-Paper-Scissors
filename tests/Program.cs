using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.TreasureRelicPicking;
using MegaCrit.Sts2.Core.Multiplayer.Serialization;
using RockPaperScissors;
using RockPaperScissors.Core;
using static MegaCrit.Sts2.Core.Entities.TreasureRelicPicking.RelicPickingFightMove;

namespace RockPaperScissors.Tests;

public static class Program
{
	private static int _passed;

	private static readonly List<string> _failures = new List<string>();

	public static int Main()
	{
		RulesTests.Register();
		FightStateTests.Register();
		SessionTests.Register();
		RouterTests.Register();
		ConsolationTests.Register();
		VanillaEquivalenceTests.Register();
		SerializationTests.Register();
		foreach ((string name, Action test) in _tests)
		{
			try
			{
				test();
				_passed++;
				Console.WriteLine($"  ok   {name}");
			}
			catch (Exception ex)
			{
				_failures.Add(name);
				Console.WriteLine($"  FAIL {name}\n       {ex.GetType().Name}: {ex.Message}");
			}
		}
		Console.WriteLine($"\n{_passed} passed, {_failures.Count} failed");
		return _failures.Count == 0 ? 0 : 1;
	}

	private static readonly List<(string, Action)> _tests = new List<(string, Action)>();

	public static void Test(string name, Action body)
	{
		_tests.Add((name, body));
	}
}

public static class Assert
{
	public static void True(bool condition, string message = "expected true")
	{
		if (!condition)
		{
			throw new Exception(message);
		}
	}

	public static void Equal<T>(T expected, T actual, string what = "value")
	{
		if (!EqualityComparer<T>.Default.Equals(expected, actual))
		{
			throw new Exception($"{what}: expected {expected}, got {actual}");
		}
	}

	public static void Throws<TException>(Action action, string what) where TException : Exception
	{
		try
		{
			action();
		}
		catch (TException)
		{
			return;
		}
		throw new Exception($"{what}: expected {typeof(TException).Name}");
	}
}

public static class RulesTests
{
	public static void Register()
	{
		Program.Test("rules: rock loses to paper, paper to scissors, scissors to rock", delegate
		{
			Assert.Equal(Rock, RpsRules.LosingMove(Rock, Paper), "rock/paper");
			Assert.Equal(Rock, RpsRules.LosingMove(Paper, Rock), "paper/rock");
			Assert.Equal(Paper, RpsRules.LosingMove(Paper, Scissors), "paper/scissors");
			Assert.Equal(Scissors, RpsRules.LosingMove(Rock, Scissors), "rock/scissors");
		});
		Program.Test("rules: a tie unless exactly two distinct moves", delegate
		{
			Assert.Equal(null, RpsRules.LosingMove(new[] { Rock, Rock }), "same");
			Assert.Equal(null, RpsRules.LosingMove(new[] { Rock, Paper, Scissors }), "all three");
			Assert.Equal(Scissors, RpsRules.LosingMove(new[] { Rock, Scissors, Rock }), "two distinct");
		});
		Program.Test("rules: 10, 7, 5 seconds, then random", delegate
		{
			Assert.Equal(10, RpsRules.SecondsToChoose(0), "first");
			Assert.Equal(7, RpsRules.SecondsToChoose(1), "after one tie");
			Assert.Equal(5, RpsRules.SecondsToChoose(2), "after two ties");
			Assert.Throws<ArgumentOutOfRangeException>(() => RpsRules.SecondsToChoose(3), "after three ties");
		});
	}
}

public static class FightStateTests
{
	public static void Register()
	{
		Program.Test("fight: two players, decisive first round", delegate
		{
			FightState fight = new FightState(new ulong[] { 1, 2 });
			RoundOutcome outcome = fight.ApplyRound(new RelicPickingFightMove?[] { Scissors, Paper });
			Assert.Equal(1UL, outcome.Winner, "winner");
			Assert.Equal(2UL, outcome.Eliminated.Single(), "loser");
			Assert.True(fight.IsFinished, "finished");
			Assert.Throws<InvalidOperationException>(() => fight.ApplyRound(new RelicPickingFightMove?[] { Rock, Paper }), "round after the end");
		});
		Program.Test("fight: ties count up, a decisive round resets them", delegate
		{
			FightState fight = new FightState(new ulong[] { 1, 2, 3 });
			fight.ApplyRound(new RelicPickingFightMove?[] { Rock, Paper, Scissors });
			Assert.Equal(1, fight.ConsecutiveTies, "after a three-way tie");
			fight.ApplyRound(new RelicPickingFightMove?[] { Rock, Rock, Rock });
			Assert.Equal(2, fight.ConsecutiveTies, "after a second tie");
			RoundOutcome outcome = fight.ApplyRound(new RelicPickingFightMove?[] { Rock, Rock, Scissors });
			Assert.Equal(0, fight.ConsecutiveTies, "reset");
			Assert.Equal(3UL, outcome.Eliminated.Single(), "scissors out");
			Assert.Equal(null, outcome.Winner, "two left");
			Assert.True(!fight.IsAlive(3), "3 is out");
			Assert.Throws<ArgumentException>(() => fight.ApplyRound(new RelicPickingFightMove?[] { Rock, Paper, Rock }), "move for an eliminated player");
			Assert.Throws<ArgumentException>(() => fight.ApplyRound(new RelicPickingFightMove?[] { Rock, null, null }), "missing move");
			outcome = fight.ApplyRound(new RelicPickingFightMove?[] { Rock, Paper, null });
			Assert.Equal(2UL, outcome.Winner, "winner");
		});
		Program.Test("fight: two winners of a three-way round keep fighting", delegate
		{
			FightState fight = new FightState(new ulong[] { 1, 2, 3 });
			RoundOutcome outcome = fight.ApplyRound(new RelicPickingFightMove?[] { Paper, Rock, Paper });
			Assert.Equal(2UL, outcome.Eliminated.Single(), "rock out");
			Assert.Equal("1,3", string.Join(",", fight.AlivePlayers), "left");
		});
		Program.Test("fight: the round after three ties in a row is random", delegate
		{
			FightState fight = new FightState(new ulong[] { 1, 2 });
			for (int i = 0; i < 3; i++)
			{
				Assert.True(!fight.NextRoundIsRandom, $"round {i} is manual");
				Assert.True(fight.ApplyRound(new RelicPickingFightMove?[] { Paper, Paper }).WasManual, "manual");
			}
			Assert.True(fight.NextRoundIsRandom, "fourth is random");
			Assert.True(!fight.ApplyRound(new RelicPickingFightMove?[] { Paper, Paper }).WasManual, "random round");
			Assert.True(fight.NextRoundIsRandom, "still random after another tie");
		});
		Program.Test("fight: rejects bad player lists", delegate
		{
			Assert.Throws<ArgumentException>(() => new FightState(new ulong[] { 1 }), "one player");
			Assert.Throws<ArgumentException>(() => new FightState(new ulong[] { 1, 1 }), "duplicate");
		});
	}
}

/// <summary>A lobby of games joined by a message queue, each running its own router and session.</summary>
public sealed class SimLobby
{
	public sealed class Peer : IRpsTransport
	{
		private readonly SimLobby _lobby;

		public Peer(SimLobby lobby, ulong id, bool isHost)
		{
			_lobby = lobby;
			Id = id;
			IsHost = isHost;
		}

		public ulong Id { get; }

		public bool IsHost { get; }

		public RpsRouter Router { get; } = new RpsRouter();

		public RpsSession? Session { get; private set; }

		public List<RoundOutcome> Played { get; } = new List<RoundOutcome>();

		public int FinishedEvents { get; private set; }

		public void SendMoveToHost(MoveSubmission move)
		{
			Assert.True(!IsHost, "host sent a move to itself");
			_lobby.Send(Id, _lobby.Host.Id, move);
		}

		public void BroadcastRound(RoundResult round)
		{
			Assert.True(IsHost, "a client broadcast a round");
			foreach (Peer peer in _lobby.Peers.Where(p => !p.IsHost))
			{
				_lobby.Send(Id, peer.Id, round);
			}
		}

		public void Start(int key, params (int relicIndex, ulong[] players)[] fights)
		{
			Session = new RpsSession(key, Id, fights.Select(f => (f.relicIndex, (IReadOnlyList<ulong>)f.players)), this, _lobby.RandomMove);
			Session.RoundPlayed += (_, outcome) => Played.Add(outcome);
			Session.Finished += () => FinishedEvents++;
			Router.Start(Session);
		}

		public bool Submit(int relicIndex, RelicPickingFightMove move)
		{
			RpsFight fight = Session!.GetFight(relicIndex)!;
			return Session.SubmitLocalMove(fight, fight.State.NextRound, move);
		}
	}

	private readonly List<(ulong from, ulong to, object message)> _inFlight = new List<(ulong, ulong, object)>();

	private readonly Random _random;

	public SimLobby(int seed, params ulong[] clientIds)
	{
		_random = new Random(seed);
		Peers.Add(new Peer(this, 1, isHost: true));
		foreach (ulong id in clientIds)
		{
			Peers.Add(new Peer(this, id, isHost: false));
		}
	}

	public List<Peer> Peers { get; } = new List<Peer>();

	public Peer Host => Peers[0];

	public Peer this[ulong id] => Peers.First(p => p.Id == id);

	/// <summary>Deliver messages in a random order instead of the order they were sent.</summary>
	public bool Reorder { get; set; }

	public int Delivered { get; private set; }

	public RelicPickingFightMove RandomMove()
	{
		return RpsRules.AllMoves[_random.Next(3)];
	}

	public void Send(ulong from, ulong to, object message)
	{
		_inFlight.Add((from, to, message));
	}

	public void DeliverAll()
	{
		while (_inFlight.Count > 0)
		{
			int index = Reorder ? _random.Next(_inFlight.Count) : 0;
			(ulong from, ulong to, object message) = _inFlight[index];
			_inFlight.RemoveAt(index);
			Delivered++;
			Peer target = this[to];
			if (message is MoveSubmission move)
			{
				target.Router.OnMoveReceived(from, move);
			}
			else
			{
				target.Router.OnRoundReceived((RoundResult)message);
			}
		}
	}

	/// <summary>Every game saw the same rounds for every fight.</summary>
	public void AssertAgree()
	{
		RpsSession reference = Host.Session!;
		foreach (Peer peer in Peers)
		{
			RpsSession session = peer.Session!;
			foreach (RpsFight fight in reference.Fights)
			{
				FightState mine = session.GetFight(fight.RelicIndex)!.State;
				Assert.Equal(Describe(fight.State), Describe(mine), $"peer {peer.Id}, relic {fight.RelicIndex}");
			}
		}
	}

	public static string Describe(FightState state)
	{
		return string.Join(" | ", state.Rounds.Select(r => string.Join(",", r.Moves.Select(m => m?.ToString() ?? "-")))) + $" => {state.Winner}";
	}
}

public static class SessionTests
{
	public static void Register()
	{
		Program.Test("session: host vs client, client wins on the first round", delegate
		{
			SimLobby lobby = new SimLobby(1, 1000);
			foreach (SimLobby.Peer peer in lobby.Peers)
			{
				peer.Start(10, (0, new ulong[] { 1, 1000 }));
			}
			Assert.True(lobby.Host.Submit(0, Rock), "host move accepted");
			Assert.True(!lobby.Host.Submit(0, Paper), "second move refused");
			Assert.Equal(0, lobby.Host.Played.Count, "host waits for the client");
			Assert.True(lobby[1000].Submit(0, Paper), "client move accepted");
			lobby.DeliverAll();
			lobby.AssertAgree();
			Assert.Equal(1000UL, lobby.Host.Session!.Fights[0].State.Winner, "winner");
			Assert.Equal(1, lobby[1000].FinishedEvents, "client finished once");
			Assert.Equal(1, lobby.Host.FinishedEvents, "host finished once");
		});
		Program.Test("session: a client's move doesn't decide anything until the host has it", delegate
		{
			SimLobby lobby = new SimLobby(2, 1000);
			foreach (SimLobby.Peer peer in lobby.Peers)
			{
				peer.Start(10, (0, new ulong[] { 1, 1000 }));
			}
			lobby[1000].Submit(0, Scissors);
			Assert.Equal(0, lobby[1000].Played.Count, "client didn't apply its own move");
			lobby.DeliverAll();
			Assert.Equal(0, lobby.Host.Played.Count, "host still needs its own move");
			lobby.Host.Submit(0, Rock);
			lobby.DeliverAll();
			lobby.AssertAgree();
			Assert.Equal(1UL, lobby.Host.Session!.Fights[0].State.Winner, "rock wins");
		});
		Program.Test("session: tie, tie, then a winner", delegate
		{
			SimLobby lobby = new SimLobby(3, 1000);
			foreach (SimLobby.Peer peer in lobby.Peers)
			{
				peer.Start(10, (0, new ulong[] { 1, 1000 }));
			}
			RpsFight fight = lobby[1000].Session!.Fights[0];
			int[] seconds = new int[3];
			RelicPickingFightMove[][] rounds = { new[] { Rock, Rock }, new[] { Paper, Paper }, new[] { Scissors, Paper } };
			for (int i = 0; i < rounds.Length; i++)
			{
				seconds[i] = RpsRules.SecondsToChoose(fight.State.ConsecutiveTies);
				lobby.Host.Submit(0, rounds[i][0]);
				lobby[1000].Submit(0, rounds[i][1]);
				lobby.DeliverAll();
			}
			Assert.Equal("10,7,5", string.Join(",", seconds), "seconds per round");
			lobby.AssertAgree();
			Assert.Equal(1UL, fight.State.Winner, "scissors beats paper");
		});
		Program.Test("session: after three ties the host rolls the rest and everyone agrees", delegate
		{
			for (int seed = 0; seed < 200; seed++)
			{
				SimLobby lobby = new SimLobby(seed, 1000, 2000);
				foreach (SimLobby.Peer peer in lobby.Peers)
				{
					peer.Start(20, (3, new ulong[] { 1000, 2000 }));
				}
				for (int i = 0; i < 3; i++)
				{
					lobby[1000].Submit(3, Rock);
					lobby[2000].Submit(3, Rock);
					lobby.DeliverAll();
				}
				RpsFight fight = lobby[1000].Session!.Fights[0];
				Assert.True(fight.State.IsFinished, "random rounds play out to the end");
				Assert.True(fight.State.Rounds.Count > 3, "at least one random round");
				Assert.True(fight.State.Rounds.Skip(3).All(r => !r.WasManual), "rounds after the third tie are random");
				Assert.True(!lobby[1000].Submit(3, Paper), "no moves after the fight");
				lobby.AssertAgree();
			}
		});
		Program.Test("session: nobody can choose in a random round", delegate
		{
			SimLobby lobby = new SimLobby(5, 1000);
			foreach (SimLobby.Peer peer in lobby.Peers)
			{
				peer.Start(10, (0, new ulong[] { 1, 1000, 2 }));
			}
			RpsFight fight = lobby.Host.Session!.Fights[0];
			fight.State.ApplyRound(new RelicPickingFightMove?[] { Rock, Rock, Rock });
			fight.State.ApplyRound(new RelicPickingFightMove?[] { Rock, Rock, Rock });
			fight.State.ApplyRound(new RelicPickingFightMove?[] { Rock, Rock, Rock });
			Assert.True(!lobby.Host.Session.LocalPlayerChoosesIn(fight, fight.State.NextRound), "host doesn't choose");
			Assert.True(!lobby.Host.Submit(0, Rock), "host move refused");
		});
		Program.Test("session: three players, one knocked out, the other two play on from 10 seconds", delegate
		{
			SimLobby lobby = new SimLobby(6, 1000, 2000);
			foreach (SimLobby.Peer peer in lobby.Peers)
			{
				peer.Start(10, (1, new ulong[] { 1, 1000, 2000 }));
			}
			RpsFight hostFight = lobby.Host.Session!.Fights[0];
			lobby.Host.Submit(1, Rock);
			lobby[1000].Submit(1, Paper);
			lobby[2000].Submit(1, Scissors);
			lobby.DeliverAll();
			Assert.Equal(1, hostFight.State.ConsecutiveTies, "three-way tie");
			lobby.Host.Submit(1, Rock);
			lobby[1000].Submit(1, Rock);
			lobby[2000].Submit(1, Scissors);
			lobby.DeliverAll();
			Assert.True(!hostFight.State.IsAlive(2000), "scissors out");
			Assert.Equal(10, RpsRules.SecondsToChoose(hostFight.State.ConsecutiveTies), "timer back to 10");
			Assert.True(!lobby[2000].Submit(1, Rock), "knocked-out player can't choose");
			Assert.True(!lobby[2000].Session!.LocalPlayerChoosesIn(lobby[2000].Session!.Fights[0], hostFight.State.NextRound), "knocked-out player isn't asked");
			lobby.Host.Submit(1, Paper);
			lobby[1000].Submit(1, Rock);
			lobby.DeliverAll();
			lobby.AssertAgree();
			Assert.Equal(1UL, hostFight.State.Winner, "paper beats rock");
		});
		Program.Test("session: the host picks for a player whose move never comes", delegate
		{
			SimLobby lobby = new SimLobby(7, 1000);
			foreach (SimLobby.Peer peer in lobby.Peers)
			{
				peer.Start(10, (0, new ulong[] { 1, 1000 }));
			}
			RpsFight fight = lobby.Host.Session!.Fights[0];
			lobby.Host.Submit(0, Rock);
			lobby.Host.Session.OnHostTimeout(fight, 0);
			lobby.DeliverAll();
			Assert.Equal(1, lobby[1000].Played.Count, "round decided without the client");
			Assert.Equal(Rock, fight.State.Rounds[0].Moves[0], "host's own move kept");
			Assert.True(!lobby[1000].Submit(0, Paper), "late move for a decided round refused locally");
			lobby.AssertAgree();
		});
		Program.Test("session: a late timeout for an already-decided round does nothing", delegate
		{
			SimLobby lobby = new SimLobby(8, 1000);
			foreach (SimLobby.Peer peer in lobby.Peers)
			{
				peer.Start(10, (0, new ulong[] { 1, 1000 }));
			}
			RpsFight fight = lobby.Host.Session!.Fights[0];
			lobby.Host.Submit(0, Rock);
			lobby[1000].Submit(0, Rock);
			lobby.DeliverAll();
			lobby.Host.Session.OnHostTimeout(fight, 0);
			lobby.DeliverAll();
			Assert.Equal(1, fight.State.Rounds.Count, "no extra round");
			Assert.Equal(Rock, fight.State.Rounds[0].Moves[1], "client's move kept");
		});
		Program.Test("session: host ignores duplicate, outsider and wrong-round moves", delegate
		{
			SimLobby lobby = new SimLobby(9, 1000, 2000);
			foreach (SimLobby.Peer peer in lobby.Peers)
			{
				peer.Start(10, (0, new ulong[] { 1, 1000 }));
			}
			RpsSession host = lobby.Host.Session!;
			host.OnMoveReceived(2000, new MoveSubmission(10, 0, 0, Rock));
			host.OnMoveReceived(1000, new MoveSubmission(10, 0, 5, Rock));
			host.OnMoveReceived(1000, new MoveSubmission(10, 7, 0, Rock));
			host.OnMoveReceived(1000, new MoveSubmission(10, 0, 0, Scissors));
			host.OnMoveReceived(1000, new MoveSubmission(10, 0, 0, Paper));
			lobby.Host.Submit(0, Rock);
			lobby.DeliverAll();
			RpsFight fight = host.Fights[0];
			Assert.Equal(Scissors, fight.State.Rounds[0].Moves[1], "first move counts");
			Assert.Equal(1UL, fight.State.Winner, "rock beats scissors");
			lobby.AssertAgree();
		});
		Program.Test("session: two fights in one session are independent and finish once", delegate
		{
			SimLobby lobby = new SimLobby(10, 1000, 2000, 3000);
			foreach (SimLobby.Peer peer in lobby.Peers)
			{
				peer.Start(10, (2, new ulong[] { 2000, 3000 }), (0, new ulong[] { 1, 1000 }));
			}
			Assert.Equal("0,2", string.Join(",", lobby.Host.Session!.Fights.Select(f => f.RelicIndex)), "played in relic order");
			lobby[2000].Submit(2, Rock);
			lobby[3000].Submit(2, Paper);
			lobby.DeliverAll();
			Assert.True(lobby.Host.Session.GetFight(2)!.State.IsFinished && !lobby.Host.Session.IsFinished, "second fight can finish first");
			Assert.Equal(0, lobby.Host.FinishedEvents, "not finished yet");
			lobby.Host.Submit(0, Paper);
			lobby[1000].Submit(0, Paper);
			lobby.DeliverAll();
			lobby.Host.Submit(0, Paper);
			lobby[1000].Submit(0, Scissors);
			lobby.DeliverAll();
			lobby.AssertAgree();
			foreach (SimLobby.Peer peer in lobby.Peers)
			{
				Assert.Equal(1, peer.FinishedEvents, $"peer {peer.Id} finished once");
			}
		});
		Program.Test("session: random play with reordered delivery always agrees (4 players, 2000 games)", delegate
		{
			for (int seed = 0; seed < 2000; seed++)
			{
				Random random = new Random(seed);
				SimLobby lobby = new SimLobby(seed, 1000, 2000, 3000)
				{
					Reorder = true
				};
				ulong[] all = { 1, 1000, 2000, 3000 };
				List<(int, ulong[])> fights = new List<(int, ulong[])>();
				if (random.Next(2) == 0)
				{
					fights.Add((0, all.OrderBy(_ => random.Next()).Take(random.Next(2, 5)).OrderBy(p => p).ToArray()));
				}
				else
				{
					fights.Add((0, new ulong[] { 1, 2000 }));
					fights.Add((1, new ulong[] { 1000, 3000 }));
				}
				foreach (SimLobby.Peer peer in lobby.Peers)
				{
					peer.Start(30, fights.ToArray());
				}
				for (int step = 0; step < 500 && !lobby.Host.Session!.IsFinished; step++)
				{
					foreach (SimLobby.Peer peer in lobby.Peers.OrderBy(_ => random.Next()))
					{
						foreach (RpsFight fight in peer.Session!.Fights)
						{
							int round = fight.State.NextRound;
							if (peer.Session.LocalPlayerChoosesIn(fight, round) && random.Next(4) != 0)
							{
								peer.Session.SubmitLocalMove(fight, round, RpsRules.AllMoves[random.Next(3)]);
							}
						}
					}
					if (random.Next(10) == 0)
					{
						foreach (RpsFight fight in lobby.Host.Session!.Fights)
						{
							lobby.Host.Session.OnHostTimeout(fight, fight.State.NextRound);
						}
					}
					lobby.DeliverAll();
				}
				Assert.True(lobby.Host.Session!.IsFinished, $"seed {seed}: fights end");
				lobby.AssertAgree();
				foreach (SimLobby.Peer peer in lobby.Peers)
				{
					Assert.Equal(1, peer.FinishedEvents, $"seed {seed}: peer {peer.Id} finished once");
					foreach (RpsFight fight in peer.Session!.Fights)
					{
						FightState state = fight.State;
						for (int i = 0; i < state.Rounds.Count; i++)
						{
							int tiesBefore = state.Rounds.Take(i).Reverse().TakeWhile(r => r.IsTie).Count();
							Assert.Equal(tiesBefore < RpsRules.MaxManualTies, state.Rounds[i].WasManual, $"seed {seed}: round {i} manual");
						}
					}
				}
			}
		});
	}
}

public static class RouterTests
{
	public static void Register()
	{
		Program.Test("router: a client that starts late catches up on rounds it missed", delegate
		{
			SimLobby lobby = new SimLobby(11, 1000);
			lobby.Host.Start(40, (0, new ulong[] { 1, 1000 }));
			lobby.Host.Submit(0, Rock);
			lobby.Host.Session!.OnHostTimeout(lobby.Host.Session.Fights[0], 0);
			lobby.DeliverAll();
			Assert.Equal(0, lobby[1000].Played.Count, "client has no session yet");
			lobby[1000].Start(40, (0, new ulong[] { 1, 1000 }));
			Assert.Equal(1, lobby[1000].Played.Count, "applied on start");
			lobby.AssertAgree();
		});
		Program.Test("router: the host keeps moves that arrive before its own session starts", delegate
		{
			SimLobby lobby = new SimLobby(12, 1000);
			lobby[1000].Start(40, (0, new ulong[] { 1, 1000 }));
			lobby[1000].Submit(0, Paper);
			lobby.DeliverAll();
			lobby.Host.Start(40, (0, new ulong[] { 1, 1000 }));
			lobby.Host.Submit(0, Rock);
			lobby.DeliverAll();
			lobby.AssertAgree();
			Assert.Equal(1000UL, lobby.Host.Session!.Fights[0].State.Winner, "paper beats rock");
		});
		Program.Test("router: rounds delivered out of order are applied in order", delegate
		{
			SimLobby lobby = new SimLobby(13, 1000);
			lobby[1000].Start(50, (0, new ulong[] { 1, 1000 }));
			lobby[1000].Router.OnRoundReceived(new RoundResult(50, 0, 1, new RelicPickingFightMove?[] { Rock, Paper }));
			Assert.Equal(0, lobby[1000].Played.Count, "round 1 waits for round 0");
			lobby[1000].Router.OnRoundReceived(new RoundResult(50, 0, 0, new RelicPickingFightMove?[] { Rock, Rock }));
			Assert.Equal(2, lobby[1000].Played.Count, "both applied");
			Assert.Equal(1000UL, lobby[1000].Session!.Fights[0].State.Winner, "winner");
			lobby[1000].Router.OnRoundReceived(new RoundResult(50, 0, 1, new RelicPickingFightMove?[] { Rock, Paper }));
			Assert.Equal(2, lobby[1000].Played.Count, "duplicate ignored");
		});
		Program.Test("router: messages for an older session are dropped, newer ones kept", delegate
		{
			SimLobby lobby = new SimLobby(14, 1000);
			SimLobby.Peer client = lobby[1000];
			client.Start(60, (0, new ulong[] { 1, 1000 }));
			client.Router.OnRoundReceived(new RoundResult(44, 0, 0, new RelicPickingFightMove?[] { Rock, Paper }));
			Assert.Equal(0, client.Played.Count, "old session ignored");
			client.Router.OnRoundReceived(new RoundResult(76, 0, 0, new RelicPickingFightMove?[] { Paper, Rock }));
			Assert.Equal(0, client.Played.Count, "future session not applied to this one");
			client.Start(76, (0, new ulong[] { 1, 1000 }));
			Assert.Equal(1UL, client.Session!.Fights[0].State.Winner, "future session applied when it starts");
		});
		Program.Test("router: reset forgets everything", delegate
		{
			SimLobby lobby = new SimLobby(15, 1000);
			SimLobby.Peer client = lobby[1000];
			client.Router.OnRoundReceived(new RoundResult(80, 0, 0, new RelicPickingFightMove?[] { Rock, Paper }));
			client.Router.Reset();
			client.Start(80, (0, new ulong[] { 1, 1000 }));
			Assert.Equal(0, client.Played.Count, "nothing replayed after reset");
		});
	}
}

public static class ConsolationTests
{
	public static void Register()
	{
		Program.Test("consolation: losers without a relic take them in player order", delegate
		{
			IReadOnlyList<string> result = Consolation.AssignRecipients(new[] { "a", "b", "c", "d" }, new[] { "b" }, new[] { "d" }, 2);
			Assert.Equal("a,c", string.Join(",", result), "recipients");
		});
		Program.Test("consolation: too many relics for the players left is an error", delegate
		{
			Assert.Throws<InvalidOperationException>(() => Consolation.AssignRecipients(new[] { "a", "b" }, new[] { "a" }, Array.Empty<string>(), 2), "count");
		});
	}
}

/// <summary>The mod must give the same results as vanilla for the same fight moves.</summary>
public static class VanillaEquivalenceTests
{
	private static Player FakePlayer(ulong netId)
	{
		Player player = (Player)RuntimeHelpers.GetUninitializedObject(typeof(Player));
		typeof(Player).GetField("<NetId>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(player, netId);
		return player;
	}

	public static void Register()
	{
		Program.Test("vanilla: FightState matches the game's GenerateRelicFight for the same moves (20000 fights)", delegate
		{
			Random random = new Random(1234);
			for (int n = 0; n < 20000; n++)
			{
				int count = random.Next(2, 5);
				List<Player> players = Enumerable.Range(0, count).Select(i => FakePlayer((ulong)(i + 1))).ToList();
				List<RelicPickingFightMove> sequence = new List<RelicPickingFightMove>();
				Random moves = new Random(n);
				int drawn = 0;
				RelicPickingResult vanilla = RelicPickingResult.GenerateRelicFight(players, null!, 0, delegate
				{
					RelicPickingFightMove move = RpsRules.AllMoves[moves.Next(3)];
					sequence.Add(move);
					drawn++;
					return move;
				});
				FightState mod = new FightState(players.Select(p => p.NetId).ToList());
				int next = 0;
				while (!mod.IsFinished)
				{
					mod.ApplyRound(mod.RandomMoves(() => sequence[next++]));
				}
				Assert.Equal(drawn, next, $"fight {n}: moves used");
				Assert.Equal(vanilla.player!.NetId, mod.Winner!.Value, $"fight {n}: winner");
				Assert.Equal(vanilla.fight!.rounds.Count, mod.Rounds.Count, $"fight {n}: rounds");
				for (int r = 0; r < mod.Rounds.Count; r++)
				{
					Assert.Equal(string.Join(",", vanilla.fight.rounds[r].moves), string.Join(",", mod.Rounds[r].Moves), $"fight {n}, round {r}");
				}
			}
		});
		Program.Test("vanilla: stand-in winners plus reassignment give vanilla's relic owners (20000 votes)", delegate
		{
			Random random = new Random(99);
			for (int n = 0; n < 20000; n++)
			{
				int playerCount = random.Next(2, 5);
				int relicCount = playerCount + (random.Next(3) == 0 ? playerCount : 0);
				bool lastRound = random.Next(2) == 0;
				// Each player votes for a relic or skips (-1).
				int[] votes = Enumerable.Range(0, playerCount).Select(_ => random.Next(6) == 0 ? -1 : random.Next(relicCount)).ToArray();
				int[] shuffleKeys = Enumerable.Range(0, relicCount).Select(_ => random.Next()).ToArray();
				// The real fight winner for each contested relic.
				Dictionary<int, int> realWinner = new Dictionary<int, int>();
				foreach (IGrouping<int, int> group in Enumerable.Range(0, playerCount).Where(p => votes[p] >= 0).GroupBy(p => votes[p]).Where(g => g.Count() > 1))
				{
					List<int> fighters = group.ToList();
					realWinner[group.Key] = fighters[random.Next(fighters.Count)];
				}
				Dictionary<int, int?> expected = Award(playerCount, relicCount, votes, shuffleKeys, lastRound, relic => realWinner[relic], out _);
				Dictionary<int, int?> mod = Award(playerCount, relicCount, votes, shuffleKeys, lastRound, relic => Enumerable.Range(0, playerCount).First(p => votes[p] == relic), out List<int> consolationOrder);
				// The mod's fix-up once the fights are played.
				foreach ((int relic, int winner) in realWinner)
				{
					mod[relic] = winner;
				}
				List<int> winners = mod.Where(kv => !consolationOrder.Contains(kv.Key) && kv.Value.HasValue).Select(kv => kv.Value!.Value).ToList();
				List<int> skippers = Enumerable.Range(0, playerCount).Where(p => votes[p] < 0).ToList();
				IReadOnlyList<int> recipients = Consolation.AssignRecipients(Enumerable.Range(0, playerCount).ToList(), winners, skippers, consolationOrder.Count);
				for (int i = 0; i < consolationOrder.Count; i++)
				{
					mod[consolationOrder[i]] = recipients[i];
				}
				Assert.Equal(string.Join(";", expected.OrderBy(kv => kv.Key).Select(kv => $"{kv.Key}:{kv.Value}")), string.Join(";", mod.OrderBy(kv => kv.Key).Select(kv => $"{kv.Key}:{kv.Value}")), $"votes {n} [{string.Join(",", votes)}]");
			}
		});
	}

	/// <summary>
	/// Port of TreasureRoomRelicSynchronizer.AwardRelics' distribution, with the fight winner
	/// supplied. Returns relic → player (null = skipped; relics that stay for the next Blitz round
	/// are absent), and the consolation relics in hand-out order.
	/// </summary>
	private static Dictionary<int, int?> Award(int playerCount, int relicCount, int[] votes, int[] shuffleKeys, bool lastRound, Func<int, int> fightWinner, out List<int> consolationOrder)
	{
		Dictionary<int, int?> owner = new Dictionary<int, int?>();
		List<int> unvoted = new List<int>();
		for (int relic = 0; relic < relicCount; relic++)
		{
			List<int> voters = Enumerable.Range(0, playerCount).Where(p => votes[p] == relic).ToList();
			if (voters.Count == 0)
			{
				unvoted.Add(relic);
			}
			else
			{
				owner[relic] = voters.Count == 1 ? voters[0] : fightWinner(relic);
			}
		}
		List<int> eligible = Enumerable.Range(0, playerCount).Where(p => !owner.Values.Contains(p) && votes[p] >= 0).ToList();
		// Stand-in for StableShuffle: any fixed permutation, the same in both runs.
		List<int> shuffled = unvoted.OrderBy(r => shuffleKeys[r]).ToList();
		consolationOrder = new List<int>();
		for (int i = 0; i < shuffled.Count; i++)
		{
			if (i < eligible.Count)
			{
				owner[shuffled[i]] = eligible[i];
				consolationOrder.Add(shuffled[i]);
			}
			else if (lastRound)
			{
				owner[shuffled[i]] = null;
			}
		}
		return owner;
	}
}

public static class SerializationTests
{
	public static void Register()
	{
		Program.Test("messages: move and round messages survive a round trip", delegate
		{
			PacketWriter writer = new PacketWriter();
			RpsMoveMessage move = RpsMoveMessage.From(new MoveSubmission(123457, 5, 300, Scissors));
			move.Serialize(writer);
			RpsRoundMessage round = RpsRoundMessage.From(new RoundResult(-7, 2, 9, new RelicPickingFightMove?[] { null, Paper, Rock, null }));
			round.Serialize(writer);
			byte[] bytes = writer.Buffer.Take(writer.BytePosition).ToArray();
			PacketReader reader = new PacketReader();
			reader.Reset(bytes);
			RpsMoveMessage moveBack = default;
			moveBack.Deserialize(reader);
			RpsRoundMessage roundBack = default;
			roundBack.Deserialize(reader);
			Assert.Equal(new MoveSubmission(123457, 5, 300, Scissors), moveBack.ToSubmission(), "move");
			RoundResult result = roundBack.ToResult();
			Assert.Equal("-7/2/9/,Paper,Rock,", $"{result.SessionKey}/{result.RelicIndex}/{result.Round}/{string.Join(",", result.Moves)}", "round");
		});
	}
}
