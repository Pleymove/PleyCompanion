using OpenClicky.Core.Calculation;
using Xunit;

namespace OpenClicky.Core.Tests.Calculation;

public class CalculatorEngineTests
{
    private static string? Copy(string input) => CalculatorEngine.Evaluate(input)?.Copy;

    [Theory]
    [InlineData("2 * (3,5 + 4)", "15")]
    [InlineData("2*(3.5+4)", "15")]
    [InlineData("-2+3*4", "10")]
    [InlineData("1 + 2 * 3", "7")]
    [InlineData("(1 + 2) * 3", "9")]
    [InlineData("10 / 4", "2,5")]
    [InlineData("7 - 10", "-3")]
    [InlineData("3 × 4", "12")]
    [InlineData("3 x 4", "12")]
    [InlineData("3x4", "12")]
    [InlineData("12 ÷ 4", "3")]
    [InlineData("3 · 4", "12")]
    [InlineData("5 − 2", "3")]
    [InlineData("2^10", "1024")]
    [InlineData("2**3", "8")]
    [InlineData("2^3^2", "512")]
    [InlineData("-2^2", "-4")]
    [InlineData("2^-1", "0,5")]
    [InlineData("2(3 + 4)", "14")]
    [InlineData("(1 + 1)(2 + 2)", "8")]
    [InlineData("17 mod 5", "2")]
    [InlineData("-7 mod 3", "2")]
    [InlineData("5!", "120")]
    [InlineData("0!", "1")]
    [InlineData("3²", "9")]
    [InlineData("2³ + 1", "9")]
    [InlineData("√16 + 1", "5")]
    [InlineData("0,1 + 0,2", "0,3")]
    [InlineData("1/3", "0,333333333333")]
    [InlineData("2/3", "0,666666666667")]
    [InlineData("1 000 000 / 4", "250000")]
    [InlineData("1 234,5 * 2", "2469")]
    [InlineData("1,5e3 + 1", "1501")]
    [InlineData("2E-3 * 1000", "2")]
    [InlineData("=2+2", "4")]
    [InlineData("2+2=", "4")]
    [InlineData("  ( ( 2 ) ) + 1 ", "3")]
    public void Arithmetic(string input, string expected) => Assert.Equal(expected, Copy(input));

    [Theory]
    [InlineData("200 + 10%", "220")]
    [InlineData("200 + 10 %", "220")]
    [InlineData("200 - 10 %", "180")]
    [InlineData("100 - 20% - 10%", "72")]
    [InlineData("200 * 10%", "20")]
    [InlineData("50 / 10%", "500")]
    [InlineData("10 % de 200", "20")]
    [InlineData("20% of 150", "30")]
    [InlineData("10 % de 200 + 5", "25")]
    [InlineData("12,5%", "0,125")]
    [InlineData("200 + -10%", "180")]
    [InlineData("10% + 5%", "0,15")]
    public void Percentages(string input, string expected) => Assert.Equal(expected, Copy(input));

