using HarmonyLib;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Modding;
using RockPaperScissors.Core;
using RockPaperScissors.Patches;

namespace RockPaperScissors;

[ModInitializer(nameof(Init))]
public static class ModEntry
{
	public const string Id = "RockPaperScissors";

	public static void Init()
	{
		RpsLog.Info = message => Log.Info("[RockPaperScissors] " + message);
		RpsLog.Warn = message => Log.Warn("[RockPaperScissors] " + message);
		new Harmony("jclark.RockPaperScissors").PatchAll(typeof(ModEntry).Assembly);
		TestFlags.LogActive();
		Log.Info($"[RockPaperScissors] Loaded build {GameplayModListPatch.BuildId}");
	}
}
