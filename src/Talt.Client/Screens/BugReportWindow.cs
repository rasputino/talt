using Talt.Client.Localization;
using Talt.Client.Ui;
using Talt.Client.Ui.Widgets;
using Talt.Client.Ui.Windows;

namespace Talt.Client.Screens;

/// <summary>What the bug report window needs from the client (implemented by <see cref="GameWindow"/>).</summary>
internal interface IBugReportHost
{
    UiContext Ui { get; }

    /// <summary>Technical details of this computer and game (version, system, GPU, map); no personal data.</summary>
    string BugReportDetails { get; }

    /// <summary>Copies text to the system clipboard; false when the clipboard is unavailable.</summary>
    bool CopyToClipboard(string text);

    /// <summary>Opens an address in the player's default browser; false when it could not be opened.</summary>
    bool OpenInBrowser(string url);
}

/// <summary>
/// The text of a bug report and its GitHub address. The client sends nothing itself: the report is
/// built locally, the player reviews it in the window, and the browser opens a new GitHub issue with
/// it filled in (title, body and the bug label). No token or network code lives in the game.
/// </summary>
internal static class BugReportText
{
    public const string RepositoryUrl = "https://github.com/rasputino/talt";

    /// <summary>Longest summary the one-line field accepts; it becomes the issue title.</summary>
    public const int MaxSummaryLength = 140;

    /// <summary>GitHub ignores very long query strings, so the address carries at most this much of the body.</summary>
    private const int MaxUrlBodyLength = 6000;

    /// <summary>Issue title: <c>[Bug] what the player wrote</c>, or a generic one when the field is empty.</summary>
    public static string Title(Strings strings, string? summary)
    {
        ArgumentNullException.ThrowIfNull(strings);
        var text = (summary ?? string.Empty).Trim();
        return text.Length == 0
            ? strings.Get("bugReport.issue.titleEmpty")
            : strings.Format("bugReport.issue.title", ("summary", text));
    }

    /// <summary>Issue body in the player's language: what happened, then the technical details in a code block.</summary>
    public static string Body(Strings strings, string? summary, string details)
    {
        ArgumentNullException.ThrowIfNull(strings);
        ArgumentNullException.ThrowIfNull(details);
        var text = (summary ?? string.Empty).Trim();
        return strings.Format(
            "bugReport.issue.body",
            ("whatHappened", strings.Get("bugReport.issue.whatHappened")),
            ("description", text.Length == 0 ? strings.Get("bugReport.issue.noSummary") : text),
            ("details", strings.Get("bugReport.issue.details")),
            ("technical", details));
    }

    /// <summary>What the Copy button puts in the clipboard: the title, a blank line and the body.</summary>
    public static string ClipboardText(Strings strings, string? summary, string details) =>
        Title(strings, summary) + Environment.NewLine + Environment.NewLine + Body(strings, summary, details);

    /// <summary>
    /// A GitHub "new issue" address with the title, body and bug label prefilled. GitHub still requires
    /// the player to sign in and press Submit, so the game never needs a token.
    /// </summary>
    public static string IssueUrl(Strings strings, string? summary, string details)
    {
        ArgumentNullException.ThrowIfNull(strings);
        var body = Body(strings, summary, details);
        if (body.Length > MaxUrlBodyLength)
        {
            body = body[..MaxUrlBodyLength] + "\n\n" + strings.Get("bugReport.issue.truncated");
        }

        return $"{RepositoryUrl}/issues/new?labels=bug&title={Uri.EscapeDataString(Title(strings, summary))}&body={Uri.EscapeDataString(body)}";
    }
}

/// <summary>
/// The bug report window of the main and pause menus. It shows the exact Markdown that the GitHub
/// issue receives, so the player can see the technical details before submitting anything, and offers
/// a clipboard fallback for when no browser can be opened.
/// </summary>
/// <remarks>
/// The technical details (which include the live game date, tick and window size) are read once when
/// the window opens. The preview, the Copy button and the GitHub address are all built from that one
/// snapshot, so what the player sends is exactly what they reviewed.
/// </remarks>
internal static class BugReportWindow
{
    public const string Kind = "bugReport";

    public static UiWindow Create(IBugReportHost host)
    {
        ArgumentNullException.ThrowIfNull(host);
        var ui = host.Ui;
        var window = new UiWindow(Kind, TextRef.Of("bugReport.title")) { SingleInstance = true };
        var column = new StackPanel(Orientation.Vertical) { Spacing = 8, Width = 560 };

        column.Add(new Label(TextRef.Of("bugReport.intro")) { Wrap = true });

        column.Add(new Label(TextRef.Of("bugReport.whatHappened")) { Margin = new Thickness(0, 6, 0, 0) });
        var summary = column.Add(new TextInput(string.Empty, BugReportText.MaxSummaryLength) { Fill = true });

        column.Add(new Label(TextRef.Of("bugReport.preview"), TextSize.Title) { Color = TextColor.Accent, Margin = new Thickness(0, 6, 0, 0) });
        var details = host.BugReportDetails;
        var version = 0;
        var report = TextRef.Dynamic(
            () => version,
            s => BugReportText.ClipboardText(s, summary.Text, details));
        var preview = column.Add(new ScrollArea(new Label(report, TextSize.Small) { Wrap = true, Color = TextColor.Muted })
        {
            MaxHeight = 200,
        });
        summary.OnChanged = _ =>
        {
            version++;
            preview.ScrollToTop();
        };

        var status = column.Add(new Label(TextRef.Of("bugReport.copied")) { Visible = false, Wrap = true, Color = TextColor.Accent });

        var buttons = column.Add(new StackPanel(Orientation.Horizontal) { Spacing = 8, HorizontalAlignment = Alignment.End });
        buttons.Add(new Button(TextRef.Of("bugReport.close"), () => ui.Windows.Close(window)) { Icon = "close", ShortcutAction = "back" });
        buttons.Add(new Button(TextRef.Of("bugReport.copy"), () =>
        {
            var copied = host.CopyToClipboard(BugReportText.ClipboardText(ui.Strings, summary.Text, details));
            ShowStatus(copied ? "bugReport.copied" : "bugReport.copyFailed");
        }) { Icon = "copy" });
        buttons.Add(new Button(TextRef.Of("bugReport.openGitHub"), () =>
        {
            var url = BugReportText.IssueUrl(ui.Strings, summary.Text, details);
            if (host.OpenInBrowser(url))
            {
                ui.Windows.Close(window);
            }
            else
            {
                ShowStatus("bugReport.openFailed");
            }
        })
        {
            Icon = "external",
            Style = ButtonStyle.Menu,
        });

        void ShowStatus(string key)
        {
            status.Text = TextRef.Of(key);
            status.Visible = true;
        }

        window.Content = column;
        return window;
    }
}
