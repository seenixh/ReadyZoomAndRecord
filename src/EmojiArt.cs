using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;

namespace ReadyZoom;

/// <summary>
/// Color emoji for the emoji tool, drawn as shapes so they stay sharp at any size. WPF draws emoji in black and white
/// only, so the color layers are read from the Windows emoji font (Segoe UI Emoji) and drawn one over another.
/// </summary>
internal static class EmojiArt
{
    /// <summary>The emoji offered, in groups. Each one is a single character the font has in color.</summary>
    public static readonly (string Name, string Chars)[] Groups =
    {
        ("Faces", "😀😃😄😁😆😅😂🤣😊😇🙂😉😍🥰😘😋😛😜🤪😎🤩🥳🤔🤨😐😑😶🙄😏😒😴😮😯😲😳🥺😢😭😤😠😡🤯😱😨😰🤗🤭🤫😬🙃😷🤒🤕🤢🤮🥵🥶😵😈👻💀👽🤖💩"),
        ("Hands", "👍👎👏🙌👋✌🤞👌🤙👉👈👆👇✋🤝🙏💪✍👀"),
        ("Marks and symbols", "✅❌✔✖➕➖⭕❓❗⚠🚫💯❤🧡💛💚💙💜🖤🤍💔💡🔥⭐🌟✨⚡💥"),
        ("Arrows", "➡⬅⬆⬇↩🔄"),
        ("Things", "🎉🎊🎁🏆🥇🎯📌📍📎✏📝📅⏰⌛🔒🔓🔑🔔📢💬💭📷🎥💻📱🖱⌨🖨🔍🔎💰💲📈📉"),
        ("Nature and travel", "☕🍕🎂🌈☀🌙☁❄🌸🍀🐱🐶🦄🚀✈🚗🏠"),
    };

