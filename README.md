# Rock Paper Scissors (Slay the Spire 2 mod)

In multiplayer, when two or more players vote for the same treasure relic, vanilla plays a game of
rock paper scissors for them with no input. With this mod, **the players choose their own moves**.

## How it plays

- Relic voting works as normal. Once everyone has voted, relics nobody else wanted are handed out
  as usual, and each contested relic is fought over, one fight at a time (in relic order, the same
  as vanilla).
- In a fight, each player in it gets **Rock / Paper / Scissors** buttons in the bottom-right corner
  (or keys **1 / 2 / 3**). A bar across the bottom of the screen shrinks as time runs out, with
  the seconds left shown at its end. If you don't choose in time, a move is picked at random for
  you. Players not in the fight see who's choosing and the countdown.
- Once everyone has chosen, the hands throw the chosen moves with the vanilla animation.
- **Ties:** each round starts with **10 seconds** to choose; after a tie the fighters go again
  with less time: **7 seconds**, then **5**. After
  **3 ties in a row**, the rest of the fight is decided at random, as in vanilla. A round that
  knocks someone out resets the countdown to 10 seconds.
- **Three or more players** in a fight follow the vanilla rules: a round is a tie unless exactly
  two different moves are thrown; then everyone who threw the losing move is out, and the rest
  keep going until one is left.
- Fight losers get the leftover relics exactly as in vanilla (consolation prizes).
- Singleplayer is unchanged.

Every player in the lobby needs the mod installed, and the **same build** of it: each build
reports a fingerprint (e.g. `RockPaperScissors-0.1.0+1a2b3c4d`), and the game refuses to connect
players whose builds differ.

## Building

