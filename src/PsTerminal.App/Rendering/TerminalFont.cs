using System.Windows;
using System.Windows.Media;

namespace PsTerminal.App.Rendering;

/// <summary>Моноширинний шрифт терміналу і розміри клітинки, вирівняні до пікселів екрана.</summary>
public sealed class TerminalFont
{
    public const string FallbackFamily = "Consolas";

    public TerminalFont(string familyName, double sizePt, double pixelsPerDip)
    {
        PixelsPerDip = pixelsPerDip;
        EmSize = sizePt * 96.0 / 72.0;
        Family = ResolveFamily(familyName);
        FallbackTypefaceFamily = new FontFamily($"{Family.Source}, Segoe UI Symbol, Segoe UI Emoji, Microsoft YaHei, Malgun Gothic, Global User Interface");

        Typefaces =
        [
            new Typeface(Family, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal),
            new Typeface(Family, FontStyles.Normal, FontWeights.Bold, FontStretches.Normal),
            new Typeface(Family, FontStyles.Italic, FontWeights.Normal, FontStretches.Normal),
            new Typeface(Family, FontStyles.Italic, FontWeights.Bold, FontStretches.Normal),
        ];
        Faces = new GlyphTypeface[4];
        for (int i = 0; i < 4; i++)
        {
            if (!Typefaces[i].TryGetGlyphTypeface(out var gt))
            {
                if (i == 0) throw new InvalidOperationException($"Шрифт {Family.Source} недоступний");
                gt = Faces[0];
            }
            Faces[i] = gt;
        }

        var regular = Faces[0];
        double advance = regular.CharacterToGlyphMap.TryGetValue('M', out var gi)
            ? regular.AdvanceWidths[gi] * EmSize
            : EmSize * 0.6;
        double lineHeight = regular.Height * EmSize;

        CellWidth = Math.Max(1, Math.Round(advance * pixelsPerDip)) / pixelsPerDip;
        CellHeight = Math.Max(1, Math.Ceiling(lineHeight * pixelsPerDip)) / pixelsPerDip;
        double ascent = regular.Baseline * EmSize;
        Baseline = Math.Round((ascent + (CellHeight - lineHeight) / 2) * pixelsPerDip) / pixelsPerDip;
        UnderlineThickness = Math.Max(1 / pixelsPerDip, Math.Round(regular.UnderlineThickness * EmSize * pixelsPerDip) / pixelsPerDip);
        UnderlineOffset = Math.Min(CellHeight - UnderlineThickness, Baseline - regular.UnderlinePosition * EmSize);
        StrikeOffset = Baseline - regular.StrikethroughPosition * EmSize;
    }

    public FontFamily Family { get; }
    public FontFamily FallbackTypefaceFamily { get; }
    public double EmSize { get; }
    public double PixelsPerDip { get; }
    public Typeface[] Typefaces { get; }
    public GlyphTypeface[] Faces { get; }
    public double CellWidth { get; }
    public double CellHeight { get; }
    public double Baseline { get; }
    public double UnderlineOffset { get; }
    public double UnderlineThickness { get; }
    public double StrikeOffset { get; }

    private static FontFamily ResolveFamily(string name)
    {
        if (IsInstalled(name)) return new FontFamily(name);
        return new FontFamily(FallbackFamily);
    }

    public static bool IsInstalled(string name) =>
        Fonts.SystemFontFamilies.Any(f => string.Equals(f.Source, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>Список встановлених моноширинних шрифтів (для налаштувань).</summary>
    public static IReadOnlyList<string> MonospaceFamilies()
    {
        var result = new List<string>();
        foreach (var family in Fonts.SystemFontFamilies)
        {
            try
            {
                var tf = new Typeface(family, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
                if (!tf.TryGetGlyphTypeface(out var gt)) continue;
                var map = gt.CharacterToGlyphMap;
                if (!map.TryGetValue('i', out var i) || !map.TryGetValue('W', out var w) || !map.TryGetValue('m', out var m)) continue;
                double wi = gt.AdvanceWidths[i], ww = gt.AdvanceWidths[w], wm = gt.AdvanceWidths[m];
                if (Math.Abs(wi - ww) < 0.001 && Math.Abs(wi - wm) < 0.001) result.Add(family.Source);
            }
            catch
            {
                // деякі шрифти не відкриваються — пропускаємо
            }
        }
        result.Sort(StringComparer.CurrentCultureIgnoreCase);
        return result;
    }
}