    /// <summary>Symbols and icons, by subject (the Symbols tab). Each one is a single character the font has in color.</summary>
    public static readonly (string Name, string Chars)[] Symbols =
    {
        ("Science", "🔬🔭🧪🧫🧬⚗🧲⚛🌡💊💉🩺🩸🦠🧮📡🛰🚀🪐☄🌌⚙🔋💡🥼🩻🧯🔍"),
        ("Buildings", "🏠🏡🏘🏚🏢🏬🏣🏤🏥🏦🏨🏩🏪🏫🏭🏯🏰💒🗼🗽⛪🕌🛕🕍⛩🕋🏛🏟🏗🛖⛺🏙"),
        ("Garden", "🌱🌿☘🍀🌷🌹🥀🌻🌼🌺🌸💐🪴🌵🌳🌲🍂🍁🪵🪨🐝🐞🦋🐛🐌🪱🥕🍅🥬🌽🧺🪣🚿⛲🏡"),
        ("Nature", "🌍🌎🌏🏔⛰🌋🗻🏕🏞🌅🌄🌠🌈☀🌤⛅🌥☁🌦🌧⛈🌩🌨❄☃⛄🌬💨🌪🌫🌊💧💦☔⚡🔥🌙🌑🌕⭐🍄🌾"),
        ("Ocean", "🌊🏝🏖🌅🐚🪸⚓🛟🧜🏄🏊🤿🌴🧭🐳🐬🐟🦈⛵🚢"),
        ("Ships", "🚢⛴🛳🚤🛥⛵🛶🚣⚓🛟🧭🪝🏴🔱"),
        ("Vehicles", "🚗🚕🚙🚌🚎🏎🚓🚑🚒🚐🛻🚚🚛🚜🏍🛵🚲🛴🛹🛼🦽🦼🚂🚆🚇🚊🚝🚄🚅🚈🚞🚋🚃🚍🚔🚖🚘🛺🚁🚠🚡🚟"),
        ("Navigation", "🧭🗺📍📌🚩🏁🎌🏳🗾🛰📡🔭⚓🧳🚏⛽🅿🛣🔀🔁🔃➡⬅⬆⬇↗↘↙↖↕↔🔼🔽⏩⏪⏫⏬🔄🎯"),
        ("Architecture", "🏛🏗🧱🪨🪵🏰🏯🗼🗽🌉🌁🏟⛲⛩🕌⛪🏙🌆🌇🏘📐📏🪜🛖🏚"),
        ("Animals", "🐶🐱🐭🐹🐰🦊🐻🐼🐨🐯🦁🐮🐷🐸🐵🐔🐧🐦🐤🦆🦅🦉🦇🐺🐗🐴🦄🐝🐞🦋🐢🐍🦎🦖🦕🐘🦏🦛🦒🦓🦍🐪🐫🦘🦬🐃🐂🐄🐎🐖🐏🐑🐐🦌🐕🐈🐓🦃🦚🦜🦢🦩🐇🦝🦨🦡🦫🦦🦥🐁🐀🐿🦔"),
        ("Sea creatures", "🐙🦑🦐🦞🦀🐡🐠🐟🐬🐳🐋🦈🦭🐊🐢🪼🐚🪸🦪"),
        ("Ocean items", "🐚🪸⚓🛟🎣🤿🏄🏊🌊💧🧭🔱🗿🦪🏝🏖🪣⛱"),
        ("Food items", "🍏🍎🍐🍊🍋🍌🍉🍇🍓🫐🍈🍒🍑🥭🍍🥥🥝🍅🍆🥑🥦🥬🥒🌶🫑🌽🥕🧄🧅🥔🍠🥐🥯🍞🥖🥨🧀🥚🍳🧈🥞🧇🥓🥩🍗🍖🌭🍔🍟🍕🥪🌮🌯🥗🍝🍜🍲🍛🍣🍱🥟🍤🍙🍚🍘🍥🥠🍢🍡🍧🍨🍦🥧🧁🍰🎂🍮🍭🍬🍫🍿🍩🍪🌰🥜🍯🥛🍼☕🍵🧃🥤🍶🍺🍻🥂🍷🥃🍸🍹🧉🧊"),
        ("Pets", "🐶🐕🦮🐩🐱🐈🐹🐰🐇🐭🐁🐦🦜🐠🐟🐢🦎🐍🐴🐾🦴🧶"),
        ("Furniture", "🛋🪑🛏🚪🪟🪞🚽🚿🛁🧸🖼🕰🪔💡🛗🧺🗄🗃🪴🛒🧹🪣🧴🧼🧽"),
        ("Tools", "🔨🪓⛏⚒🛠🗡⚔🔧🪛🔩⚙🗜⚖🦯🔗⛓🪝🧰🧲🪜📏📐✂🖊🖋✒🖌🖍📎🔦🧯🪚🔪🪤"),
        ("Computers", "💻🖥🖨⌨🖱🖲💽💾💿📀🧮📱📲☎📞📟📠🔌🔋🪫🕹🎮📷📹📼🎧🎤📺📻"),
        ("Networks", "🌐📡🛰📶🛜🔗📧📨📩📤📥📬📮💬💭🗨🔒🔓🔐🔑☁🔄🔀🔃🆔🆗🆕📳📴"),
        ("General shapes", "🔴🟠🟡🟢🔵🟣🟤⚫⚪🟥🟧🟨🟩🟦🟪🟫⬛⬜◼◻◾◽▪▫🔶🔷🔸🔹🔺🔻💠🔘🔲🔳⭐✴❇✳❤💟♦♠♣♥"),
        ("Hazardous symbols", "☢☣⚠🚫⛔☠💀🧪🔥💣🧨🦠⚡🔞📵🚭🚱🚯🚷🚳"),
        ("Danger symbols", "⚠🚨🛑⛔🚫❗‼❌⭕🆘💥☠🔥⚡🧯🚧🔔📛"),
        ("Airplanes and airships", "✈🛩🛫🛬🪂🚁🛸🚀🎈🪁🛰💺"),
        ("Streets", "🛣🚦🚥🚧🚏🚸⛽🅿🏙🌃🌆🌇🛤🚶🏃🚲🛴🗺🏪🏢♿🚻🚾"),
        ("Roads", "🛣🛤🚧🚦🚥🛑⛔🚸🚳🚷🚫🔀↩↪⤴⤵⬆➡⬇⬅↗↘↙↖🛞🏁"),
        ("Traffic items", "🚦🚥🛑🚧🚨🚔🚓🚑🚒🚖🚕🚌🚏🚸🅿⛽🚇🚉🛞🔰"),
    };

