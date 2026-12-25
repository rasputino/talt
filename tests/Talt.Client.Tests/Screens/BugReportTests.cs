using Talt.Client.Localization;
using Talt.Client.Screens;
using Talt.Client.Tests.Localization;
using Talt.Client.Tests.Ui;
using Talt.Client.Ui;
using Talt.Client.Ui.Widgets;
using Talt.Client.Ui.Windows;

namespace Talt.Client.Tests.Screens;

public class BugReportTextTests
{
    [Theory]
    [MemberData(nameof(TestLanguages.All), MemberType = typeof(TestLanguages))]
    public void Title_UsesTheSummaryOrAGenericOne(string language)
    {
        var strings = Strings.Load(language);
        Assert.Contains("Cargo disappears", BugReportText.Title(strings, "  Cargo disappears  "), StringComparison.Ordinal);
        Assert.Equal(strings.Get("bugReport.issue.titleEmpty"), BugReportText.Title(strings, "   "));
    }

    [Theory]
    [InlineData("en", "What happened", "Technical details")]
    [InlineData("es", "Qué ha pasado", "Datos técnicos")]
    public void Body_HasTheDescriptionAndTheTechnicalDetails(string language, string happened, string details)
    {
        var strings = Strings.Load(language);
        var body = BugReportText.Body(strings, "The train stopped at a signal", "Version: 1.0.0");
        Assert.Contains(happened, body, StringComparison.Ordinal);
        Assert.Contains(details, body, StringComparison.Ordinal);
        Assert.Contains("The train stopped at a signal", body, StringComparison.Ordinal);
        Assert.Contains("Version: 1.0.0", body, StringComparison.Ordinal);
        Assert.Contains(strings.Get("bugReport.issue.noSummary"), BugReportText.Body(strings, "", "Version: 1.0.0"), StringComparison.Ordinal);
    }

    [Fact]
    public void IssueUrl_PrefillsTheTitleBodyAndBugLabel()
    {
        var strings = Strings.Load("en");
        var url = BugReportText.IssueUrl(strings, "Cargo disappears", "Version: 1.0.0\nGPU: test");
        Assert.StartsWith(BugReportText.RepositoryUrl + "/issues/new?", url, StringComparison.Ordinal);
        Assert.Contains("labels=bug", url, StringComparison.Ordinal);
        Assert.Contains(Uri.EscapeDataString("Cargo disappears"), url, StringComparison.Ordinal);
        Assert.Contains(Uri.EscapeDataString("GPU: test"), url, StringComparison.Ordinal);
        Assert.DoesNotContain("\n", url);
        Assert.DoesNotContain(" ", url);
    }

    [Fact]
    public void IssueUrl_CutsAVeryLongReportAndPointsToTheClipboardCopy()
    {
        var strings = Strings.Load("en");
        var details = new string('x', 20_000);
        var url = BugReportText.IssueUrl(strings, "Long report", details);
        Assert.Contains(Uri.EscapeDataString(strings.Get("bugReport.issue.truncated")), url, StringComparison.Ordinal);
        Assert.DoesNotContain(Uri.EscapeDataString(details), url, StringComparison.Ordinal);
    }
}

public class BugReportWindowTests
{
    private static (UiWindow Window, TextInput Summary, FakeBugReportHost Host, UiContext Ui) Create(string language = "en")
    {
        var ui = UiTestKit.CreateContext(language);
        var host = new FakeBugReportHost(ui, "Version: 1.2.3\nGPU: Test GPU");
        var window = BugReportWindow.Create(host);
        return (window, UiTestKit.Walk(window).OfType<TextInput>().Single(), host, ui);
    }

    [Fact]
    public void Copy_PutsTheWholeReportInTheClipboardAndSaysSo()
    {
        var (window, summary, host, _) = Create();
        summary.Text = "Signals stay red";
        Click(window, "bugReport.copy");

        Assert.NotNull(host.Clipboard);
        Assert.Contains("Signals stay red", host.Clipboard, StringComparison.Ordinal);
        Assert.Contains("GPU: Test GPU", host.Clipboard, StringComparison.Ordinal);
        Assert.True(Status(window, "bugReport.copied"));
    }

