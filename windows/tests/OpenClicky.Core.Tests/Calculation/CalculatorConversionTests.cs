using OpenClicky.Core.Calculation;
using OpenClicky.Core.Launcher;
using Xunit;

namespace OpenClicky.Core.Tests.Calculation;

public class CalculatorConversionTests
{
    private static string? Copy(string input) => CalculatorEngine.Evaluate(input)?.Copy;

    [Theory]
    [InlineData("5 km en m", "5000 m")]
    [InlineData("5 km en miles", "3,10686 mi")]
    [InlineData("5km to mi", "3,10686 mi")]
    [InlineData("10 kilomètres en mètres", "10000 m")]
    [InlineData("10 KM en M", "10000 m")]
    [InlineData("12 pouces en cm", "30,48 cm")]
    [InlineData("5 in en cm", "12,7 cm")]
    [InlineData("6 pieds en m", "1,8288 m")]
    [InlineData("1 nmi en km", "1,852 km")]
    [InlineData("2,5 kg en lb", "5,51156 lb")]
    [InlineData("16 oz en g", "453,59237 g")]
    [InlineData("1 t en kg", "1000 kg")]
    [InlineData("33 cl en l", "0,33 l")]
    [InlineData("1 gal en L", "3,785411784 L")]
    [InlineData("1 m³ en l", "1000 l")]
    [InlineData("1 m3 en litres", "1000 l")]
    [InlineData("3 m² en cm²", "30000 cm²")]
    [InlineData("1 ha en m2", "10000 m2")]
    [InlineData("1 ha en mètres carrés", "10000 m²")]
    [InlineData("1 acre en m²", "4046,86 m²")]
    [InlineData("1,5 h en min", "90 min")]
    [InlineData("1 jour en heures", "24 h")]
    [InlineData("2 semaines en jours", "14 j")]
    [InlineData("90 min en h", "1,5 h")]
    [InlineData("1 an en jours", "365,25 j")]
    [InlineData("100 km/h en m/s", "27,7778 m/s")]
    [InlineData("60 mph en km/h", "96,56064 km/h")]
    [InlineData("100 km/h en mph", "62,1371 mph")]
    [InlineData("10 nœuds en km/h", "18,52 km/h")]
    [InlineData("3,5 Go en Mo", "3500 Mo")]
    [InlineData("3,5 GB en MB", "3500 MB")]
    [InlineData("2 gigaoctets en mégaoctets", "2000 Mo")]
    [InlineData("1 Gio en Mio", "1024 Mio")]
    [InlineData("1 GiB en MB", "1073,741824 MB")]
    [InlineData("1 Go en Mio", "953,674 Mio")]
    [InlineData("8 bit en o", "1 o")]
    [InlineData("100 °C en °F", "212 °F")]
    [InlineData("-40 °C en °F", "-40 °F")]
    [InlineData("98,6 °F en °C", "37 °C")]
    [InlineData("0 K en °C", "-273,15 °C")]
    [InlineData("20 celsius en kelvin", "293,15 K")]
    [InlineData("20 ° C en F", "68 °F")]
    [InlineData("1 kcal en kJ", "4,184 kJ")]
    [InlineData("1 kWh en J", "3600000 J")]
    [InlineData("180° en rad", "3,14159 rad")]
    [InlineData("1 tour en degrés", "360 °")]
    [InlineData("(2 + 3) km en m", "5000 m")]
    [InlineData("(2²) km en m", "4000 m")]
    [InlineData("sin(30°) m en cm", "50 cm")]
    [InlineData("pi rad en degrés", "180 °")]
    [InlineData("1 000 m en km", "1 km")]
    [InlineData("5 km -> m", "5000 m")]
    [InlineData("5 km → m", "5000 m")]
    [InlineData("5 km vers m", "5000 m")]
    [InlineData("1 µm en nm", "1000 nm")]
    [InlineData("123456789 m en km", "123456,789 km")]
    [InlineData("1 mm en km", "0,000001 km")]
    public void Conversions(string input, string expected) => Assert.Equal(expected, Copy(input));

