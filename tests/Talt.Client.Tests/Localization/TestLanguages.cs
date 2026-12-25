using Talt.Client.Localization;

namespace Talt.Client.Tests.Localization;

/// <summary>Theory data: every interface language, so a new one is tested without editing the tests.</summary>
public static class TestLanguages
{
    public static TheoryData<string> All => new(Strings.SupportedLanguages);

    /// <summary>Every language at the normal and the double interface size.</summary>
    public static TheoryData<string, float> AllAtScales
    {
        get
        {
            var data = new TheoryData<string, float>();
            foreach (var language in Strings.SupportedLanguages)
            {
                data.Add(language, 1f);
                data.Add(language, 2f);
            }

            return data;
        }
    }
}
