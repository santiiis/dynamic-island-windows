namespace DynamicIsland.Services;

/// <summary>
/// The island's motion in one place: the spring of every moving part, the delays between them and how close counts
/// as there. A spring is told by how long one swing takes (response, s) and how quickly it calms down (damping
/// ratio: 1 arrives without overshoot, less bounces); stiffness and damping follow from those two.
/// </summary>
public static class MotionSpec
{
    public readonly record struct Preset(double Stiffness, double Damping, double Mass = 1)
    {
        public static Preset Of(double response, double dampingRatio, double mass = 1)
        {
            double w = 2 * Math.PI / response;
            return new Preset(w * w * mass, 2 * dampingRatio * w * mass, mass);
        }

        /// <summary>The same curve, played <paramref name="f"/> times faster.</summary>
        public Preset Faster(double f) => this with { Stiffness = Stiffness * f * f, Damping = Damping * f };

        /// <summary>Just as quick, without the overshoot (damping ratio 1).</summary>
        public Preset Calm => this with { Damping = 2 * Math.Sqrt(Stiffness * Mass) };

        /// <summary>How long it takes to settle (s), as an animation of it lasts.</summary>
        public double Duration() => new IslandSpringEase { Stiffness = Stiffness, Damping = Damping }.Duration.TotalSeconds;
    }

    // the four characters, for anything new
    public static readonly Preset Snappy = Preset.Of(0.30, 0.80);
    public static readonly Preset Bouncy = Preset.Of(0.40, 0.55);
    public static readonly Preset Smooth = Preset.Of(0.35, 1.00);
    public static readonly Preset Gentle = Preset.Of(0.60, 0.90);

    // ---- the island's outline
    // Width … ContentIn are not readonly: the debug panel (Ctrl+Alt+Shift+D) tunes them on the running island.
    // Width and height after Morph island (designbookmark.com, tokens.css): the width is stiffer, so a change lands
    // sideways first and then drops into place; folding, the height is 1.3 times stiffer.
    public static Preset Width = new(380, 24);
    public static Preset Height = new(300, 22);
    public static Preset HeightFolding = new(390, 22);
    /// <summary>A sung line's width: livelier than usual, a little past the size and back.</summary>
    public static readonly Preset WidthLively = new(230, 19);
    /// <summary>The corner radius never overshoots: a corner bulging past round looks broken, not alive.</summary>
    public static Preset Corner = Smooth;
    /// <summary>In from the edge and away into it.</summary>
    public static readonly Preset Lift = new(300, 24);
    /// <summary>Settings → "Fast animations": everything this many times quicker, with the same feel.</summary>
    public static readonly double FastFactor = Math.Sqrt(1.65);

    // ---- the island's body
    public static Preset Press = new(520, 18);
    /// <summary>Squash and stretch: underdamped, wobbles a couple of times like a drop of water.</summary>
    public static Preset Jelly = new(420, 12);
    public static readonly Preset Skew = new(300, 10);
    /// <summary>Floating to a place after a drag: the throw and the settle stay soft.</summary>
    public static readonly Preset Glide = new(560, 38);
    /// <summary>In the hand: follows it closely, without lag or wobble.</summary>
    public static readonly Preset Hand = new(1500, 72);
    public static readonly Preset Reach = new(210, 17);
    public static readonly Preset Lean = new(190, 16);
    /// <summary>The point of the outline nearest the cursor: quick, a little springy.</summary>
    public static Preset Lead = new(240, 15);
    /// <summary>The whole island after it: slower, goes part of the way.</summary>
    public static Preset Body = new(85, 13);
    public static readonly Preset CharacterJump = new(260, 9);

    // ---- content (a page, the pill's text) as the shape changes
    public static Preset ContentIn = Preset.Of(0.42, 1);
    public static readonly Preset ContentOut = Preset.Of(0.19, 1);
    public static readonly Preset ContentGrow = Width;
    public static readonly Preset ContentShrink = Preset.Of(0.26, 1);
    /// <summary>New content waits this long (s) for the outline to get going.</summary>
    public const double ContentDelay = 0.09;
    /// <summary>The scale content grows in from and shrinks out to.</summary>
    public const double ContentScale = 0.92;
    /// <summary>The blur (px) of content that is fully transparent; none at full opacity.</summary>
    public const double ContentBlur = 6;

    /// <summary>
    /// Opening, the height starts this long (s) after the width (it widens, then drops open); folding, the width
    /// waits for the height. Only when both change: a sung line that only widens must not lag behind the song.
    /// </summary>
    public const double StageDelay = 0.05;

