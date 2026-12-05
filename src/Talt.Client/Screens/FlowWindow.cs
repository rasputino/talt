using System.Numerics;
using System.Text;
using Talt.Client.Localization;
using Talt.Client.Ui;
using Talt.Client.Ui.Font;
using Talt.Client.Ui.Widgets;
using Talt.Client.Ui.Windows;
using Talt.Core.Content;
using Talt.Core.Industries;

namespace Talt.Client.Screens;

/// <summary>
/// The production flow window: raw materials on the left, the factories that process them in the
/// middle and the final destinations (towns and consuming industries) on the right. The diagram is
/// derived from <c>cargo.json</c> and <c>industries.json</c>, so it follows the data files.
/// </summary>
internal static class FlowWindow
{
    public const string Kind = "flow";

    public static UiWindow Create(GameContent content)
    {
        ArgumentNullException.ThrowIfNull(content);
        var window = new UiWindow(Kind, TextRef.Of("flow.title")) { Key = Kind, SingleInstance = true, Pinnable = true };
        var column = new StackPanel(Orientation.Vertical) { Spacing = 6 };
        column.Add(new Label(TextRef.Of("flow.help")) { Wrap = true, Width = 800, Color = TextColor.Muted });
        column.Add(new MaterialFlowView(MaterialFlow.FromContent(content), content));
        window.Content = new ScrollArea(column) { MaxHeight = 680 };
        return window;
    }
}

/// <summary>
/// Draws the material flow diagram: one card per node, arrows coloured by the cargo they carry and
/// the three column headings. The text and layout are cached per language and per width, so a steady
/// frame builds no strings and allocates nothing (the interface's no-allocation rule).
/// </summary>
internal sealed class MaterialFlowView : Widget
{
    private const float MaxWidth = 980f;
    private const float DiagramMargin = 14f;
    private const float CardGap = 10f;
    private const float CardPadding = 7f;
    private const float StripeWidth = 4f;

    private static readonly string[] HeaderKeys = ["flow.raw", "flow.factories", "flow.destinations"];

    private readonly MaterialFlow _flow;
    private readonly GameContent _content;
    private readonly UiColor[] _colors;
    private readonly Dictionary<(float Width, float Scale), DiagramLayout> _layouts = [];

    private int _language = -1;
    private string[] _titles = [];
    private string[][] _subtitles = [];
    private string[] _headers = [];
    private string _empty = string.Empty;

