using EmeraldExpansion.Sdk;

namespace EmeraldExpansion.Mods.Nuzlocke;

/// <summary>
/// The Trainer Card looks a Nuzlocke Champion chooses from. A look is kept by its ID, so a character's card stays the same
/// when the list or a name in texts.json changes.
/// </summary>
internal static class CardLooks
{
    private const string StarterPrefix = "starter:";

    private static readonly double[] RainbowHues = [0.0, 0.07, 0.15, 0.33, 0.52, 0.64, 0.78];
    private static readonly double[] SunsetHues = [0.75, 0.88, 0.97, 0.03, 0.08, 0.12, 0.15];
    private static readonly double[] OceanValues = [1.0, 0.97, 0.93, 0.88, 0.82, 0.76, 0.70];
    private static readonly double[] AuroraHues = [0.33, 0.40, 0.47, 0.55, 0.65, 0.75, 0.82];

    private static readonly TrainerCardColor Red = TrainerCardColor.FromHsv(0.0);
    private static readonly TrainerCardColor Gold = TrainerCardColor.FromHsv(0.12);
    private static readonly TrainerCardColor Blue = TrainerCardColor.FromHsv(0.6);
    private static readonly TrainerCardColor Platinum = TrainerCardColor.Grey();

    /// <summary>The 16 colours, in the order the grid shows them.</summary>
    public static IReadOnlyList<(string Id, TrainerCardColor Color)> Colours { get; } =
    [
        ("red", Red),
        ("orange", TrainerCardColor.FromHsv(0.05)),
        ("gold", TrainerCardColor.FromHsv(0.11)),
        ("yellow", TrainerCardColor.FromHsv(0.17)),
        ("lime", TrainerCardColor.FromHsv(0.25)),
        ("green", TrainerCardColor.FromHsv(0.36)),
        ("teal", TrainerCardColor.FromHsv(0.47)),
        ("cyan", TrainerCardColor.FromHsv(0.53)),
        ("sky", TrainerCardColor.FromHsv(0.58)),
        ("blue", TrainerCardColor.FromHsv(0.64)),
        ("indigo", TrainerCardColor.FromHsv(0.70)),
        ("violet", TrainerCardColor.FromHsv(0.76)),
        ("pink", TrainerCardColor.FromHsv(0.83)),
        ("rose", TrainerCardColor.FromHsv(0.92)),
        ("platinum", Platinum),
        ("midnight", TrainerCardColor.FromHsv(0.68, 1.0, 0.45)),
    ];

    // The designs every Champion can choose
    private static readonly (string Id, TrainerCardLook Look)[] Patterns =
    [
        ("rainbow-down", Bands(RainbowHues, TrainerCardBandDirection.Down)),
        ("rainbow-across", Bands(RainbowHues, TrainerCardBandDirection.Across)),
        ("sunset", Bands(SunsetHues, TrainerCardBandDirection.Down)),
        ("ocean-deep", TrainerCardLook.Bands([.. OceanValues.Select(v => TrainerCardColor.FromHsv(0.55, 1.0, v))], TrainerCardBandDirection.Down)),
        ("aurora", Bands(AuroraHues, TrainerCardBandDirection.Across)),
        ("two-tone", TrainerCardLook.Bands([Red, Blue], TrainerCardBandDirection.Down)),
        ("checkerboard", TrainerCardLook.Checkerboard(Red, Platinum, 2)),
        ("stripes", TrainerCardLook.DiagonalStripes([Red, Gold, Blue], 3)),
    ];

    // One per region won
    private static readonly Dictionary<string, TrainerCardLook> Regions = new(StringComparer.Ordinal)
    {
        // The sea over sand
        [WonRegion.Hoenn] = Split(TrainerCardColor.FromRgb(60, 140, 220), TrainerCardColor.FromRgb(222, 196, 120), 2, 1),
        // A Poké Ball's red over white
        [WonRegion.Kanto] = Split(TrainerCardColor.FromRgb(220, 50, 50), Platinum, 2, 1),
    };

    // The starter's two main colours, by the first species of its line
    private static readonly Dictionary<string, TrainerCardLook> Starters = new(StringComparer.Ordinal)
    {
        ["TREECKO"] = Starter((110, 190, 90), (230, 90, 90)),
        ["TORCHIC"] = Starter((240, 120, 50), (250, 210, 90)),
        ["MUDKIP"] = Starter((80, 150, 220), (240, 140, 60)),
        ["BULBASAUR"] = Starter((90, 190, 170), (110, 180, 80)),
        ["CHARMANDER"] = Starter((240, 130, 60), (250, 220, 130)),
        ["SQUIRTLE"] = Starter((110, 180, 220), (200, 140, 80)),
    };

