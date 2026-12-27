using ADMG101.ModApi;
using EmeraldExpansion.Sdk;

namespace EmeraldExpansion.Mods.Nuzlocke;

/// <summary>What other mods can tell this one, and ask it. Neither mod needs the other to be installed.</summary>
public sealed partial class NuzlockeMod
{
    private static readonly ModKey SparesBattleKey = ModKey.Of(ModId, "spares-battle");
    private static readonly ModKey RewardsPlayingKey = ModKey.Of(ModId, "rewards-playing");

    private void ShareWithOtherMods(Mod mod) =>
        mod.Provide<Func<GuestContext, bool>>(RewardsPlayingKey, _ => AreRewardsPlaying(SyncedState()));

    private static bool AreRewardsPlaying(GameState state) =>
        state.ChampionScriptRunning || state.Record.ChampionLinesPending || state.Record.LookPending;

    private bool IsBattleSpared(GuestContext context) =>
        Loaded.Mod.Providers.TryGetKeyed<Func<GuestContext, bool>>(SparesBattleKey, out var spares, out _) && spares(context);
}
