using System.Text.Json;

namespace ClinicIntake.FormEngine.Tests;

/// <summary>Answers come from outside, so broken JSON must never reach the engine.</summary>
public sealed class AnswerJsonTests
{
    [Theory]
    [InlineData("""[null]""")]
    [InlineData("""[{"linkId":"q","answer":[null]}]""")]
    [InlineData("""[{"linkId":"s","item":[null]}]""")]
    [InlineData("""[{"linkId":null}]""")]
    [InlineData("""[{"answer":[]}]""")]
    [InlineData("""[{"linkId":"q","extra":1}]""")]
    [InlineData("""[{"linkId":"q","answer":[{"valueDecimal":1e-30}]}]""")]
    [InlineData("""[{"linkId":"q","answer":[{"valueDecimal":1e400}]}]""")]
    public void Rejects(string json) =>
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<IReadOnlyList<ResponseItem>>(json, FormJson.Options));

    [Theory]
    [InlineData("5.0", "5")]
    [InlineData("5.00000000000000000001", "5")]
    [InlineData("999999999.123456", "999999999.123456")]
    [InlineData("0.1", "0.1")]
    [InlineData("-0", "0")]
    [InlineData("1e21", "1000000000000000000000")]
    public void Reads_a_number_as_JavaScript_does(string json, string expected) =>
        Assert.Equal(
            decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture),
            JsonSerializer.Deserialize<decimal>(json, FormJson.Options));
}