    // The series' usual type colours, some darkened so that no two look alike on the card
    private static readonly (string Id, TrainerCardLook Look)[] Types =
    [
        Type("normal", 168, 167, 122),
        Type("fire", 238, 129, 48),
        Type("water", 99, 144, 240),
        Type("electric", 247, 208, 44),
        Type("grass", 122, 199, 76),
        Type("ice", 150, 217, 214),
        Type("fighting", 194, 46, 40, 0.8),
        Type("poison", 163, 62, 161),
        Type("ground", 226, 191, 101),
        Type("flying", 169, 143, 243),
        Type("psychic", 249, 85, 135),
        Type("bug", 166, 185, 26),
        Type("rock", 182, 161, 54, 0.75),
        Type("ghost", 115, 87, 151, 0.7),
        Type("dragon", 111, 53, 252),
        Type("dark", 112, 87, 70, 0.65),
        Type("steel", 183, 183, 206),
        Type("fairy", 214, 133, 173),
    ];

    private static readonly Dictionary<string, TrainerCardLook> ById = BuildById();

    /// <summary>Whether a species has a starter design; <paramref name="species"/> is the first of its line, such as <c>MUDKIP</c>.</summary>
    public static bool IsStarter(string species) => Starters.ContainsKey(species);

    /// <summary>The designs a Champion can choose, in the order the list shows them, named by texts.json, or by the starter.</summary>
    /// <param name="texts">The names.</param>
    /// <param name="regionsWon">The regions won, whose designs are offered.</param>
    /// <param name="starter">The first species of a starter's line that's in the party, or null.</param>
    public static IReadOnlyList<(string Id, TrainerCardDesignOption Option)> Designs(
        CardLookTexts texts, IReadOnlyList<string> regionsWon, string? starter)
    {
        var designs = new List<(string, TrainerCardDesignOption)>();
        foreach (var (id, look) in Patterns)
        {
            designs.Add((id, new(texts.Designs[id], look)));
        }

        foreach (string region in regionsWon)
        {
            if (Regions.TryGetValue(region, out var look))
            {
                designs.Add((RegionId(region), new(texts.Regions[region], look)));
            }
        }

        if (starter is not null && Starters.TryGetValue(starter, out var starterLook))
        {
            designs.Add((StarterPrefix + starter, new(starter, starterLook)));
        }

        foreach (var (id, look) in Types)
        {
            designs.Add((id, new(texts.Designs[id], look)));
        }

        return designs;
    }

    /// <summary>The look of <paramref name="id"/>, or null if this version of the mod has none.</summary>
    public static TrainerCardLook? Find(string id) => ById.GetValueOrDefault(id);

    private static Dictionary<string, TrainerCardLook> BuildById()
    {
        var looks = new Dictionary<string, TrainerCardLook>(StringComparer.Ordinal);
        foreach (var (id, color) in Colours)
        {
            looks.Add(id, TrainerCardLook.Solid(color));
        }

        foreach (var (id, look) in Patterns.Concat(Types))
        {
            looks.Add(id, look);
        }

        foreach (var (region, look) in Regions)
        {
            looks.Add(RegionId(region), look);
        }

        foreach (var (species, look) in Starters)
        {
            looks.Add(StarterPrefix + species, look);
        }

        return looks;
    }

    private static string RegionId(string region) => "region:" + region;

    /// <summary>A type's colour. A lightness below 1 darkens the card's bands and leaves the lines behind its text pale, so the text stays easy to read.</summary>
    private static (string Id, TrainerCardLook Look) Type(string id, byte r, byte g, byte b, double lightness = 1.0)
    {
        var pale = TrainerCardColor.FromRgb(r, g, b);
        var bands = TrainerCardColor.FromRgb(r, g, b, lightness);
        return (id, TrainerCardLook.Solid(TrainerCardColor.FromRamp(pale.Highlight, pale.Light, bands.Mid, bands.Shade, bands.Dark)));
    }

    private static TrainerCardLook Starter((byte R, byte G, byte B) main, (byte R, byte G, byte B) second) =>
        Split(TrainerCardColor.FromRgb(main.R, main.G, main.B), TrainerCardColor.FromRgb(second.R, second.G, second.B), 3, 1);

    private static TrainerCardLook Bands(double[] hues, TrainerCardBandDirection direction) =>
        TrainerCardLook.Bands([.. hues.Select(h => TrainerCardColor.FromHsv(h))], direction);

    /// <summary>One colour over another, in the given shares of the card's height.</summary>
    private static TrainerCardLook Split(TrainerCardColor top, TrainerCardColor bottom, int topShare, int bottomShare) =>
        TrainerCardLook.Bands(
            [.. Enumerable.Repeat(top, topShare), .. Enumerable.Repeat(bottom, bottomShare)],
            TrainerCardBandDirection.Down);
}