    [Theory]
    [InlineData("5 km en kg")]
    [InlineData("5 km en")]
    [InlineData("km en m")]
    [InlineData("5 km en parsecs")]
    [InlineData("5 truc en m")]
    [InlineData("5 en m")]
    [InlineData("5 km en m en cm")]
    [InlineData("1 J en j")]
    [InlineData("5 EUR en USD")]
    public void ImpossibleConversions(string input) => Assert.Null(CalculatorEngine.Evaluate(input));

    [Fact]
    public void ConversionResultIsDescribed()
    {
        var result = CalculatorEngine.Evaluate("1500 m en km")!;
        Assert.Equal(CalculationKind.Conversion, result.Kind);
        Assert.Equal("1,5 km", result.Display);
        Assert.Equal("1,5 km", result.Copy);
        Assert.Equal("1.5", result.Invariant);
        Assert.Equal("1500 m = 1,5 km", result.Expression);
        Assert.Equal(CalculatorUnits.Length, result.Dimension);

        var big = CalculatorEngine.Evaluate("12 km en m")!;
        Assert.Equal("12 000 m", big.Display);
        Assert.Equal("12000 m", big.Copy);
    }

    [Theory]
    [InlineData("J", "J")]
    [InlineData("j", "j")]
    [InlineData("kilomètre", "km")]
    [InlineData("Kilometre", "km")]
    [InlineData("kilomètres", "km")]
    [InlineData("mois", "mois")]
    [InlineData("ans", "an")]
    [InlineData("° F", "°F")]
    [InlineData("GO", "Go")]
    [InlineData("mb", "Mo")]
    [InlineData("um", "µm")]
    [InlineData("fl oz", "fl oz")]
    public void UnitNames(string name, string symbol) => Assert.Equal(symbol, CalculatorUnits.Find(name)?.Symbol);

    [Fact]
    public void EveryUnitRoundTrips()
    {
        Assert.True(CalculatorUnits.Units.Count > 50);
        foreach (var unit in CalculatorUnits.Units)
        {
            Assert.Same(unit, CalculatorUnits.Find(unit.Symbol));
            Assert.Equal(42, unit.FromBase(unit.ToBase(42)), 9);
        }
    }

    [Fact]
    public void LauncherRowCopiesTheResult()
    {
        var provider = new CalculatorLauncherProvider();
        Assert.Equal("calculator", provider.Id);
        Assert.Empty(provider.Search(new LauncherQuery("")));
        Assert.Empty(provider.Search(new LauncherQuery("notepad")));
        Assert.Empty(provider.Search(new LauncherQuery("2024")));

        var item = Assert.Single(provider.Search(new LauncherQuery("2 * (3,5 + 4)")));
        Assert.Equal("15", item.Title);
        Assert.Equal(CalculatorLauncherProvider.CategoryName, item.Category);
        Assert.Equal(100, item.Score);
        Assert.True(item.IsPrivate);

        var copied = new List<string>();
        var invocation = new LauncherInvocation(0, new LauncherQuery("")) { CopyText = copied.Add };
        item.Primary.Run(invocation);
        item.Secondary!.Run(invocation);
        Assert.Equal(["15", "15"], copied);

        var conversion = Assert.Single(provider.Search(new LauncherQuery("1234,5 m en km")));
        copied.Clear();
        conversion.Primary.Run(invocation);
        conversion.Secondary!.Run(invocation);
        var copyMore = Assert.Single(conversion.Actions);
        Assert.Equal(LauncherShortcut.CopyMore, copyMore.Shortcut);
        copyMore.Run(invocation);
        Assert.Equal(["1,2345 km", "1.2345", "1234,5 m = 1,2345 km"], copied);
        Assert.Equal("Longueur · 1234,5 m = 1,2345 km", conversion.Subtitle);

        var menu = LauncherActions.Menu(conversion);
        Assert.Equal(3, menu.Count);
        Assert.Equal(LauncherShortcut.CopyMore, menu[2].Shortcut);
    }

    [Theory]
    [InlineData("calc 2 + 2", "4")]
    [InlineData("calcul 10 % de 50", "5")]
    [InlineData("= 3 * 3", "9")]
    public void ScopeKeywords(string query, string title) =>
        Assert.Equal(title, Assert.Single(new CalculatorLauncherProvider().Search(new LauncherQuery(query))).Title);
}
