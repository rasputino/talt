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
        column.Add(new Label(TextRef.Of("flow.help")) { Wrap = true, Width = 780, Color = TextColor.Muted });
        column.Add(new MaterialFlowView(MaterialFlow.FromContent(content), content));
        window.Content = new ScrollArea(column) { MaxHeight = 760 };
        return window;
    }
}

/// <summary>
/// Draws the material flow diagram: one card per node, arrows in their own lane per gap (so they do
/// not merge into a single line), a cargo legend and the three column headings. The text and layout
/// are cached per language and per width, so a steady frame builds no strings and allocates nothing.
/// </summary>
internal sealed class MaterialFlowView : Widget
{
    private const float MaxWidth = 1200f;
    private const float DiagramMargin = 18f;
    private const float CardGap = 12f;
    private const float CardPadding = 8f;
    private const float StripeWidth = 5f;
    private const float LegendSwatch = 18f;

    private static readonly string[] HeaderKeys = ["flow.raw", "flow.factories", "flow.destinations"];

    private readonly MaterialFlow _flow;
    private readonly GameContent _content;
    private readonly UiColor[] _colors;
    private readonly int[] _factoryOrder;
    private readonly int[] _rawOrder;
    private readonly int[] _destinationOrder;
    private readonly float[] _destinationRatio;
    private readonly EdgeGap[] _edgeGap;
    private readonly int[] _edgeLane;
    private readonly float[] _targetFraction;
    private readonly int _leftLaneCount;
    private readonly int _rightLaneCount;
    private readonly string[] _legendCargoIds;
    private readonly Dictionary<(float Width, float Scale), DiagramLayout> _layouts = [];

    private int _language = -1;
    private string[] _titles = [];
    private SubtitleLine[][] _subtitles = [];
    private string[] _headers = [];
    private string[] _legendNames = [];
    private string _empty = string.Empty;