    // ---- the island's moments
    /// <summary>
    /// Coming out of a point (shown again, or at start): wider first, then taller, each a little past its size and
    /// back; stretched tall as it comes out, it wobbles round.
    /// </summary>
    public static readonly Preset EmergeWidth = Preset.Of(0.42, 0.7);
    public static readonly Preset EmergeHeight = Preset.Of(0.46, 0.58);
    /// <summary>The point it comes out of (DIP) and how long the height waits for the width (s).</summary>
    public const double EmergeDot = 12, EmergeDelay = 0.05;
    public const double EmergeStretch = 0.18;

    /// <summary>
    /// The second bubble (two live activities at once): pulled out of the pill's end, it stays tied to it by a neck
    /// that thins until it tears, and it comes to rest a gap away; going back, the neck catches it and draws it in.
    /// </summary>
    public static readonly Preset SplitOut = Preset.Of(0.55, 0.62);
    public static readonly Preset SplitIn = Preset.Of(0.5, 0.86);
    public const double SplitGap = 8;
    /// <summary>The neck tears this far (of the gap) before the bubble's place: it snaps just short of arriving.</summary>
    public const double SplitTear = 0.9;
    /// <summary>The bubble waits for the pill to settle a little (s); poked, it dips towards the pill (per second of its travel).</summary>
    public const double SplitDelay = 0.12, SplitPoke = 2.2;
    /// <summary>How hard the pill's jelly is kicked: by the neck tearing, by a poke on the bubble.</summary>
    public const double SplitTearKick = 1.2, SplitPokeKick = 1.5;

    /// <summary>
    /// A notification's drop: it falls from above under gravity (DIP/s²), the island's top reaching up for it, and
    /// pours in; the island gives under it (px/s down, and squashed by that much a second).
    /// </summary>
    public const double DropGravity = 2400, DropRadius = 6, DropSag = 90, DropSquash = 1.1;
    /// <summary>How long the drop gathers before it lets go (s), and how hard it kicks the island's jelly landing.</summary>
    public const double DropForms = 0.12, DropKick = 2.5;

    /// <summary>
    /// The cursor over the folded pill: it leans towards it (at most this far, DIP) and grows a little; near it, the
    /// nearest point of its edge reaches out at most <see cref="ReachLead"/> and the whole island follows part way.
    /// </summary>
    public const double MagnetX = 4, MagnetY = 1.5, HoverScale = 1.03, ReachLead = 12, ReachBody = 0.42;
    public static readonly Preset Hover = Snappy;
    /// <summary>A press: down to this, quickly and without a bounce (<see cref="PressDown"/>); let go, back on <see cref="Press"/>, past full and back.</summary>
    public const double PressScale = 0.96;
    public static readonly Preset PressDown = Preset.Of(0.16, 0.9);

    /// <summary>A refusal or an error: a short shake sideways (about 7 px each way, three swings).</summary>
    public static readonly Preset Shake = new(2200, 14);
    public const double ShakeKick = 330;

    /// <summary>A digit turning over (a clock, a countdown): the old one rolls up and out, the new one in.</summary>
    public static readonly Preset Digit = Preset.Of(0.36, 0.8);
    public const double DigitStagger = 0.04;
    /// <summary>A number that changes again sooner than this (s) just changes: a drum that never rests is noise.</summary>
    public const double DigitCalm = 0.6;

    /// <summary>A ring or bar of progress following its value; changes smaller than this (px along it) just land.</summary>
    public static readonly Preset Progress = Smooth;
    public const double ProgressVisible = 0.6;

    /// <summary>A new cover: the old one turns away (s), the new one turns in on this spring; the colour glides (s).</summary>
    public const double CoverTurnOut = 0.1, CoverColour = 0.6;
    /// <summary>A new cover where it can't turn (a tile's background): the new one fades in over the old (s).</summary>
    public const double CoverFade = 0.4;
    public static readonly Preset CoverTurnIn = Bouncy;
    /// <summary>
    /// A new cover of music already shown waits until it has stayed this long (s): YouTube Music in Chrome shows its
    /// own icon for a moment before the song's cover.
    /// </summary>
    public const double CoverSettle = 0.6;
    /// <summary>Between two songs a player may say "paused" for a moment: that long (s) the music keeps its place on the island.</summary>
    public const double SongGap = 1.5;

    // ---- how close counts as there, in the value's own units
    public const double Px = 0.15;
    public const double Scale = 0.0006;
    public const double Degrees = 0.02;
    public const double Fraction = 0.002;

    /// <summary>The longest step one frame takes (s): after a hitch the motion goes on from where it was instead of jumping ahead.</summary>
    public const double MaxStep = 1 / 30.0;
}