    [Fact]
    public void Copy_ReportsAFailedClipboard()
    {
        var (window, summary, host, _) = Create("es");
        summary.Text = "No se puede copiar";
        host.CopySucceeds = false;
        Click(window, "bugReport.copy");

        Assert.NotNull(host.Clipboard);
        Assert.Contains("No se puede copiar", host.Clipboard, StringComparison.Ordinal);
        Assert.True(Status(window, "bugReport.copyFailed"));
    }

    [Fact]
    public void OpenGitHub_OpensTheIssueWithTheReport()
    {
        var (window, summary, host, _) = Create();
        summary.Text = "Trains vanish";
        Click(window, "bugReport.openGitHub");

        Assert.NotNull(host.OpenedUrl);
        Assert.Contains("github.com/rasputino/talt/issues/new", host.OpenedUrl, StringComparison.Ordinal);
        Assert.Contains(Uri.EscapeDataString("Trains vanish"), host.OpenedUrl, StringComparison.Ordinal);
    }

    [Fact]
    public void OpenGitHub_ReportsWhenNoBrowserCouldBeOpened()
    {
        var (window, summary, host, _) = Create();
        summary.Text = "No browser";
        host.OpenSucceeds = false;
        Click(window, "bugReport.openGitHub");

        Assert.True(Status(window, "bugReport.openFailed"));
    }

    [Fact]
    public void PreviewFollowsTheSummaryAndTheTechnicalDetails()
    {
        var (window, summary, _, ui) = Create();
        var preview = UiTestKit.Walk(window).OfType<Label>().First(l => l.Text.Key is null);
        Assert.Contains("GPU: Test GPU", preview.Text.Resolve(ui), StringComparison.Ordinal);
        summary.Text = "Changed text";
        summary.OnChanged?.Invoke(summary.Text);
        Assert.Contains("Changed text", preview.Text.Resolve(ui), StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(TestLanguages.All), MemberType = typeof(TestLanguages))]
    public void CopyAndOpenGitHub_SendExactlyThePreviewEvenWhenTheDetailsChange(string language)
    {
        var ui = UiTestKit.CreateContext(language);
        var reads = 0;
        var host = new FakeBugReportHost(ui, () => $"Version: 1.2.3\nTick: {++reads}");
        var window = BugReportWindow.Create(host);
        var summary = UiTestKit.Walk(window).OfType<TextInput>().Single();
        var preview = UiTestKit.Walk(window).OfType<Label>().First(l => l.Text.Key is null);

        summary.Text = "Cargo disappears";
        summary.OnChanged?.Invoke(summary.Text);
        var shown = preview.Text.Resolve(ui);
        Click(window, "bugReport.copy");
        Click(window, "bugReport.openGitHub");

        Assert.Contains("Tick: 1", shown, StringComparison.Ordinal);
        Assert.Equal(shown, host.Clipboard);
        Assert.Equal(BugReportText.IssueUrl(ui.Strings, "Cargo disappears", "Version: 1.2.3\nTick: 1"), host.OpenedUrl);
        Assert.Equal(1, reads);
    }

    [Fact]
    public void Preview_FollowsALanguageChange()
    {
        var (window, summary, _, ui) = Create();
        summary.Text = "Signals stay red";
        summary.OnChanged?.Invoke(summary.Text);
        var preview = UiTestKit.Walk(window).OfType<Label>().First(l => l.Text.Key is null);
        var english = preview.Text.Resolve(ui);

        ui.SetStrings(Strings.Load("es"));

        var spanish = preview.Text.Resolve(ui);
        Assert.NotEqual(english, spanish);
        Assert.Equal(BugReportText.ClipboardText(ui.Strings, "Signals stay red", "Version: 1.2.3\nGPU: Test GPU"), spanish);
    }

    private static void Click(Widget window, string key)
    {
        var button = UiTestKit.Walk(window).OfType<Button>().Single(b => b.Text?.Key == key);
        button.Click();
    }

    private static bool Status(Widget window, string key) =>
        UiTestKit.Walk(window).OfType<Label>().Any(l => l.Visible && l.Text.Key == key);
}