    public MaterialFlowView(MaterialFlow flow, GameContent content)
    {
        _flow = flow ?? throw new ArgumentNullException(nameof(flow));
        _content = content ?? throw new ArgumentNullException(nameof(content));

        _colors = new UiColor[_flow.Nodes.Count];
        for (var i = 0; i < _colors.Length; i++)
        {
            _colors[i] = Brighten(Rgb(_flow.Nodes[i].Color));
        }

        // Lay the cards out so the arrows cross as little as possible: raw materials follow the
        // average position of the factories they feed, and destinations follow their sources.
        var raw = NodeIndices(MaterialFlowNodeKind.RawMaterial);
        _factoryOrder = NodeIndices(MaterialFlowNodeKind.Factory);
        var destination = NodeIndices(MaterialFlowNodeKind.Destination);
        var factoryPosition = new Dictionary<int, int>(_factoryOrder.Length);
        for (var i = 0; i < _factoryOrder.Length; i++)
        {
            factoryPosition[_factoryOrder[i]] = i;
        }

        var rawScore = new Dictionary<int, float>(raw.Length);
        for (var i = 0; i < raw.Length; i++)
        {
            rawScore[raw[i]] = AverageConsumerPosition(raw[i], factoryPosition);
        }

        raw.Sort((a, b) =>
        {
            var order = rawScore[a].CompareTo(rawScore[b]);
            return order != 0 ? order : a.CompareTo(b);
        });
        _rawOrder = [.. raw];

        var rawPosition = new Dictionary<int, int>(_rawOrder.Length);
        for (var i = 0; i < _rawOrder.Length; i++)
        {
            rawPosition[_rawOrder[i]] = i;
        }

        var destinationScore = new Dictionary<int, float>(destination.Length);
        for (var i = 0; i < destination.Length; i++)
        {
            destinationScore[destination[i]] = AverageSourcePosition(destination[i], factoryPosition, rawPosition);
        }

        destination.Sort((a, b) =>
        {
            var order = destinationScore[a].CompareTo(destinationScore[b]);
            return order != 0 ? order : a.CompareTo(b);
        });
        _destinationOrder = [.. destination];

        // Spread the destinations over the height of the other columns, so the arrows that reach
        // them stay as horizontal as possible (the towns end up level with the factories that feed
        // them, and the power station level with the coal mine).
        _destinationRatio = new float[_flow.Nodes.Count];
        var minimum = float.MaxValue;
        var maximum = float.MinValue;
        for (var i = 0; i < _destinationOrder.Length; i++)
        {
            var score = destinationScore[_destinationOrder[i]];
            if (score != float.MaxValue)
            {
                minimum = MathF.Min(minimum, score);
                maximum = MathF.Max(maximum, score);
            }
        }

        for (var i = 0; i < _destinationOrder.Length; i++)
        {
            var score = destinationScore[_destinationOrder[i]];
            _destinationRatio[_destinationOrder[i]] = score == float.MaxValue || maximum <= minimum
                ? 0.5f
                : (score - minimum) / (maximum - minimum);
        }

        // One lane per arrow in each gap, so vertical runs never share an x.
        _edgeGap = new EdgeGap[_flow.Edges.Count];
        _edgeLane = new int[_flow.Edges.Count];
        for (var e = 0; e < _flow.Edges.Count; e++)
        {
            var from = _flow.Nodes[_flow.Edges[e].From];
            var to = _flow.Nodes[_flow.Edges[e].To];
            if (from.Kind == MaterialFlowNodeKind.RawMaterial && to.Kind == MaterialFlowNodeKind.Factory)
            {
                _edgeGap[e] = EdgeGap.Left;
                _edgeLane[e] = _leftLaneCount++;
            }
            else if (from.Kind == MaterialFlowNodeKind.Factory
                && (to.Kind == MaterialFlowNodeKind.Factory || to.Kind == MaterialFlowNodeKind.Destination))
            {
                _edgeGap[e] = EdgeGap.Right;
                _edgeLane[e] = _rightLaneCount++;
            }
            else
            {
                _edgeGap[e] = EdgeGap.Corridor;
            }
        }

        // Arrows entering the same card are spread along its edge in the order of their sources,
        // so a factory that takes two materials shows one arrow above the other instead of both
        // landing on the same point.
        _targetFraction = new float[_flow.Edges.Count];
        var incoming = new Dictionary<int, List<int>>();
        for (var e = 0; e < _flow.Edges.Count; e++)
        {
            var to = _flow.Edges[e].To;
            if (!incoming.TryGetValue(to, out var list))
            {
                incoming.Add(to, list = []);
            }

            list.Add(e);
        }

        foreach (var list in incoming.Values)
        {
            list.Sort((a, b) =>
            {
                var order = SourceRow(a, factoryPosition, rawPosition).CompareTo(SourceRow(b, factoryPosition, rawPosition));
                return order != 0 ? order : a.CompareTo(b);
            });
            var count = list.Count;
            for (var i = 0; i < count; i++)
            {
                _targetFraction[list[i]] = count == 1 ? 0.5f : 0.2f + (0.6f * i / (count - 1));
            }
        }

        var legend = new List<string>();
        for (var e = 0; e < _flow.Edges.Count; e++)
        {
            if (!legend.Contains(_flow.Edges[e].CargoId))
            {
                legend.Add(_flow.Edges[e].CargoId);
            }
        }

        for (var c = 0; c < _flow.Cycles.Count; c++)
        {
            if (!legend.Contains(_flow.Cycles[c]))
            {
                legend.Add(_flow.Cycles[c]);
            }
        }

        legend.Sort((a, b) => _content.CargoIndex(a).CompareTo(_content.CargoIndex(b)));
        _legendCargoIds = [.. legend];
    }

