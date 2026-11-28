using System.Text;
using Talt.Client.Localization;
using Talt.Client.Ui;
using Talt.Client.Ui.Widgets;
using Talt.Client.Ui.Windows;
using Talt.Core.Simulation;

namespace Talt.Client.Screens;

/// <summary>Company news in reverse chronological order and player-scoped category preferences.</summary>
internal static class NewsWindow
{
    public static UiWindow Create(NewsHistory news, IScreenHost host)
    {
        var window = new UiWindow("companyNews", TextRef.Of("news.title")) { SingleInstance = true };
        var content = new StackPanel(Orientation.Vertical) { Spacing = 6 };
        void Filter(string key, int bit)
        {
            content.Add(new Button(TextRef.Dynamic(() => host.Settings.NewsCategories, s =>
                s.Format("news.filter", ("category", s.Get(key)), ("state", s.Get((host.Settings.NewsCategories & bit) != 0 ? "newGame.on" : "newGame.off")))), () =>
            {
                host.Settings.NewsCategories ^= bit;
                host.ApplySettings();
            }));
        }

        Filter("news.models", 1);
        Filter("news.industries", 2);
        Filter("news.arrivals", 4);
        Filter("news.records", 8);
        content.Add(new Label(TextRef.Dynamic(() => (news.Published << 4) | (uint)host.Settings.NewsCategories,
            s => HistoryText(news, host.Settings.NewsCategories, s))) { Width = 400, Wrap = true });
        window.Content = new ScrollArea(content) { MaxHeight = 450 };
        return window;
    }

    internal static NewsEntry? NextNotice(NewsHistory news, int mask, ref long cursor)
    {
        if (cursor == news.Published)
        {
            return null;
        }

        var first = news.Published - news.Count;
        NewsEntry? selected = null;
        for (var i = Math.Max(cursor, first); i < news.Published; i++)
        {
            var entry = news.At((int)(i - first));
            if ((mask & entry.Category) != 0 && entry.Priority >= (selected?.Priority ?? 0))
            {
                selected = entry;
            }
        }

        cursor = news.Published;
        return selected;
    }

    private static string HistoryText(NewsHistory news, int mask, Strings strings)
    {
        var text = new StringBuilder();
        for (var i = news.Count - 1; i >= 0; i--)
        {
            var entry = news.At(i);
            if ((entry.Category & mask) == 0)
            {
                continue;
            }

            if (text.Length > 0)
            {
                text.AppendLine();
            }

            text.Append(Format(strings, entry));
        }

        return text.Length == 0 ? strings.Get("news.empty") : text.ToString();
    }

    internal static string Format(Strings s, NewsEntry entry)
    {
        var message = entry.Kind switch
        {
            NewsKind.VehicleReleased => s.Format("catalog.introduced", ("name", s.Get(entry.NameKey!))),
            NewsKind.IndustryOpened or NewsKind.IndustryClosed => s.Format(entry.Kind == NewsKind.IndustryOpened ? "news.opened" : "news.closed",
                ("name", s.Get(entry.NameKey!)), ("id", entry.Value)),
            NewsKind.FirstRoadArrival or NewsKind.FirstRailArrival => s.Format(entry.Kind == NewsKind.FirstRoadArrival ? "news.firstRoad" : "news.firstRail", ("id", entry.Value)),
            NewsKind.DeliveryRecord => s.Format("news.record", ("units", entry.Value)),
            _ => throw new ArgumentOutOfRangeException(nameof(entry)),
        };
        var date = DateOnly.FromDayNumber(entry.DayNumber).ToString("d", s.Culture);
        return s.Format("news.dated", ("date", date), ("event", message));
    }
}
