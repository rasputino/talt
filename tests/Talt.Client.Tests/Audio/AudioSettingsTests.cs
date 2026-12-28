using Talt.Client.Screens;
using Talt.Client.Tests.Ui;
using Talt.Client.Ui.Widgets;
using Xunit;

namespace Talt.Client.Tests.Audio;

public class AudioSettingsTests
{
    [Fact]
    public void SettingsWindow_HasFourVolumeSlidersAndMute()
    {
        var ui = UiTestKit.CreateContext("en");
        var host = new FakeHost(ui);
        var window = SettingsWindow.Create(host);
        var sliders = UiTestKit.Walk(window).OfType<Slider>().ToArray();
        Assert.Equal(4, sliders.Length);
        var mute = UiTestKit.Walk(window).OfType<Checkbox>().First(c => c.Text.Key == "settings.mute");
        Assert.Equal("Mute all sound", mute.Text.Resolve(ui));
    }

    [Fact]
    public void MovingASlider_UpdatesTheRightSettingAndApplies()
    {
        var ui = UiTestKit.CreateContext("es");
        var host = new FakeHost(ui);
        var window = SettingsWindow.Create(host);
        var sliders = UiTestKit.Walk(window).OfType<Slider>().ToArray();
        sliders[1].OnChanged(0.25f);
        Assert.Equal(0.25f, host.Settings.MusicVolume);
        Assert.Contains("apply", host.Calls);
    }

    [Fact]
    public void VehicleSounds_CanBeChosen()
    {
        var ui = UiTestKit.CreateContext("en");
        var host = new FakeHost(ui);
        var dropdown = UiTestKit.Walk(SettingsWindow.Create(host)).OfType<Dropdown>().Single(d => d.Choices.Any(c => c.Value is VehicleSoundMode));
        Assert.Equal(3, dropdown.Choices.Count);
        Assert.Equal(VehicleSoundMode.StartStopAndApproach, dropdown.Choices[dropdown.SelectedIndex()].Value);
        dropdown.OnSelected(2);
        Assert.Equal(VehicleSoundMode.Continuous, host.Settings.VehicleSounds);
        Assert.Contains("apply", host.Calls);
    }

    [Fact]
    public void MuteCheckbox_CanBeToggled()
    {
        var ui = UiTestKit.CreateContext("en");
        var host = new FakeHost(ui);
        var mute = UiTestKit.Walk(SettingsWindow.Create(host)).OfType<Checkbox>().First(c => c.Text.Key == "settings.mute");
        mute.OnChanged(true);
        Assert.True(host.Settings.Muted);
        Assert.Contains("apply", host.Calls);
    }
}