    /// <summary>Raw material ids in the order their cards are drawn (used by the ordering test).</summary>
    internal string[] RawDisplayOrder()
    {
        var result = new string[_rawOrder.Length];
        for (var i = 0; i < _rawOrder.Length; i++)
        {
            result[i] = _flow.Nodes[_rawOrder[i]].Id;
        }

        return result;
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
        var titleSize = ui.FontSize(TextSize.Title);
        var bodySize = ui.FontSize(TextSize.Body);
        var titleHeight = MathF.Ceiling(TextLayout.LineHeight(font, titleSize));
        var radius = theme.CornerRadius * scale;

        if (_flow.Nodes.Count == 0)
        {
            var width = TextLayout.Measure(font, _empty, bodySize);
            list.AddText(font, _empty,
                new Vector2(origin.X + MathF.Max(0, (layout.Width - width) / 2f), origin.Y + (60 * scale)),
                bodySize, theme.TextMuted);
            return;
        }

        // Column backgrounds first, then the arrows, then the cards and the legend.
        for (var c = 0; c < layout.Columns.Length; c++)
        {
            list.AddRect(Offset(layout.Columns[c], origin), theme.Input.WithAlpha(0.30f), radius);
        }

        for (var c = 0; c < HeaderKeys.Length; c++)
        {
            var header = Offset(layout.Headers[c], origin);
            var width = TextLayout.Measure(font, _headers[c], titleSize);
            list.AddText(font, _headers[c],
                new Vector2(header.X + MathF.Max(0, (header.Width - width) / 2f), header.Y),
                titleSize, theme.Accent);
            list.AddRect(new RectF(header.X, header.Bottom + (2 * scale), header.Width, MathF.Max(1, scale)),
                theme.Accent.WithAlpha(0.35f));
        }

        for (var e = 0; e < _flow.Edges.Count; e++)
        {
            DrawEdge(ui, list, layout, e, origin);
        }

        for (var i = 0; i < _flow.Nodes.Count; i++)
        {
            var card = Offset(layout.Cards[i], origin);
            list.AddPanel(card, theme.Input, theme.PanelBorder, MathF.Max(1, theme.BorderWidth * scale), radius);
            var stripe = new RectF(card.X + MathF.Max(1, scale), card.Y + MathF.Max(1, scale), StripeWidth * scale,
                MathF.Max(1, card.Height - 2 * MathF.Max(1, scale)));
            list.AddRect(stripe, _colors[i], 2 * scale);

            var textX = card.X + CardPadding * scale + (StripeWidth + 5) * scale;
            var textWidth = MathF.Max(1, card.Right - CardPadding * scale - textX);
            var y = card.Y + CardPadding * scale;
            list.AddTextClipped(font, _titles[i], new Vector2(textX, y), titleSize, theme.Text, textWidth);
            y += titleHeight;
            if (_subtitles[i].Length > 0)
            {
                y += 3 * scale;
                for (var line = 0; line < _subtitles[i].Length; line++)
                {
                    var subtitle = _subtitles[i][line];
                    var size = ui.FontSize(subtitle.Size);
                    var color = subtitle.Tone switch
                    {
                        SubtitleTone.Muted => theme.TextMuted,
                        SubtitleTone.Warning => theme.Warning,
                        _ => theme.Text,
                    };
                    var lineHeight = MathF.Ceiling(TextLayout.LineHeight(font, size));
                    var lineX = textX;
                    if (subtitle.Loop is { } loopColor)
                    {
                        var iconSize = 13 * scale;
                        DrawLoop(list, new Vector2(textX + (iconSize / 2f), y + (lineHeight / 2f)),
                            4.5f * scale, 1.7f * scale, loopColor);
                        lineX += iconSize + (4 * scale);
                    }

                    list.AddTextClipped(font, subtitle.Text, new Vector2(lineX, y), size, color,
                        MathF.Max(1, textWidth - (lineX - textX)));
                    y += lineHeight;
                    if (line + 1 < _subtitles[i].Length)
                    {
                        y += scale;
                    }
                }
            }
        }

        for (var i = 0; i < layout.Legend.Length; i++)
        {
            var entry = layout.Legend[i];
            var swatch = Offset(entry.Swatch, origin);
            list.AddRect(swatch, entry.Color, swatch.Height / 2f);
            list.AddText(font, _legendNames[entry.NameIndex], Offset(entry.Text, origin), bodySize, theme.TextMuted);
        }
    }