    public MaterialFlowView(MaterialFlow flow, GameContent content)
    {
        _flow = flow ?? throw new ArgumentNullException(nameof(flow));
        _content = content ?? throw new ArgumentNullException(nameof(content));
        _colors = new UiColor[_flow.Nodes.Count];
        for (var i = 0; i < _colors.Length; i++)
        {
            var rgb = _flow.Nodes[i].Color;
            _colors[i] = UiColor.FromBytes((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, 255);
        }
    }

    protected override Vector2 MeasureCore(UiContext ui, Vector2 available)
    {
        var width = MathF.Min(available.X, MaxWidth * ui.Scale);
        var layout = Layout(ui, width);
        return new Vector2(layout.Width, layout.Height);
    }

    protected override void DrawSelf(UiContext ui, UiDrawList list)
    {
        var layout = Layout(ui, Bounds.Width);
        var origin = new Vector2(Bounds.X, Bounds.Y);
        var scale = ui.Scale;
        var theme = ui.Theme;
        var font = ui.Font;
        var bodySize = ui.FontSize(TextSize.Body);
        var smallSize = ui.FontSize(TextSize.Small);
        var titleSize = ui.FontSize(TextSize.Title);
        var bodyHeight = MathF.Ceiling(TextLayout.LineHeight(font, bodySize));
        var smallHeight = MathF.Ceiling(TextLayout.LineHeight(font, smallSize));
        var padding = CardPadding * scale;
        var radius = theme.CornerRadius * scale;

        for (var c = 0; c < HeaderKeys.Length; c++)
        {
            var header = Offset(layout.Headers[c], origin);
            var width = TextLayout.Measure(font, _headers[c], titleSize);
            list.AddText(font, _headers[c],
                new Vector2(header.X + MathF.Max(0, (header.Width - width) / 2f), header.Y),
                titleSize, theme.Accent);
        }

        if (_flow.Nodes.Count == 0)
        {
            var width = TextLayout.Measure(font, _empty, bodySize);
            list.AddText(font, _empty,
                new Vector2(origin.X + MathF.Max(0, (layout.Width - width) / 2f), origin.Y + (80 * scale)),
                bodySize, theme.TextMuted);
            return;
        }

        // Arrows under the cards, so a card always covers the part of a line that reaches it.
        for (var e = 0; e < _flow.Edges.Count; e++)
        {
            DrawEdge(ui, list, layout, _flow.Edges[e], origin);
        }

        for (var i = 0; i < _flow.Nodes.Count; i++)
        {
            var card = Offset(layout.Cards[i], origin);
            list.AddPanel(card, theme.Panel, theme.PanelBorder, MathF.Max(1, theme.BorderWidth * scale), radius);
            var stripe = new RectF(card.X + 1, card.Y + MathF.Max(1, scale), StripeWidth * scale,
                MathF.Max(1, card.Height - 2 * MathF.Max(1, scale)));
            list.AddRect(stripe, _colors[i], 2 * scale);

            var textX = card.X + padding + (StripeWidth + 3) * scale;
            var textWidth = MathF.Max(1, card.Width - (padding * 2) - (StripeWidth + 3) * scale);
            var y = card.Y + padding;
            list.AddTextClipped(font, _titles[i], new Vector2(textX, y), bodySize, theme.Text, textWidth);
            y += bodyHeight;
            if (_subtitles[i].Length > 0)
            {
                y += 2 * scale;
                foreach (var line in _subtitles[i])
                {
                    list.AddTextClipped(font, line, new Vector2(textX, y), smallSize, theme.TextMuted, textWidth);
                    y += smallHeight;
                }
            }
        }
    }

    private void DrawEdge(UiContext ui, UiDrawList list, DiagramLayout layout, MaterialFlowEdge edge, Vector2 origin)
    {
        var from = _flow.Nodes[edge.From];
        var to = _flow.Nodes[edge.To];
        var fromRect = Offset(layout.Cards[edge.From], origin);
        var toRect = Offset(layout.Cards[edge.To], origin);
        var source = new Vector2(fromRect.Right, fromRect.Y + (fromRect.Height / 2f));
        var target = new Vector2(toRect.X, toRect.Y + (toRect.Height / 2f));
        var scale = ui.Scale;
        var color = CargoColor(edge.CargoId).WithAlpha(0.92f);
        Span<Vector2> points = stackalloc Vector2[6];
        int count;

        if (from.Kind == MaterialFlowNodeKind.Factory && to.Kind == MaterialFlowNodeKind.Factory)
        {
            // A factory feeding another factory: loop through the gap on the right of the column.
            var railX = (layout.Headers[1].Right + layout.Headers[2].X) / 2f;
            points[0] = source;
            points[1] = new Vector2(railX, source.Y);
            points[2] = new Vector2(railX, target.Y);
            points[3] = new Vector2(toRect.Right, target.Y);
            count = 4;
        }
        else if (from.Kind == MaterialFlowNodeKind.RawMaterial && to.Kind == MaterialFlowNodeKind.Destination)
        {
            // Raw cargo used directly by a final destination: pass under the factory column.
            var startX = fromRect.Right + (7 * scale);
            var endX = toRect.X - (7 * scale);
            points[0] = source;
            points[1] = new Vector2(startX, source.Y);
            points[2] = new Vector2(startX, layout.CorridorY);
            points[3] = new Vector2(endX, layout.CorridorY);
            points[4] = new Vector2(endX, target.Y);
            points[5] = target;
            count = 6;
        }
        else
        {
            var middleX = (fromRect.Right + toRect.X) / 2f;
            points[0] = source;
            points[1] = new Vector2(middleX, source.Y);
            points[2] = new Vector2(middleX, target.Y);
            points[3] = target;
            count = 4;
        }

        var outline = ui.Theme.Background.WithAlpha(0.85f);
        for (var i = 1; i < count; i++)
        {
            Stroke(list, points[i - 1], points[i], 3.4f * scale, outline);
        }

        for (var i = 1; i < count; i++)
        {
            Stroke(list, points[i - 1], points[i], 1.8f * scale, color);
        }

        Arrow(list, points[count - 2], points[count - 1], scale, color);
    }

    private UiColor CargoColor(string cargoId)
    {
        var index = _content.CargoIndex(cargoId);
        if (index < 0)
        {
            return UiColor.White;
        }

        var rgb = _content.Cargo(index).Color;
        return UiColor.FromBytes((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, 255);
    }

    private static void Stroke(UiDrawList list, Vector2 a, Vector2 b, float width, UiColor color)
    {
        var direction = b - a;
        var length = direction.Length();
        if (length <= 0.01f)
        {
            return;
        }

        var normal = new Vector2(-direction.Y, direction.X) * (width * 0.5f / length);
        list.AddPolygon(a + normal, b + normal, b - normal, a - normal, color);
    }

    private static void Arrow(UiDrawList list, Vector2 from, Vector2 to, float scale, UiColor color)
    {
        var direction = to - from;
        var length = direction.Length();
        if (length <= 0.01f)
        {
            return;
        }

        direction /= length;
        var normal = new Vector2(-direction.Y, direction.X);
        var back = to - (direction * 8 * scale);
        var side = normal * (4.2f * scale);
        list.AddPolygon(to, back + side, back - side, back - side, color);
    }

    private DiagramLayout Layout(UiContext ui, float width)
    {
        EnsureTexts(ui);
        var key = (width, ui.Scale);
        if (!_layouts.TryGetValue(key, out var layout))
        {
            _layouts.Add(key, layout = Build(ui, width));
        }

        return layout;
    }

    private DiagramLayout Build(UiContext ui, float width)
    {
        var scale = ui.Scale;
        var smallHeight = MathF.Ceiling(TextLayout.LineHeight(ui.Font, ui.FontSize(TextSize.Small)));
        var bodyHeight = MathF.Ceiling(TextLayout.LineHeight(ui.Font, ui.FontSize(TextSize.Body)));
        var titleHeight = MathF.Ceiling(TextLayout.LineHeight(ui.Font, ui.FontSize(TextSize.Title)));
        var margin = DiagramMargin * scale;
        var padding = CardPadding * scale;
        var gap = CardGap * scale;
        var top = titleHeight + (14 * scale);
        var usable = MathF.Max(1, width - (2 * margin));
        var rawWidth = usable * 0.24f;
        var factoryWidth = usable * 0.42f;
        var destinationWidth = usable * 0.24f;
        var columnGap = MathF.Max(8 * scale, (usable - rawWidth - factoryWidth - destinationWidth) / 2f);
        var rawX = margin;
        var factoryX = rawX + rawWidth + columnGap;
        var destinationX = factoryX + factoryWidth + columnGap;
        var cards = new RectF[_flow.Nodes.Count];

        float Place(MaterialFlowNodeKind kind, float x, float columnWidth)
        {
            var y = top;
            var any = false;
            for (var i = 0; i < _flow.Nodes.Count; i++)
            {
                if (_flow.Nodes[i].Kind != kind)
                {
                    continue;
                }

                var lines = _subtitles[i].Length;
                var height = padding * 2 + bodyHeight;
                if (kind != MaterialFlowNodeKind.RawMaterial || lines > 0)
                {
                    height += (lines > 0 ? lines * smallHeight : smallHeight) + (2 * scale);
                }

                height = MathF.Max(height, 34 * scale);
                cards[i] = new RectF(x, y, columnWidth, height);
                y += height + gap;
                any = true;
            }

            return any ? y - gap - top : 0;
        }

        var rawHeight = Place(MaterialFlowNodeKind.RawMaterial, rawX, rawWidth);
        var factoryHeight = Place(MaterialFlowNodeKind.Factory, factoryX, factoryWidth);
        var destinationHeight = Place(MaterialFlowNodeKind.Destination, destinationX, destinationWidth);
        var contentHeight = MathF.Max(rawHeight, MathF.Max(factoryHeight, destinationHeight));
        var corridorY = top + contentHeight + (14 * scale);
        var height = MathF.Max(corridorY + (12 * scale), 170 * scale);
        var headers = new[]
        {
            new RectF(rawX, 0, rawWidth, titleHeight),
            new RectF(factoryX, 0, factoryWidth, titleHeight),
            new RectF(destinationX, 0, destinationWidth, titleHeight),
        };
        return new DiagramLayout(width, height, cards, headers, corridorY);
    }

    private void EnsureTexts(UiContext ui)
    {
        if (_language == ui.LanguageVersion)
        {
            return;
        }

        _language = ui.LanguageVersion;
        _layouts.Clear(); // Line counts are language-dependent; rebuild the cards for the new texts.
        var strings = ui.Strings;
        _headers = [strings.Get(HeaderKeys[0]), strings.Get(HeaderKeys[1]), strings.Get(HeaderKeys[2])];
        _empty = strings.Get("flow.empty");
        _titles = new string[_flow.Nodes.Count];
        _subtitles = new string[_flow.Nodes.Count][];
        for (var i = 0; i < _flow.Nodes.Count; i++)
        {
            var node = _flow.Nodes[i];
            _titles[i] = strings.Get(node.NameKey);
            switch (node.Kind)
            {
                case MaterialFlowNodeKind.RawMaterial:
                    _subtitles[i] = [strings.Format("flow.rawFrom", ("industries", Names(strings, node.Producers)))];
                    break;
                case MaterialFlowNodeKind.Factory:
                {
                    var lines = new List<string>();
                    foreach (var recipe in node.Recipes)
                    {
                        lines.Add(strings.Format("flow.recipe",
                            ("inputAmount", recipe.InputAmount), ("input", NameOf(strings, recipe.InputCargoId)),
                            ("outputAmount", recipe.OutputAmount), ("output", NameOf(strings, recipe.OutputCargoId))));
                    }

                    var direct = new List<string>();
                    foreach (var input in node.Inputs)
                    {
                        var inRecipe = false;
                        foreach (var recipe in node.Recipes)
                        {
                            if (string.Equals(recipe.InputCargoId, input, StringComparison.Ordinal))
                            {
                                inRecipe = true;
                                break;
                            }
                        }

                        if (!inRecipe)
                        {
                            direct.Add(input);
                        }
                    }

                    if (direct.Count > 0)
                    {
                        lines.Add(strings.Format("flow.directInput", ("cargos", Names(strings, direct))));
                    }

                    if (node.OutputsWithoutDestination.Count > 0)
                    {
                        lines.Add(strings.Format("flow.noDestination", ("cargos", Names(strings, node.OutputsWithoutDestination))));
                    }

                    if (lines.Count == 0)
                    {
                        lines.Add(string.Empty);
                    }

                    _subtitles[i] = [.. lines];
                    break;
                }

                default:
                    _subtitles[i] = node.Inputs.Count > 0
                        ? [strings.Format("flow.accepts", ("cargos", Names(strings, node.Inputs)))]
                        : [];
                    break;
            }
        }
    }

    /// <summary>Localized name of a cargo or an industry kind id, whichever the id names.</summary>
    private string NameOf(Strings strings, string id)
    {
        var cargo = _content.CargoIndex(id);
        if (cargo >= 0)
        {
            return strings.Get(_content.Cargo(cargo).NameKey);
        }

        var kind = _content.IndustryKindIndex(id);
        return kind < 0 ? id : strings.Get(_content.IndustryKind(kind).NameKey);
    }

    private string Names(Strings strings, IReadOnlyList<string> ids)
    {
        var builder = new StringBuilder();
        foreach (var id in ids)
        {
            if (builder.Length > 0)
            {
                builder.Append(" · ");
            }

            builder.Append(NameOf(strings, id));
        }

        return builder.ToString();
    }

    private static RectF Offset(RectF rect, Vector2 origin) =>
        new(rect.X + origin.X, rect.Y + origin.Y, rect.Width, rect.Height);

    private sealed class DiagramLayout(
        float width,
        float height,
        RectF[] cards,
        RectF[] headers,
        float corridorY)
    {
        public float Width { get; } = width;

        public float Height { get; } = height;

        public RectF[] Cards { get; } = cards;

        public RectF[] Headers { get; } = headers;

        public float CorridorY { get; } = corridorY;
    }
}
