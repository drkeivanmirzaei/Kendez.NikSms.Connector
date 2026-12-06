using NikSms.Connector.Core.Models;
using NikSms.Connector.NikSmsClient.Validation;

namespace NikSms.Connector.Tests;

public sealed class PhoneNumberValidatorTests
{
    [Theory]
    [InlineData("09123456789", "09123456789")]
    [InlineData("۰۹۱۲۳۴۵۶۷۸۹", "09123456789")]
    [InlineData("٠٩١٢٣٤٥٦٧٨٩", "09123456789")]
    [InlineData("+98 912-345 6789", "09123456789")]
    [InlineData("0098\u200c9123456789", "09123456789")]
    [InlineData("989123456789", "09123456789")]
    [InlineData("9123456789", "09123456789")]
    public void TryNormalizeIranMobile_AcceptsValidFormatsAndNormalizesTo09(string input, string expected)
    {
        var ok = PhoneNumberValidator.TryNormalizeIranMobile(input, out var normalized);

        Assert.True(ok);
        Assert.Equal(expected, normalized);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("02188776655")]
    [InlineData("08123456789")]
    [InlineData("0912345")]
    [InlineData("091234567890")]
    [InlineData("0912+3456789")]
    [InlineData("+19123456789")]
    public void TryNormalizeIranMobile_RejectsInvalidNumbers(string? input)
    {
        var ok = PhoneNumberValidator.TryNormalizeIranMobile(input, out var normalized);

        Assert.False(ok);
        Assert.Equal(string.Empty, normalized);
    }

    [Fact]
    public void SenderNumberResolver_RespectsOverrideDefaultAndOmitSetting()
    {
        var omitSettings = new NikSmsSettings { DefaultSenderNumber = "", OmitSenderNumberWhenEmpty = true };
        Assert.Null(SenderNumberResolver.Resolve(null, omitSettings));
        Assert.Equal("50004001", SenderNumberResolver.Resolve(" 50004001 ", omitSettings));

        var withDefault = new NikSmsSettings { DefaultSenderNumber = "30001001", OmitSenderNumberWhenEmpty = true };
        Assert.Equal("30001001", SenderNumberResolver.Resolve("", withDefault));
        Assert.Equal("50009000", SenderNumberResolver.Resolve("50009000", withDefault));

        var explicitEmpty = new NikSmsSettings { DefaultSenderNumber = "", OmitSenderNumberWhenEmpty = false };
        Assert.Equal(string.Empty, SenderNumberResolver.Resolve(null, explicitEmpty));
    }
}