    private void DrawEdge(UiContext ui, UiDrawList list, DiagramLayout layout, int index, Vector2 origin)
    {
        var edge = _flow.Edges[index];
        var from = _flow.Nodes[edge.From];
        var to = _flow.Nodes[edge.To];

        // All geometry stays in the diagram's own coordinates and is moved with the window once,
        // after the path is planned. Mixing local and screen coordinates here made the lanes stay
        // behind when the window was dragged.
        var fromRect = layout.Cards[edge.From];
        var toRect = layout.Cards[edge.To];
        var source = new Vector2(fromRect.Right, fromRect.Y + (fromRect.Height / 2f));
        var targetY = toRect.Y + (toRect.Height * _targetFraction[index]);
        var scale = ui.Scale;
        var color = CargoColor(edge.CargoId).WithAlpha(0.95f);
        var outline = ui.Theme.Background.WithAlpha(0.92f);
        Span<Vector2> points = stackalloc Vector2[6];
        int count;

        switch (_edgeGap[index])
        {
            case EdgeGap.Left:
            {
                var start = layout.Headers[0].Right;
                var end = layout.Headers[1].X;
                var laneX = Lane(start, end, _edgeLane[index], _leftLaneCount);
                points[0] = source;
                points[1] = new Vector2(laneX, source.Y);
                points[2] = new Vector2(laneX, targetY);
                points[3] = new Vector2(toRect.X, targetY);
                count = 4;
                break;
            }

            case EdgeGap.Right:
            {
                var start = layout.Headers[1].Right;
                var end = layout.Headers[2].X;
                var laneX = Lane(start, end, _edgeLane[index], _rightLaneCount);
                var endX = to.Kind == MaterialFlowNodeKind.Factory ? toRect.Right : toRect.X;
                points[0] = source;
                points[1] = new Vector2(laneX, source.Y);
                points[2] = new Vector2(laneX, targetY);
                points[3] = new Vector2(endX, targetY);
                count = 4;
                break;
            }

            default:
            {
                // Raw cargo used directly by a destination: go around the outside of the diagram
                // (left margin, above or below every card, right margin) so it crosses no arrow.
                var outerLeft = layout.Headers[0].X * 0.5f;
                var outerRight = layout.Width - outerLeft;
                var middle = layout.Columns[0].Y + (layout.Columns[0].Height / 2f);
                var sideY = targetY < middle
                    ? layout.Columns[0].Y - (3 * scale)
                    : layout.CorridorY;
                var sourceY = fromRect.Y + (fromRect.Height / 2f);
                points[0] = new Vector2(fromRect.X, sourceY);
                points[1] = new Vector2(outerLeft, sourceY);
                points[2] = new Vector2(outerLeft, sideY);
                points[3] = new Vector2(outerRight, sideY);
                points[4] = new Vector2(outerRight, targetY);
                points[5] = new Vector2(toRect.Right, targetY);
                count = 6;
                break;
            }
        }

        for (var i = 0; i < count; i++)
        {
            points[i] += origin;
        }

        for (var i = 1; i < count; i++)
        {
            Stroke(list, points[i - 1], points[i], 6 * scale, outline);
        }

        for (var i = 1; i < count; i++)
        {
            Stroke(list, points[i - 1], points[i], 3.2f * scale, color);
        }

        Arrow(list, points[count - 2], points[count - 1], scale, color, outline);
    }

    private UiColor CargoColor(string cargoId)
    {
        var index = _content.CargoIndex(cargoId);
        return index < 0 ? UiColor.White : Brighten(Rgb(_content.Cargo(index).Color));
    }

    /// <summary>Lifts very dark cargo colours enough to be seen on the dark panel.</summary>
    private static UiColor Brighten(UiColor color)
    {
        const float MinimumLuma = 135f;
        var luma = (0.2126f * color.R) + (0.7152f * color.G) + (0.0722f * color.B);
        if (luma >= MinimumLuma)
        {
            return color;
        }

        var t = (MinimumLuma - luma) / (255f - luma);
        return UiColor.FromBytes(
            (byte)(color.R + ((255 - color.R) * t)),
            (byte)(color.G + ((255 - color.G) * t)),
            (byte)(color.B + ((255 - color.B) * t)),
            255);
    }

