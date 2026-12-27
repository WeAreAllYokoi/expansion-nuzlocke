using System.Buffers.Binary;
using ADMG101.ModApi.Descriptors;
using EmeraldExpansion.Sdk;
using EmeraldExpansion.Sdk.Maps;
using EmeraldExpansion.Sdk.Scripts;
using EmeraldExpansion.Sdk.Travel;

namespace EmeraldExpansion.Mods.Nuzlocke;

/// <summary>
/// The ways into another region: the balloon's question and landing, and the question a player who walked or used Fly
/// answers on arrival.
/// </summary>
public sealed partial class NuzlockeMod
{
    private const string CrossingScript = "nuzlocke-crossing";
    private const string EverythingBackScript = "nuzlocke-everything-back";

    // In the game's own save, so a reset takes it back together with the player's place
    private const string LeftFromKey = "left-from";
    private const uint YesNoLeft = 20; // where the game's own YES/NO messages put the box (data/scripts/std_msgbox.inc)
    private const uint YesNoTop = 8;
    private const uint CursorOnNo = 1;

    private sealed record CrossingOptions(bool ArrivalsStartFresh, FreshStartWays Ways, bool Warn, LaterLossRule WhenLost, bool OthersOpenAtOnce)
    {
        /// <summary>Whether one run covers every region, because no way into another starts a character fresh.</summary>
        public bool OneRunEverywhere => Ways == FreshStartWays.None;

        /// <summary>Whether characters start with nothing in a region they haven't won, on this game build.</summary>
        public bool StartsRegionsOver(ExpansionGame game) =>
            ArrivalsStartFresh && !OneRunEverywhere && game.HasBelongings && game.Regions.CanRestart;

        /// <summary>Whether that holds for every way of getting there.</summary>
        public bool AlwaysStartsRegionsOver(ExpansionGame game) =>
            StartsRegionsOver(game) && Ways == (FreshStartWays.Balloon | FreshStartWays.Walking | FreshStartWays.Fly);
    }

    private static CrossingOptions ReadCrossings(IModSettings settings) => new(
        settings.GetEnum("arrivals-start-fresh") == 0,
        NuzlockeRules.ReadFreshStartWays(settings.GetString("fresh-starts-on")),
        settings.GetEnum("warn-before-a-fresh-start") == 0,
        settings.GetEnum("when-a-later-run-is-lost") switch
        {
            1 => LaterLossRule.AlwaysStartOver,
            2 => LaterLossRule.AlwaysFlyBack,
            _ => LaterLossRule.Ask,
        },
        settings.GetEnum("other-regions-open") == 1);

    private void SetUpCrossings(ExpansionGame game)
    {
        var loaded = Loaded;
        if (loaded.Crossings.ArrivalsStartFresh && !loaded.Crossings.OneRunEverywhere && !loaded.Crossings.StartsRegionsOver(game))
        {
            loaded.Mod.Log.Warn("This game build can't start a character fresh in another region, so Nuzlocke characters keep everything there.");
        }

        var texts = loaded.Texts.LaterRun;
        game.FastTravel.AskBeforeTrip((context, trip) =>
            loaded.Crossings.Warn && LandingRegion(context, trip) is { } to
            && Decide(context, SyncedState(), to, FreshStartWays.Balloon) == CrossingOutcome.StartFresh
                ? new TravelQuestion(texts.CaptainQuestion) { Pages = [texts.CaptainWarning, texts.BelongingsStay] }
                : null);
        game.FastTravel.ChangeLanding((context, trip) =>
            LandingRegion(context, trip) is { } to
            && Arrive(context, SyncedState(), to, FreshStartWays.Balloon) == CrossingOutcome.StartFresh
                ? to.Beginning.Landing
                : null);

        game.Events.MapEntered += OnMapEntered;
        game.Functions.Hook("Overworld_ResetStateAfterFly", _ => Current.Flew = true);
        game.Functions.Hook("WarpIntoMap", _ => RememberTile(Current));

        // Walking over a map's edge has moved the player's position into the new map by the time that map loads
        game.Functions.Hook("CameraMove", _ => RememberTile(Current));
        DefineCrossingScript(game);
        KeepToOneRegion(game);
    }

    private void RememberTile(GameState state)
    {
        var game = Loaded.Game;
        if (state.Record.IsNuzlocke && game.SaveBlocks.SaveBlock1 != 0)
        {
            var at = game.Location;
            state.LeftFrom = (at.Map, at.X, at.Y);
        }
    }

    private GameState SyncedState()
    {
        var state = Current;
        EnsureRecordLoaded(state);
        return state;
    }

    // The region a trip lands in, when it's one the mod knows
    private RegionFacts? LandingRegion(GuestContext context, TravelTrip trip) => trip.LandsOn is { } map ? RegionOf(context, map) : null;

    private void OnMapEntered(MapEnteredContext e)
    {
        var state = SyncedState();
        bool flew = state.Flew;
        state.Flew = false;
        if (!HasRunPerRegion(state) || RegionOf(e.Guest, e.Map) is not { } here)
        {
            return;
        }

        var data = Loaded.Game.SaveData;
        if (here.Name == state.Region)
        {
            data.Remove(LeftFromKey);
            if (!state.ChampionScriptQueued && RegionsToJoin(e.Guest, state).Any())
            {
                Loaded.Game.RunAtFieldBoundary(JoinWhatFitsNow);
            }

            return;
        }

        // From a bonus region too, where the player still has the team of the region they set out from
        if (data.Get(LeftFromKey) is null && state.LeftFrom is { } left
            && (RegionOf(e.Guest, left.Map) is not { } from || from.Name == state.Region))
        {
            data.Set(LeftFromKey, new Departure(left.Map, left.X, left.Y, flew ? FreshStartWays.Fly : FreshStartWays.Walking).ToBytes());
        }

        // Whoever walks over a map's edge too early is about to be sent back (RefuseTravel), so nothing changes over
        if (CanEnter(e.Guest, state, here))
        {
            QueueCrossing(state);
        }
    }