    // Ink colors (before the stamps, which use them).
    static readonly Color Red = Color.FromRgb(0xC6, 0x28, 0x28), Green = Color.FromRgb(0x2E, 0x7D, 0x32), Blue = Color.FromRgb(0x15, 0x65, 0xC0);

    /// <summary>The rubber stamps (the last subject on the Symbols tab): a word in a double frame, in the ink it usually comes in.</summary>
    public static readonly (string Text, Color Ink)[] Stamps =
    {
        ("APPROVED", Green),
        ("NOT APPROVED", Red),
        ("REJECTED", Red),
        ("ACCEPTED", Green),
        ("PAID", Green),
        ("PAST DUE", Red),
        ("RECEIVED", Blue),
        ("DRAFT", Blue),
        ("FINAL", Blue),
        ("REVISED", Blue),
        ("CONFIDENTIAL", Red),
        ("TOP SECRET", Red),
        ("COPY", Blue),
        ("ORIGINAL", Blue),
        ("VOID", Red),
        ("CANCELED", Red),
        ("URGENT", Red),
        ("IMPORTANT", Red),
        ("PENDING", Blue),
        ("REVIEWED", Green),
        ("VERIFIED", Green),
        ("COMPLETED", Green),
        ("DONE", Green),
        ("SAMPLE", Blue),
        ("SIGN HERE", Blue),
        ("FOR REVIEW", Blue),
        ("NEW", Blue),
        ("SOLD", Red),
    };

    public const string StampsName = "Rubber stamps";
    const string StampPrefix = "stamp:";

    /// <summary>How a rubber stamp is kept with the emoji (and in the settings).</summary>
    public static string Stamp(string text) => StampPrefix + text;
    public static bool IsStamp(string emoji) => emoji.StartsWith(StampPrefix, StringComparison.Ordinal);

    /// <summary>The emoji in a string, one by one.</summary>
    public static IEnumerable<string> Split(string s) => s.EnumerateRunes().Select(r => r.ToString());

    static readonly Lazy<HashSet<string>> all = new(() => Groups.Concat(Symbols).SelectMany(g => Split(g.Chars))
        .Concat(Stamps.Select(t => Stamp(t.Text))).ToHashSet());
    public static bool Known(string emoji) => all.Value.Contains(emoji);

    /// <summary>The subject on the Symbols tab that has it (the stamps are the last one), trying <paramref name="first"/>
    /// first; -1 when it is on none.</summary>
    public static int SymbolGroupOf(string emoji, int first)
    {
        if (IsStamp(emoji)) return Stamps.Any(t => Stamp(t.Text) == emoji) ? Symbols.Length : -1;
        bool Has(int i) => i >= 0 && i < Symbols.Length && Split(Symbols[i].Chars).Contains(emoji);
        if (Has(first)) return first;
        for (int i = 0; i < Symbols.Length; i++) if (Has(i)) return i;
        return -1;
    }

    public static bool InEmojiTab(string emoji) => Groups.Any(g => Split(g.Chars).Contains(emoji));

    /// <summary>Width over height of the box it is drawn in: 1 for an emoji, wider for a stamp.</summary>
    public static double Aspect(string emoji)
    {
        if (!IsStamp(emoji)) return 1;
        var img = Image(emoji);
        return img.Height > 0 ? img.Width / img.Height : 1;
    }

    sealed class ColorFont
    {
        public required GlyphTypeface Face;
        public required Dictionary<int, ushort> Glyphs;                       // character → glyph
        public required Dictionary<ushort, (int First, int Count)> Layered;   // glyph → its color layers
        public required (ushort Glyph, ushort Color)[] Layers;
        public required Color[] Palette;
    }

    static readonly Lazy<ColorFont?> font = new(Load);
    static readonly Dictionary<string, ImageSource> cache = new();