    private static UiColor Rgb(uint rgb) =>
        UiColor.FromBytes((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, 255);

    private static float Lane(float start, float end, int lane, int count) =>
        start + (((end - start) * (lane + 1)) / (count + 1));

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

    /// <summary>A small circular arrow: the closed cycle of passengers and mail inside towns.</summary>
    private static void DrawLoop(UiDrawList list, Vector2 center, float radius, float width, UiColor color)
    {
        const int Segments = 9;
        const float Start = -MathF.PI * 0.25f;
        const float Sweep = MathF.PI * 1.55f;
        var previous = center + (new Vector2(MathF.Cos(Start), MathF.Sin(Start)) * radius);
        for (var i = 1; i <= Segments; i++)
        {
            var angle = Start + (Sweep * i / Segments);
            var point = center + (new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * radius);
            Stroke(list, previous, point, width, color);
            previous = point;
        }

        var end = Start + Sweep;
        var tip = center + (new Vector2(MathF.Cos(end), MathF.Sin(end)) * radius);
        var direction = new Vector2(-MathF.Sin(end), MathF.Cos(end));
        var normal = new Vector2(-direction.Y, direction.X);
        var back = tip - (direction * radius * 0.9f);
        var side = normal * radius * 0.45f;
        list.AddPolygon(tip, back + side, back - side, back - side, color);
    }

    private static void Arrow(UiDrawList list, Vector2 from, Vector2 to, float scale, UiColor color, UiColor outline)
    {
        var direction = to - from;
        var length = direction.Length();
        if (length <= 0.01f)
        {
            return;
        }

        direction /= length;
        var normal = new Vector2(-direction.Y, direction.X);
        var back = to - (direction * 13 * scale);
        var side = normal * (7 * scale);
        list.AddPolygon(to, back + side, back - side, back - side, outline);
        back = to - (direction * 10 * scale);
        side = normal * (5 * scale);
        list.AddPolygon(to, back + side, back - side, back - side, color);
    }

    private int[] NodeIndices(MaterialFlowNodeKind kind)
    {
        var result = new List<int>();
        for (var i = 0; i < _flow.Nodes.Count; i++)
        {
            if (_flow.Nodes[i].Kind == kind)
            {
                result.Add(i);
            }
        }

        return [.. result];
    }

    private float AverageSourcePosition(int target, Dictionary<int, int> factoryPosition, Dictionary<int, int>? rawPosition = null)
    {
        float sum = 0;
        var count = 0;
        for (var e = 0; e < _flow.Edges.Count; e++)
        {
            var edge = _flow.Edges[e];
            if (edge.To != target)
            {
                continue;
            }

            var source = _flow.Nodes[edge.From];
            if (source.Kind == MaterialFlowNodeKind.Factory && factoryPosition.TryGetValue(edge.From, out var factory))
            {
                sum += factory;
                count++;
            }
            else if (rawPosition is not null && rawPosition.TryGetValue(edge.From, out var raw))
            {
                sum += raw;
                count++;
            }
        }

        return count == 0 ? float.MaxValue : sum / count;
    }

    /// <summary>
    /// The average row of the factories a raw material feeds. Raw materials are sources, so their
    /// edges leave them; using the incoming-edge helper here made every score infinite and left the
    /// column in data-file order instead of facing the refineries and food plants.
    /// </summary>
    private int SourceRow(int edgeIndex, Dictionary<int, int> factoryPosition, Dictionary<int, int> rawPosition)
    {
        var source = _flow.Nodes[_flow.Edges[edgeIndex].From];
        if (source.Kind == MaterialFlowNodeKind.Factory && factoryPosition.TryGetValue(_flow.Edges[edgeIndex].From, out var factory))
        {
            return factory;
        }

        return source.Kind == MaterialFlowNodeKind.RawMaterial && rawPosition.TryGetValue(_flow.Edges[edgeIndex].From, out var raw)
            ? raw
            : 0;
    }

    private float AverageConsumerPosition(int source, Dictionary<int, int> factoryPosition)
    {
        float sum = 0;
        var count = 0;
        for (var e = 0; e < _flow.Edges.Count; e++)
        {
            var edge = _flow.Edges[e];
            if (edge.From != source || _flow.Nodes[edge.To].Kind != MaterialFlowNodeKind.Factory)
            {
                continue;
            }

            if (factoryPosition.TryGetValue(edge.To, out var factory))
            {
                sum += factory;
                count++;
            }
        }

        return count == 0 ? float.MaxValue : sum / count;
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
        var top = titleHeight + (20 * scale);
        var usable = MathF.Max(1, width - (2 * margin));
        var rawWidth = usable * 0.21f;
        var factoryWidth = usable * 0.40f;
        var destinationWidth = usable * 0.23f;
        var columnGap = MathF.Max(24 * scale, (usable - rawWidth - factoryWidth - destinationWidth) / 2f);
        var rawX = margin;
        var factoryX = rawX + rawWidth + columnGap;
        var destinationX = factoryX + factoryWidth + columnGap;
        var cards = new RectF[_flow.Nodes.Count];

        float LineHeight(TextSize size) => size switch
        {
            TextSize.Small => smallHeight,
            TextSize.Title => titleHeight,
            _ => bodyHeight,
        };

        float CardHeight(int i)
        {
            var height = (padding * 2) + titleHeight;
            var lines = _subtitles[i];
            if (lines.Length > 0)
            {
                height += 3 * scale;
                for (var line = 0; line < lines.Length; line++)
                {
                    height += LineHeight(lines[line].Size);
                    if (line + 1 < lines.Length)
                    {
                        height += scale;
                    }
                }
            }

            return MathF.Max(height, 44 * scale);
        }

        float Place(int[] order, float x, float columnWidth)
        {
            var y = top;
            for (var i = 0; i < order.Length; i++)
            {
                var height = CardHeight(order[i]);
                cards[order[i]] = new RectF(x, y, columnWidth, height);
                y += height + gap;
            }

            return order.Length == 0 ? 0 : y - gap - top;
        }

        var rawHeight = Place(_rawOrder, rawX, rawWidth);
        var factoryHeight = Place(_factoryOrder, factoryX, factoryWidth);
        var contentHeight = MathF.Max(rawHeight, factoryHeight);
        for (var i = 0; i < _destinationOrder.Length; i++)
        {
            var index = _destinationOrder[i];
            var cardHeight = CardHeight(index);
            var cardY = top + (_destinationRatio[index] * MathF.Max(0, contentHeight - cardHeight));
            cards[index] = new RectF(destinationX, cardY, destinationWidth, cardHeight);
        }
        var columnTop = top - (6 * scale);
        var columns = new[]
        {
            new RectF(rawX - (4 * scale), columnTop, rawWidth + (8 * scale), contentHeight + (12 * scale)),
            new RectF(factoryX - (4 * scale), columnTop, factoryWidth + (8 * scale), contentHeight + (12 * scale)),
            new RectF(destinationX - (4 * scale), columnTop, destinationWidth + (8 * scale), contentHeight + (12 * scale)),
        };
        var corridorY = top + contentHeight + (18 * scale);
        var legend = new List<LegendEntry>();
        var legendY = corridorY + (16 * scale);
        var legendLineHeight = bodyHeight;
        var x = margin;
        var y = legendY;
        for (var i = 0; i < _legendCargoIds.Length; i++)
        {
            var name = _legendNames[i];
            var nameWidth = TextLayout.Measure(ui.Font, name, ui.FontSize(TextSize.Body));
            var itemWidth = (LegendSwatch * scale) + (6 * scale) + nameWidth;
            if (x > margin && x + itemWidth > width - margin)
            {
                x = margin;
                y += legendLineHeight + (8 * scale);
            }

            var swatch = new RectF(x, y + ((legendLineHeight - (4 * scale)) / 2f), LegendSwatch * scale, 4 * scale);
            legend.Add(new LegendEntry(swatch, new Vector2(x + (LegendSwatch + 6) * scale, y), i, CargoColor(_legendCargoIds[i])));
            x += itemWidth + (18 * scale);
        }

        var height = legend.Count > 0
            ? y + legendLineHeight + (16 * scale)
            : corridorY + (18 * scale);
        height = MathF.Max(height, 170 * scale);
        var headers = new[]
        {
            new RectF(rawX, 0, rawWidth, titleHeight),
            new RectF(factoryX, 0, factoryWidth, titleHeight),
            new RectF(destinationX, 0, destinationWidth, titleHeight),
        };
        return new DiagramLayout(width, height, cards, headers, columns, corridorY, [.. legend]);
    }

    private void EnsureTexts(UiContext ui)
    {
        if (_language == ui.LanguageVersion)
        {
            return;
        }

        _language = ui.LanguageVersion;
        _layouts.Clear(); // Line counts and widths are language-dependent.
        var strings = ui.Strings;
        _headers = [strings.Get(HeaderKeys[0]), strings.Get(HeaderKeys[1]), strings.Get(HeaderKeys[2])];
        _empty = strings.Get("flow.empty");
        _titles = new string[_flow.Nodes.Count];
        _subtitles = new SubtitleLine[_flow.Nodes.Count][];
        for (var i = 0; i < _flow.Nodes.Count; i++)
        {
            var node = _flow.Nodes[i];
            _titles[i] = strings.Get(node.NameKey);
            switch (node.Kind)
            {
                case MaterialFlowNodeKind.RawMaterial:
                    _subtitles[i] = [new SubtitleLine(strings.Format("flow.rawFrom", ("industries", Names(strings, node.Producers))), TextSize.Small, SubtitleTone.Muted)];
                    break;
                case MaterialFlowNodeKind.Factory:
                {
                    var lines = new List<SubtitleLine>();
                    foreach (var recipe in node.Recipes)
                    {
                        lines.Add(new SubtitleLine(
                            strings.Format("flow.recipe",
                                ("inputAmount", recipe.InputAmount), ("input", NameOf(strings, recipe.InputCargoId)),
                                ("outputAmount", recipe.OutputAmount), ("output", NameOf(strings, recipe.OutputCargoId))),
                            TextSize.Body, SubtitleTone.Normal));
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
                        lines.Add(new SubtitleLine(
                            strings.Format("flow.directInput", ("cargos", Names(strings, direct))),
                            TextSize.Body, SubtitleTone.Normal));
                    }

                    if (node.OutputsWithoutDestination.Count > 0)
                    {
                        lines.Add(new SubtitleLine(
                            strings.Format("flow.noDestination", ("cargos", Names(strings, node.OutputsWithoutDestination))),
                            TextSize.Small, SubtitleTone.Warning));
                    }

                    if (lines.Count == 0)
                    {
                        lines.Add(new SubtitleLine(string.Empty, TextSize.Small, SubtitleTone.Muted));
                    }

                    _subtitles[i] = [.. lines];
                    break;
                }

                default:
                {
                    var lines = new List<SubtitleLine>();
                    if (node.Inputs.Count > 0)
                    {
                        lines.Add(new SubtitleLine(
                            strings.Format("flow.accepts", ("cargos", Names(strings, node.Inputs))),
                            TextSize.Body, SubtitleTone.Normal));
                    }

                    if (node.Id == MaterialFlow.TownsId && _flow.Cycles.Count > 0)
                    {
                        lines.Add(new SubtitleLine(strings.Get("flow.townCycles"), TextSize.Small, SubtitleTone.Muted));
                        for (var cycle = 0; cycle < _flow.Cycles.Count; cycle++)
                        {
                            var cargoId = _flow.Cycles[cycle];
                            lines.Add(new SubtitleLine(
                                NameOf(strings, cargoId), TextSize.Body, SubtitleTone.Normal, CargoColor(cargoId)));
                        }
                    }

                    _subtitles[i] = [.. lines];
                    break;
                }
            }
        }

        _legendNames = new string[_legendCargoIds.Length];
        for (var i = 0; i < _legendCargoIds.Length; i++)
        {
            _legendNames[i] = NameOf(strings, _legendCargoIds[i]);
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

    private static Vector2 Offset(Vector2 point, Vector2 origin) => point + origin;

    private enum EdgeGap : byte
    {
        Left,
        Right,
        Corridor,
    }

    private enum SubtitleTone : byte
    {
        Normal,
        Muted,
        Warning,
    }

    private readonly record struct SubtitleLine(string Text, TextSize Size, SubtitleTone Tone, UiColor? Loop = null);

    private readonly record struct LegendEntry(RectF Swatch, Vector2 Text, int NameIndex, UiColor Color);

    private sealed class DiagramLayout(
        float width,
        float height,
        RectF[] cards,
        RectF[] headers,
        RectF[] columns,
        float corridorY,
        LegendEntry[] legend)
    {
        public float Width { get; } = width;

        public float Height { get; } = height;

        public RectF[] Cards { get; } = cards;

        public RectF[] Headers { get; } = headers;

        public RectF[] Columns { get; } = columns;

        public float CorridorY { get; } = corridorY;

        public LegendEntry[] Legend { get; } = legend;
    }
}
