using System.Text.Json;
using Sidedash.Core.Weather;

namespace Sidedash.Core.Tests.Weather;

public class NwsWeatherTests
{
    private static readonly TimeZoneInfo Chicago = TimeZoneInfo.FindSystemTimeZoneById("America/Chicago");
    private static readonly DateOnly Day = new(2026, 11, 2);

    private static DateTimeOffset Local(int dayOffset, int hour, int minute = 0)
    {
        var dt = Day.AddDays(dayOffset).ToDateTime(new TimeOnly(hour, minute));
        return new DateTimeOffset(dt, Chicago.GetUtcOffset(dt));
    }

    private static string MakeHourly(
        DateTimeOffset startHour,
        int count = 16,
        Func<int, (double temp, string unit, int pop, int hum, string wind, bool isDay, string text)>? gen = null)
    {
        var periods = new List<object>(count);
        for (var i = 0; i < count; i++)
        {
            var t = startHour.AddHours(i);
            var (temp, unit, pop, hum, wind, isDay, text) = gen is not null
                ? gen(i)
                : (70.0 + i % 5, "F", 10, 55, "5 to 10 mph", t.Hour is >= 6 and < 18, "Partly Sunny");
            periods.Add(new
            {
                startTime = t.ToString("O"),
                temperature = temp,
                temperatureUnit = unit,
                probabilityOfPrecipitation = new { value = pop },
                relativeHumidity = new { value = hum },
                windSpeed = wind,
                isDaytime = isDay,
                shortForecast = text
            });
        }
        return JsonSerializer.Serialize(new { properties = new { periods } });
    }

    private static string MakeDaily(int highF, int lowF, string unit = "F") =>
        JsonSerializer.Serialize(new
        {
            properties = new
            {
                periods = new object[]
                {
                    new { isDaytime = true, temperature = highF, temperatureUnit = unit },
                    new { isDaytime = false, temperature = lowF, temperatureUnit = unit },
                }
            }
        });

    [Fact]
    public void Parse_BuildsTwelveHourCurveAndAppliesDailyHighLow()
    {
        var hourly = MakeHourly(Local(0, 8), 20, i =>
            (68.0 + i, "F", 5, 50, "6 to 12 mph", true, "Sunny then Partly Cloudy"));
        var daily = MakeDaily(84, 58);

        var card = NwsWeather.Parse(hourly, daily, Local(0, 9, 25), Chicago);

        Assert.Equal(69, card.NowTempF);
        Assert.Equal("Sunny", card.Condition);
        Assert.Equal(84, card.HighF);
        Assert.Equal(58, card.LowF);
        Assert.Equal(12, card.WindMph);
        Assert.Equal(50, card.HumidityPct);
        Assert.Equal(13, card.Curve.Count);
        Assert.Equal(Local(0, 9), card.Curve[0].Time);
        Assert.Equal(Local(0, 21), card.Curve[^1].Time);
        Assert.Null(card.Rain);
    }

    [Fact]
    public void Parse_ConvertsCelsiusToFahrenheit()
    {
        var hourly = MakeHourly(Local(0, 9), 14, _ => (20.0, "C", 0, 45, "5 mph", true, "Clear"));
        var daily = MakeDaily(25, 10, "C");

        var card = NwsWeather.Parse(hourly, daily, Local(0, 9, 10), Chicago);

        Assert.Equal(68, card.NowTempF);
        Assert.Equal(77, card.HighF);
        Assert.Equal(50, card.LowF);
    }

    [Fact]
    public void Parse_AppliesWindChillAndHeatIndex()
    {
        var cold = NwsWeather.Parse(
            MakeHourly(Local(0, 9), 14, _ => (30.0, "F", 0, 40, "15 mph", true, "Clear")),
            null, Local(0, 9), Chicago);
        Assert.True(cold.FeelsF < cold.NowTempF, $"Expected wind chill < {cold.NowTempF}, got {cold.FeelsF}");

        var hot = NwsWeather.Parse(
            MakeHourly(Local(0, 14), 14, _ => (92.0, "F", 0, 70, "5 mph", true, "Sunny")),
            null, Local(0, 14), Chicago);
        Assert.True(hot.FeelsF > hot.NowTempF, $"Expected heat index > {hot.NowTempF}, got {hot.FeelsF}");
    }

    [Fact]
    public void Parse_DetectsContiguousRainWindow()
    {
        var hourly = MakeHourly(Local(0, 9), 14, i =>
        {
            var pop = i is >= 3 and <= 5 ? (i == 4 ? 75 : 50) : 10;
            return (70.0, "F", pop, 65, "8 mph", true, pop >= 40 ? "Rain Showers" : "Cloudy");
        });

        var card = NwsWeather.Parse(hourly, null, Local(0, 9), Chicago);

        Assert.NotNull(card.Rain);
        Assert.Equal(Local(0, 12), card.Rain!.Start);
        Assert.Equal(Local(0, 15), card.Rain.End);
        Assert.Equal(75, card.Rain.PeakProb);
    }

    [Fact]
    public void Parse_ThrowsWhenNoPeriods()
    {
        const string empty = "{\"properties\":{\"periods\":[]}}";
        Assert.Throws<InvalidOperationException>(() => NwsWeather.Parse(empty, null, Local(0, 9), Chicago));
    }

    [Theory]
    [InlineData("Chance Thunderstorms", true, "thunder")]
    [InlineData("Light Snow Showers", false, "snow")]
    [InlineData("Patchy Drizzle", true, "drizzle")]
    [InlineData("Isolated Showers", true, "showers-day")]
    [InlineData("Isolated Showers", false, "showers-night")]
    [InlineData("Heavy Rain", true, "rain")]
    [InlineData("Areas Of Fog", false, "fog")]
    [InlineData("Mostly Cloudy", true, "cloudy")]
    [InlineData("Partly Cloudy", false, "partly-night")]
    [InlineData("Sunny", true, "clear-day")]
    [InlineData("Clear", false, "clear-night")]
    public void IconFor_MapsNwsForecastPhrases(string text, bool isDay, string expected)
    {
        Assert.Equal(expected, NwsWeather.IconFor(text, isDay));
    }
}