    /// <summary>The emoji as a picture (cached; frozen, so any window can show it).</summary>
    public static ImageSource Image(string emoji)
    {
        if (cache.TryGetValue(emoji, out var img)) return img;
        var group = new DrawingGroup();
        try { if (IsStamp(emoji)) DrawStamp(group, emoji[StampPrefix.Length..]); else Draw(group, emoji); }
        catch (Exception ex) { Log.Error("emoji " + emoji, ex); }
        if (group.Children.Count == 0) DrawAsText(group, emoji);
        group.Freeze();
        var di = new DrawingImage(group);
        di.Freeze();
        cache[emoji] = di;
        return di;
    }

    static void Draw(DrawingGroup group, string emoji)
    {
        var f = font.Value;
        if (f == null || emoji.Length == 0) return;
        if (!f.Glyphs.TryGetValue(char.ConvertToUtf32(emoji, 0), out ushort g)) return;
        const double Em = 100;
        if (f.Layered.TryGetValue(g, out var rec))
        {
            for (int i = 0; i < rec.Count; i++)
            {
                var (glyph, color) = f.Layers[rec.First + i];
                var shape = f.Face.GetGlyphOutline(glyph, Em, Em);
                if (shape == null || shape.IsEmpty()) continue;
                var brush = new SolidColorBrush(color < f.Palette.Length ? f.Palette[color] : Colors.Black);   // 0xFFFF: the text color
                brush.Freeze();
                group.Children.Add(new GeometryDrawing(brush, null, shape));
            }
        }
        else
        {
            var shape = f.Face.GetGlyphOutline(g, Em, Em);
            if (shape != null && !shape.IsEmpty()) group.Children.Add(new GeometryDrawing(Brushes.Black, null, shape));
        }
    }

    /// <summary>A rubber stamp: the word in heavy capitals inside a thick and a thin frame, slightly tilted, with small
    /// gaps where the ink didn't take (the same gaps every time for a word).</summary>
    static void DrawStamp(DrawingGroup group, string text)
    {
        var ink = Stamps.FirstOrDefault(t => t.Text == text).Ink;
        if (ink.A == 0) ink = Red;
        var ft = new FormattedText(text, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            new Typeface("Arial Black"), 40, Brushes.Black, 1);
        var word = ft.BuildGeometry(new Point(0, 0));
        var tb = word.Bounds;
        if (tb.IsEmpty) return;
        const double PadX = 20, PadY = 14, Thick = 6, Gap = 4, Thin = 2.2;
        var box = new Rect(tb.X - PadX, tb.Y - PadY, tb.Width + 2 * PadX, tb.Height + 2 * PadY);
        static Rect Shrunk(Rect r, double by) => new(r.X + by, r.Y + by, Math.Max(0, r.Width - 2 * by), Math.Max(0, r.Height - 2 * by));
        static Geometry Ring(Rect r, double t, double corner) => new CombinedGeometry(GeometryCombineMode.Exclude,
            new RectangleGeometry(r, corner, corner), new RectangleGeometry(Shrunk(r, t), Math.Max(0, corner - t), Math.Max(0, corner - t)));
        var ink1 = new GeometryGroup { FillRule = FillRule.Nonzero };
        ink1.Children.Add(Ring(box, Thick, 10));
        ink1.Children.Add(Ring(Shrunk(box, Thick + Gap), Thin, 5));
        ink1.Children.Add(word);
        uint seed = 2166136261;
        foreach (char c in text) seed = (seed ^ c) * 16777619;
        var rnd = new Random((int)(seed & 0x7FFFFFFF));
        var gaps = new GeometryGroup();
        int n = (int)(box.Width * box.Height / 240);
        for (int i = 0; i < n; i++)
        {
            double r = 0.5 + rnd.NextDouble() * rnd.NextDouble() * 2.8;
            gaps.Children.Add(new EllipseGeometry(new Point(box.X + rnd.NextDouble() * box.Width, box.Y + rnd.NextDouble() * box.Height),
                r * (0.6 + rnd.NextDouble() * 0.8), r));
        }
        var worn = Geometry.Combine(ink1, gaps, GeometryCombineMode.Exclude, null);
        var brush = new SolidColorBrush(Color.FromArgb(0xE8, ink.R, ink.G, ink.B));
        brush.Freeze();
        group.Children.Add(new GeometryDrawing(brush, null, worn));
        group.Transform = new RotateTransform(-4, box.X + box.Width / 2, box.Y + box.Height / 2);
    }

