using NikSms.Connector.Core.Security;

namespace NikSms.Connector.Tests;

public sealed class PasswordHasherTests
{
    [Fact]
    public void HashAndVerify_ValidPasswordSucceeds_WrongFails()
    {
        var hash = PasswordHasher.Hash("Str0ng!Pass#1405");

        Assert.StartsWith("pbkdf2:sha256:100000:", hash, StringComparison.Ordinal);
        Assert.True(PasswordHasher.Verify("Str0ng!Pass#1405", hash));
        Assert.False(PasswordHasher.Verify("WrongPassword", hash));
    }

    [Fact]
    public void Verify_MalformedOrEmptyHashReturnsFalse()
    {
        Assert.False(PasswordHasher.Verify("anything", null));
        Assert.False(PasswordHasher.Verify("anything", ""));
        Assert.False(PasswordHasher.Verify("anything", "not-valid-format"));
        Assert.False(PasswordHasher.Verify("anything", "pbkdf2:sha256:0:abc:def"));
        Assert.False(PasswordHasher.Verify("anything", "pbkdf2:sha256:100:!!!:@@@"));
    }
}