    [Theory]
    [InlineData("sqrt(16)", "4")]
    [InlineData("racine(2)", "1,41421356237")]
    [InlineData("RACINE(9)", "3")]
    [InlineData("abs(-3)", "3")]
    [InlineData("arrondi(2,345; 2)", "2,35")]
    [InlineData("round(2.5)", "3")]
    [InlineData("round(-2.5)", "-3")]
    [InlineData("max(1; 7; 3)", "7")]
    [InlineData("max(1, 7, 3)", "7")]
    [InlineData("min(4; 2)", "2")]
    [InlineData("moyenne(2; 4; 9)", "5")]
    [InlineData("somme(1; 2; 3)", "6")]
    [InlineData("floor(2,7) + ceil(2,1)", "5")]
    [InlineData("ln(e)", "1")]
    [InlineData("log(1000)", "3")]
    [InlineData("log2(8)", "3")]
    [InlineData("exp(0) + 1", "2")]
    [InlineData("sin(30°)", "0,5")]
    [InlineData("cos(0)", "1")]
    [InlineData("cos(pi)", "-1")]
    [InlineData("2 * π", "6,28318530718")]
    [InlineData("tan(45°)", "1")]
    [InlineData("pi + pi", "6,28318530718")]
    [InlineData("e^e", "15,1542622415")]
    [InlineData("2 sqrt(4)", null)]
    public void Functions(string input, string? expected) => Assert.Equal(expected, Copy(input));

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("42")]
    [InlineData("-5")]
    [InlineData("(5)")]
    [InlineData("3,5")]
    [InlineData("pi")]
    [InlineData("e")]
    [InlineData("notepad")]
    [InlineData("g météo paris")]
    [InlineData("1/0")]
    [InlineData("0/0")]
    [InlineData("5 mod 0")]
    [InlineData("1; start")]
    [InlineData("(1+2")]
    [InlineData("1+2)")]
    [InlineData("2 +")]
    [InlineData("* 2")]
    [InlineData("2 3")]
    [InlineData("0.13.0")]
    [InlineData("06 12 34 56 78")]
    [InlineData("sqrt(-1)")]
    [InlineData("ln(0)")]
    [InlineData("(-8)^(1/3)")]
    [InlineData("10^400")]
    [InlineData("171!")]
    [InlineData("2,5!")]
    [InlineData("(-1)!")]
    [InlineData("arrondi(2; 0,5)")]
    [InlineData("max()")]
    [InlineData("abs(1; 2)")]
    [InlineData("foo(2)")]
    [InlineData("2 + foo")]
    [InlineData("system(\"calc\") + 1")]
    [InlineData("Process.Start(1)")]
    [InlineData("2 + 2; rm -rf /")]
    [InlineData("5 km")]
    [InlineData("10 %% 2")]
    public void NotACalculation(string input) => Assert.Null(CalculatorEngine.Evaluate(input));

    [Fact]
    public void NullInputIsNotACalculation() => Assert.Null(CalculatorEngine.Evaluate(null));

    [Fact]
    public void TooLongOrTooDeepIsRefusedQuickly()
    {
        Assert.Null(CalculatorEngine.Evaluate(string.Join("+", Enumerable.Repeat("1", 150))));
        Assert.Equal("100", Copy(string.Join("+", Enumerable.Repeat("1", 100))));
        var deep = new string('(', CalculatorEngine.MaxDepth + 1) + "1" + new string(')', CalculatorEngine.MaxDepth + 1) + "+1";
        Assert.Null(CalculatorEngine.Evaluate(deep));
        var allowed = new string('(', CalculatorEngine.MaxDepth) + "1" + new string(')', CalculatorEngine.MaxDepth) + "+1";
        Assert.Equal("2", Copy(allowed));
        // Unary signs nest without parentheses: bounded by MaxLength, never a stack overflow.
        Assert.Equal("2", Copy(new string('-', 190) + "1+1"));
    }

    [Fact]
    public void DisplayGroupsThousandsAndCopyDoesNot()
    {
        var result = CalculatorEngine.Evaluate("1234567,5 * 2")!;
        Assert.Equal(CalculationKind.Arithmetic, result.Kind);
        Assert.Equal("2 469 135", result.Display);
        Assert.Equal("2469135", result.Copy);
        Assert.Equal("2469135", result.Invariant);
        Assert.Equal(2469135, result.Value);
        Assert.Equal("1234567,5 * 2 = 2469135", result.Expression);

        var fraction = CalculatorEngine.Evaluate("12345,25 * 2")!;
        Assert.Equal("24 690,5", fraction.Display);
        Assert.Equal("24690,5", fraction.Copy);
        Assert.Equal("24690.5", fraction.Invariant);
    }

    [Fact]
    public void ResultsDoNotDependOnTheMachineCulture()
    {
        var saved = Thread.CurrentThread.CurrentCulture;
        try
        {
            Thread.CurrentThread.CurrentCulture = new System.Globalization.CultureInfo("en-US");
            Assert.Equal("2,5", Copy("5 / 2"));
            Assert.Equal("15", Copy("2 * (3,5 + 4)"));
            Thread.CurrentThread.CurrentCulture = new System.Globalization.CultureInfo("de-DE");
            Assert.Equal("1,5", Copy("1.5 * 1"));
        }
        finally { Thread.CurrentThread.CurrentCulture = saved; }
    }

    [Fact]
    public void RandomTextNeverThrowsAndStaysFast()
    {
        // Whatever is typed, Evaluate answers or returns null: it never throws into the launcher.
        const string alphabet = "0123456789 ,.+-*/^%!()°²√;xeEπ kmenGoCF°sinlogmod=>→";
        var random = new Random(20261201);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        for (var round = 0; round < 20000; round++)
        {
            var length = random.Next(1, 40);
            var text = new string(Enumerable.Range(0, length).Select(_ => alphabet[random.Next(alphabet.Length)]).ToArray());
            var result = CalculatorEngine.Evaluate(text);
            if (result != null) Assert.True(double.IsFinite(result.Value), text);
        }
        // About a microsecond each; the bound only catches a pathological slowdown.
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10), $"20 000 evaluations took {watch.Elapsed}.");
    }

    [Theory]
    [InlineData("2^60", "1,15292150461E+18")]
    [InlineData("1 / 10^12", "1E-12")]
    [InlineData("-(2^60)", "-1,15292150461E+18")]
    [InlineData("0,000123 * 1", "0,000123")]
    public void VeryLargeOrSmallNumbersUseAnExponent(string input, string expected) => Assert.Equal(expected, Copy(input));
}