    /// <summary>No color font (or not that emoji): Windows' black-and-white drawing of it.</summary>
    static void DrawAsText(DrawingGroup group, string emoji)
    {
        var ft = new FormattedText(emoji, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            new Typeface("Segoe UI Emoji"), 100, Brushes.Black, 1);
        var shape = ft.BuildGeometry(new Point(0, 0));
        if (!shape.IsEmpty()) group.Children.Add(new GeometryDrawing(Brushes.Black, null, shape));
        else group.Children.Add(new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(new Rect(0, 0, 100, 100))));
    }

    // ---- reading the font: its character map (cmap, format 12), color layers (COLR, version 0 records) and colors (CPAL)

    static ColorFont? Load()
    {
        try
        {
            string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), "seguiemj.ttf");
            if (!File.Exists(path)) return null;
            byte[] d = File.ReadAllBytes(path);
            var tables = new Dictionary<string, int>();
            int count = U16(d, 4);
            for (int i = 0; i < count; i++)
            {
                int at = 12 + 16 * i;
                tables[System.Text.Encoding.ASCII.GetString(d, at, 4)] = (int)U32(d, at + 8);
            }
            if (!tables.TryGetValue("cmap", out int cmap) || !tables.TryGetValue("COLR", out int colr) || !tables.TryGetValue("CPAL", out int cpal)) return null;

            var glyphs = new Dictionary<int, ushort>();
            int subtables = U16(d, cmap + 2);
            for (int i = 0; i < subtables; i++)
            {
                int st = cmap + (int)U32(d, cmap + 4 + 8 * i + 4);
                if (U16(d, st) != 12) continue;
                long groups = U32(d, st + 12);
                for (long k = 0; k < groups; k++)
                {
                    int at = st + 16 + (int)(12 * k);
                    uint first = U32(d, at), last = U32(d, at + 4), glyph = U32(d, at + 8);
                    for (uint c = first; c <= last && c - first < 0x10000; c++) glyphs.TryAdd((int)c, (ushort)(glyph + c - first));
                }
            }

            int baseCount = U16(d, colr + 2), baseAt = colr + (int)U32(d, colr + 4), layerAt = colr + (int)U32(d, colr + 8), layerCount = U16(d, colr + 12);
            var layered = new Dictionary<ushort, (int, int)>(baseCount);
            for (int i = 0; i < baseCount; i++)
            {
                int at = baseAt + 6 * i;
                layered[U16(d, at)] = (U16(d, at + 2), U16(d, at + 4));
            }
            var layers = new (ushort, ushort)[layerCount];
            for (int i = 0; i < layerCount; i++) layers[i] = (U16(d, layerAt + 4 * i), U16(d, layerAt + 4 * i + 2));

            int entries = U16(d, cpal + 2), recordsAt = cpal + (int)U32(d, cpal + 8), first0 = U16(d, cpal + 12);
            var palette = new Color[entries];
            for (int i = 0; i < entries; i++)
            {
                int at = recordsAt + 4 * (first0 + i);
                if (at + 3 >= d.Length) break;
                palette[i] = Color.FromArgb(d[at + 3], d[at + 2], d[at + 1], d[at]);      // stored blue, green, red, alpha
            }

            return new ColorFont { Face = new GlyphTypeface(new Uri(path)), Glyphs = glyphs, Layered = layered, Layers = layers, Palette = palette };
        }
        catch (Exception ex)
        {
            Log.Error("emoji font", ex);
            return null;
        }
    }

    static ushort U16(byte[] d, int at) => (ushort)(d[at] << 8 | d[at + 1]);
    static uint U32(byte[] d, int at) => (uint)(d[at] << 24 | d[at + 1] << 16 | d[at + 2] << 8 | d[at + 3]);
}
