using System.Globalization;
using System.Reflection;
using Xunit;

namespace Screenshot.Tests;

[Collection("L10nAndWpf")]
public sealed class LocalizationTests
{
    [Fact]
    public void SupportedLanguages_HasAll12ExpectedLanguages()
    {
        Assert.Equal(12, L10n.SupportedLanguages.Count);

        var codes = L10n.SupportedLanguages.Select(x => x.Code).ToList();
        Assert.Equal(12, codes.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.All(L10n.SupportedLanguages, item =>
        {
            Assert.False(string.IsNullOrWhiteSpace(item.Code));
            Assert.False(string.IsNullOrWhiteSpace(item.NativeName));
        });
    }

    [Fact]
    public void AllLocalizedProperties_ReturnNonEmptyStrings_ForEveryLanguage()
    {
        var original = L10n.Current;
        try
        {
            var stringProps = typeof(L10n)
                .GetProperties(BindingFlags.Public | BindingFlags.Static)
                .Where(p => p.PropertyType == typeof(string))
                .ToList();

            Assert.NotEmpty(stringProps);

            foreach (var (language, code, _) in L10n.SupportedLanguages)
            {
                L10n.SetLanguage(language);
                Assert.Equal(language, L10n.Current);

                foreach (var prop in stringProps)
                {
                    var value = (string?)prop.GetValue(null);
                    Assert.NotNull(value);
                    // EmptyPrefix is intentionally "" in SOV languages (Korean, Japanese, Hindi, Urdu)
                    // where the sentence starts directly with the button label.
                    if (prop.Name != nameof(L10n.EmptyPrefix))
                    {
                        Assert.False(
                            string.IsNullOrWhiteSpace(value),
                            $"L10n.{prop.Name} returned empty string for language '{code}' ({language}).");
                    }
                }

                Assert.False(string.IsNullOrWhiteSpace(L10n.ToastSaved("capture.png")));
                Assert.Contains("capture.png", L10n.ToastSaved("capture.png"));
            }
        }
        finally
        {
            L10n.SetLanguage(original);
        }
    }

    [Theory]
    [InlineData("en-US", "en")]
    [InlineData("ko-KR", "ko")]
    [InlineData("ja-JP", "ja")]
    [InlineData("zh-CN", "zh-Hans")]
    [InlineData("zh-SG", "zh-Hans")]
    [InlineData("zh-TW", "zh-Hant")]
    [InlineData("zh-HK", "zh-Hant")]
    [InlineData("zh-MO", "zh-Hant")]
    [InlineData("hi-IN", "hi")]
    [InlineData("ur-PK", "ur")]
    [InlineData("ru-RU", "ru")]
    [InlineData("es-ES", "es")]
    [InlineData("fr-FR", "fr")]
    [InlineData("de-DE", "de")]
    [InlineData("pt-BR", "pt")]
    [InlineData("it-IT", "en")]
    public void DetectLanguageForCulture_MapsAll12CulturesAndFallback(string cultureName, string expectedCode)
    {
        var culture = new CultureInfo(cultureName);
        var detected = L10n.DetectLanguageForCulture(culture);
        string actualCode = L10n.SupportedLanguages.First(x => x.Language == detected).Code;
        Assert.Equal(expectedCode, actualCode);
    }

    [Fact]
    public void SetUsePrintScreenKey_UpdatesPropertyAndRaisesEvent()
    {
        bool original = L10n.UsePrintScreenKey;
        int events = 0;
        EventHandler handler = (_, _) => events++;
        L10n.PrintScreenKeyChanged += handler;
        try
        {
            L10n.SetUsePrintScreenKey(!original);
            Assert.Equal(!original, L10n.UsePrintScreenKey);
            Assert.Equal(1, events);

            // Setting the same value again should be a no-op.
            L10n.SetUsePrintScreenKey(!original);
            Assert.Equal(1, events);
        }
        finally
        {
            L10n.PrintScreenKeyChanged -= handler;
            L10n.SetUsePrintScreenKey(original);
        }
    }
}