Requirements: the [.NET 9 SDK](https://dotnet.microsoft.com/download/dotnet/9.0) and a Slay the
Spire 2 install. The project builds against the game's own `sts2.dll`, `GodotSharp.dll` and
`0Harmony.dll` (no BaseLib).

```sh
# Build only (output: bin/Release/RockPaperScissors.dll + RockPaperScissors.json)
dotnet build -c Release

# Build and copy into <game>/mods/RockPaperScissors/
dotnet build -c Release -p:InstallMod=true

# Non-default install location
dotnet build -c Release -p:InstallMod=true -p:GameDir="D:\SteamLibrary\steamapps\common\Slay the Spire 2"
```

To install by hand, copy `RockPaperScissors.dll` and `RockPaperScissors.json` into
`<game>/mods/RockPaperScissors/`. The game asks you to confirm loading mods on first launch.

## Testing

### Quick start

Run `tools\launch-test.bat` (host + 1 client) or `tools\launch-test.bat 3` (host + 2 clients).
Each copy starts on its own test profile (not your Steam save), embarks automatically once
everyone has joined, and **the first room is a treasure chest**. Open the chest in each window,
vote for the same relic, and play.

### Test flags

| Flag | Effect |
| --- | --- |
| `--rps-test` | Every room except bosses is a treasure room, starting with the first one (in place of Neow). **Pass it to every copy**: rooms are rolled on every machine, so copies that disagree will desync. |
| `--rps-test-embark N` | Presses Embark on character select once N players are in the lobby. |
| `--rps-test-vote N` | Opens each chest and votes for relic N automatically. |
| `--rps-test-moves LIST` | Plays these moves, one per round you choose in, half a second after the round starts. Each entry is `rock`, `paper`, `scissors`, `none` (let the timer run out), `click:<move>` (a real mouse click on that button, through the engine's input) or `key:<1-3>`. Later rounds are chosen by hand. |

For example, to watch a tie, another tie, then a decision without touching anything, launch
each copy yourself from the game folder with its own moves:

```bat
SlayTheSpire2.exe --force-steam off --rps-test --rps-test-embark 2 --rps-test-vote 0 --rps-test-moves rock,paper,scissors --fastmp host_standard
SlayTheSpire2.exe --force-steam off --rps-test --rps-test-embark 2 --rps-test-vote 0 --rps-test-moves rock,paper,rock --fastmp join --clientId 1000
```

Every fight round is logged on every machine (`[RockPaperScissors] Fight for relic 0, round 1:
1=Paper, 1000=Paper -> tie`), which makes it easy to check the copies agree.

### Logic tests

`tests/` holds a console test suite for the parts of the mod that don't need Godot: the fight
rules, the networked session (host and clients over a simulated network with delayed, reordered
and missing messages), consolation relics, and message serialization. It also checks the mod's
rules against the game's own `RelicPickingResult.GenerateRelicFight`, and that handing out
consolation relics after the fight gives exactly vanilla's result.

```sh
cd tests && dotnet run -c Release
```

## How it works

Vanilla resolves every fight inside `TreasureRoomRelicSynchronizer.AwardRelics` using the run's
RNG, then the treasure screen animates the pre-rolled result and only afterwards hands out the
relics. The mod keeps that flow:

1. `RelicPickingResult.GenerateRelicFight` returns an **undecided** fight with a stand-in winner,
   so `AwardRelics` runs unchanged (the number of consolation relics doesn't depend on who wins).
2. The mod sees the results before the treasure screen does and starts a fight session.
3. `NHandImageCollection.DoFight` is replaced by the interactive version: buttons, countdown,
   then the vanilla throw animation for each round.
4. Each player's game sends its move to the **host**, which decides each round once it has every
   remaining player's move and broadcasts it, so all games see the same fight. If a move never
   arrives (e.g. a player disconnected), the host picks one for them 3 seconds after their time
   is up. The host also rolls the random rounds after 3 ties.
5. When a fight ends, the real winner (and then the consolation relic recipients) are written into
   the results the screen is animating, before it hands out the relics.

| Patch | Purpose |
| --- | --- |
| `RelicPickingResult.GenerateRelicFight` | Returns an undecided fight in real multiplayer runs. |
| `TreasureRoomRelicSynchronizer` constructor / `BeginRelicPicking` | Watches the awarded results ahead of the treasure screen; resets per chest. |
| `NHandImageCollection.DoFight` | Plays the interactive fight. |
| `NHandImageCollection.UpdateHandVisibility` | Keeps the mouse cursor visible while there are buttons to click (it's normally hidden during relic picking). |
| `NHandImageCollection.ProcessGuiFocus` | Stops controller focus on the buttons from sending the local hand away. |
| `RunManager.SetUp*` / `CleanUp` | Registers the two network messages for multiplayer runs. |
| `ModManager.GetGameplayRelevantModNameList` | Adds a build fingerprint to the version peers compare when connecting. |
| `RunManager.RollRoomTypeFor`, `NTreasureRoom._Ready`, `NTreasureRoomRelicCollection.AnimIn`, `NCharacterSelectScreen.OnSubmenuOpened` | Test flags only. |

Source layout:

- `src/Core/`: Godot-free logic: rules, fight state, the networked session, consolation relics
- `src/RpsCoordinator.cs`: connects sessions to the game (network, results, host timers)
- `src/RpsMessages.cs`: the two network messages
- `src/UI/InteractiveFight.cs`: the fight on the treasure screen
- `src/UI/RpsOverlay.cs`: buttons, timer bar and status panel
- `src/Patches/`: Harmony patches
- `src/TestFlags.cs`, `src/Patches/TestingPatches.cs`: test flags
- `tests/`: logic tests

Built and verified against game version **v0.114.0**. The patches reach into private game code
(`TreasureRoomRelicSynchronizer._currentRound`/`_runState`, `NHandImageCollection` internals) and
may need updating when the game updates.

## Known limitations

- Moves are sent to the host as soon as they're chosen. The game never shows them early, but a
  host running a modified build could peek at them before choosing. Clients only ever receive
  a round once it's decided.
- The panel and buttons use plain Godot controls styled to match, not the game's own widgets.
- English only.