    private void QueueCrossing(GameState state)
    {
        if (!state.CrossingQueued)
        {
            state.CrossingQueued = true;
            Loaded.Game.RunAtFieldBoundary(OnCrossed);
        }
    }

    // The first moment the player can walk in another region, however they got there. A balloon's landing is done by then.
    private void OnCrossed(GuestContext context)
    {
        var state = SyncedState();

        // A load queues this twice, for the save and for CONTINUE
        if (!state.CrossingQueued)
        {
            return;
        }

        state.CrossingQueued = false;
        if (CrossedInto(context, state) is not { } here)
        {
            return;
        }

        if (Loaded.Crossings.Warn && Decide(context, state, here, WayHere()) == CrossingOutcome.StartFresh)
        {
            Loaded.Game.Scripts.RunAtFieldBoundary(CrossingScript);
            return;
        }

        EnterRegion(context, state, here);
    }

    private RegionFacts? CrossedInto(GuestContext context, GameState state) =>
        HasRunPerRegion(state) && RegionOf(context, Loaded.Game.Location.Map) is { } here && here.Name != state.Region ? here : null;

    // None when the save doesn't say where they came from, such as when they were here before the server's settings gave each
    // region its own run. A no couldn't take them back, so they aren't asked and keep everything.
    private FreshStartWays WayHere() => SavedDeparture()?.Way ?? FreshStartWays.None;

    private Departure? SavedDeparture() => Loaded.Game.SaveData.Get(LeftFromKey) is { } bytes ? Departure.FromBytes(bytes) : null;

    private void EnterRegion(GuestContext context, GameState state, RegionFacts here)
    {
        if (Arrive(context, state, here, WayHere()) == CrossingOutcome.StartFresh)
        {
            var spot = here.Beginning;
            Teleport(context, Loaded.Game.Ids.Maps[spot.Map], spot.X, spot.Y);
        }
    }

    private void DefineCrossingScript(ExpansionGame game)
    {
        var texts = Loaded.Texts.LaterRun;
        var ask = game.Scripts.Native("nuzlocke-crossing-yes-no", call =>
        {
            game.Functions.Call(call.Context, "ScriptMenu_YesNo", YesNoLeft, YesNoTop);
            game.Functions.Call(call.Context, "Menu_MoveCursorNoWrapAround", CursorOnNo);
        });

        // The warp needs the script to be over, and nothing has changed until then
        var answered = game.Scripts.Native("nuzlocke-crossing-answered", call =>
        {
            bool yes = call.GetVar(AnswerVar) != 0;
            game.RunAtFieldBoundary(context => OnCrossingAnswered(context, yes));
        });

        game.Scripts.Define(EverythingBackScript, s => s
            .LockAll()
            .MsgBox(Loaded.Texts.Champion.EverythingBack, MessageBox.Default)
            .ReleaseAll()
            .End());
        game.Scripts.Define(CrossingScript, s => s
            .LockAll()
            .MsgBox(texts.CrossingWarning, MessageBox.Default)
            .MsgBox(texts.CrossingBelongingsStay, MessageBox.Default)
            .Message(texts.CrossingQuestion)
            .WaitMessage()
            .CallNative(ask)
            .WaitState()
            .CloseMessage()
            .CallNative(answered)
            .ReleaseAll()
            .End());
    }

    private void OnCrossingAnswered(GuestContext context, bool yes)
    {
        var state = SyncedState();
        if (CrossedInto(context, state) is not { } here)
        {
            return;
        }

        if (!yes && SavedDeparture() is { } left)
        {
            Teleport(context, left.Map, left.X, left.Y);
            return;
        }

        EnterRegion(context, state, here);
    }

    private void Teleport(GuestContext context, MapId map, int x, int y)
    {
        var maps = Loaded.Game.Maps;
        var there = maps.Teleport(context, map, new MapArrival.Coordinates(x, y));
        if (!there.Accepted)
        {
            // Such as a tile past the 127 that Teleport takes, or a door
            Loaded.Mod.Log.Warn($"{PlayerName()} can't stand at ({x}, {y}) on {map}: {there.Reason}. They arrive at the map's own entrance.");
            maps.Teleport(context, map);
        }
    }

    /// <summary>Where the player was before they walked or flew into another region.</summary>
    private sealed record Departure(MapId Map, int X, int Y, FreshStartWays Way)
    {
        private const int Size = 16;

        public byte[] ToBytes()
        {
            byte[] bytes = new byte[Size];
            BinaryPrimitives.WriteUInt32LittleEndian(bytes, Map.Value);
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(4), X);
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(8), Y);
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(12), (int)Way);
            return bytes;
        }

        public static Departure? FromBytes(byte[] bytes) => bytes.Length != Size ? null : new Departure(
            new MapId(BinaryPrimitives.ReadUInt32LittleEndian(bytes)),
            BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(4)),
            BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(8)),
            (FreshStartWays)BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(12)));
    }
}
