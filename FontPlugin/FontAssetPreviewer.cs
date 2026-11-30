using AssetsTools.NET.Extra;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using System.Reflection;
using UABEANext4.AssetWorkspace;
using UABEANext4.Plugins;

namespace FontPlugin;

public class FontAssetPreviewer : IUavPluginPreviewer
{
    private static readonly Dictionary<string, GlyphTypeface> _fontCache = new();

    private const int GLYPHS_PER_PAGE = 256; // 16x16 grid
    private const int COLUMNS = 16;
    private const int ROWS = 16;

    public string Name => "Preview Font";
    public string Description => "Preview Font - Browse glyphs by Unicode pages";

    public UavPluginPreviewerType SupportsPreview(Workspace workspace, AssetInst selection)
    {
        return selection.Type == AssetClassID.Font
            ? UavPluginPreviewerType.Font
            : UavPluginPreviewerType.None;
    }

    private GlyphTypeface? LoadTypefaceDirectly(byte[] data)
    {
        try
        {
            using var ms = new MemoryStream(data);

            var platformImpl = (IFontManagerImpl)FontManager.Current.GetType()
                .GetProperty("PlatformImpl", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
                ?.GetValue(FontManager.Current)!;

            var method = platformImpl.GetType().GetMethod(
                "TryCreateGlyphTypeface",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                binder: null,
                types: [
                    typeof(Stream),
                    typeof(FontSimulations),
                    typeof(IPlatformTypeface).MakeByRefType()],
                modifiers: null);

            if (method is null)
            {
                return null;
            }

            object?[] args = [ms, FontSimulations.None, null];
            var success = (bool)method.Invoke(platformImpl, args)!;

            if (!success || args[2] is not IPlatformTypeface platformTypeface)
            {
                return null;
            }

            return new GlyphTypeface(platformTypeface, FontSimulations.None);
        }
        catch (Exception)
        {
            return null;
        }
    }

    public PreviewResult Execute(
        Workspace workspace,
        IUavPluginFunctions funcs,
        AssetInst selection)
    {
        try
        {
            var fontBaseField = FontHelper.GetByteArrayFont(workspace, selection);
            byte[] byteData = fontBaseField["m_FontData.Array"].AsByteArray;

            if (byteData is null || byteData.Length == 0)
            {
                return new PreviewResult.Error(
                    "Failed to load m_FontData. Data is empty");
            }

            var glyphTypeface = LoadTypefaceDirectly(byteData);
            string cacheKey = $"{selection.PathId}_{selection.TypeId}";
            _fontCache[cacheKey] = glyphTypeface;

            const int maxCodepoint = 0x1FFFF;
            const double displaySize = 18;

            var activePages =
                new List<(int PageIndex, List<(int Codepoint, ushort GlyphIndex)> Glyphs)>();

            for (int page = 0; page <= maxCodepoint / GLYPHS_PER_PAGE; page++)
            {
                var pageGlyphs = new List<(int Codepoint, ushort GlyphIndex)>();
                uint startCodepoint = (uint)(page * GLYPHS_PER_PAGE);
                uint endCodepoint = Math.Min(
                    startCodepoint + GLYPHS_PER_PAGE,
                    (uint)maxCodepoint + 1);

                for (uint codepoint = startCodepoint;
                     codepoint < endCodepoint;
                     codepoint++)
                {
                    if (glyphTypeface.CharacterToGlyphMap.TryGetGlyph((int)codepoint, out ushort glyphIndex) &&
                        glyphIndex != 0)
                    {
                        pageGlyphs.Add(((int)codepoint, glyphIndex));
                    }
                }

                if (pageGlyphs.Count > 0)
                {
                    activePages.Add((page, pageGlyphs));
                }
            }

            if (activePages.Count == 0)
            {
                return new PreviewResult.Error(
                    "The font does not contain any compatible Unicode characters in the scanned range.");
            }

            var atlases = new List<GlyphInfo>(activePages.Count);

            foreach (var page in activePages)
            {
                atlases.Add(RenderFontPage(
                    glyphTypeface,
                    displaySize,
                    page.PageIndex,
                    page.Glyphs));
            }

            return new PreviewResult.Font(atlases);
        }
        catch (Exception ex)
        {
            return new PreviewResult.Error($"Font preview error: {ex.Message}");
        }
    }

    public GlyphInfo RenderFontPage(
        GlyphTypeface typeface,
        double glyphSize,
        int pageIndex,
        List<(int codepoint, ushort glyphIndex)> pageGlyphs)
    {
        int startCodepoint = pageIndex * GLYPHS_PER_PAGE;
        int endCodepoint = startCodepoint + GLYPHS_PER_PAGE - 1;

        double cellSize = Math.Ceiling(glyphSize * 1.8);
        double padding = 20;

        int width = (int)(COLUMNS * cellSize + padding * 2);
        int height = (int)(ROWS * cellSize + padding * 2);

        var bitmap = new RenderTargetBitmap(
            new PixelSize(width, height),
            new Vector(96, 96));

        var glyphMap = pageGlyphs.ToDictionary(
            glyph => glyph.codepoint,
            glyph => glyph.glyphIndex);

        using (var context = bitmap.CreateDrawingContext())
        {
            context.DrawRectangle(
                new SolidColorBrush(Color.Parse("#1e1e1e")),
                null,
                new Rect(0, 0, width, height));

            var gridPen = new Pen(
                new SolidColorBrush(Color.Parse("#2d2d2d")),
                1);

            for (int row = 0; row < ROWS; row++)
            {
                for (int column = 0; column < COLUMNS; column++)
                {
                    int cellIndex = row * COLUMNS + column;
                    int codepoint = startCodepoint + cellIndex;

                    double x = padding + column * cellSize;
                    double y = padding + row * cellSize;

                    context.DrawRectangle(
                        null,
                        gridPen,
                        new Rect(x, y, cellSize, cellSize));

                    if (!glyphMap.TryGetValue(codepoint, out ushort glyphIndex))
                    {
                        continue;
                    }

                    double glyphX = x + (cellSize - glyphSize) / 2;
                    double glyphY = y + (cellSize - glyphSize) / 2;

                    try
                    {
                        using var glyphRun = new GlyphRun(
                            typeface,
                            glyphSize,
                            ReadOnlyMemory<char>.Empty,
                            new[] { glyphIndex });

                        using var transform = context.PushTransform(
                            Matrix.CreateTranslation(glyphX, glyphY));

                        context.DrawGlyphRun(Brushes.White, glyphRun);
                    }
                    catch
                    {
                        // Ignore rendering errors for individual glyphs.
                    }
                }
            }
        }

        return new GlyphInfo(startCodepoint, endCodepoint, bitmap);
    }

    public void Cleanup()
    {
        _fontCache.Clear();
    }
}