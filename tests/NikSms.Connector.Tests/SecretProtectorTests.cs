using System.Security.Cryptography;
using NikSms.Connector.Core.Security;

namespace NikSms.Connector.Tests;

public sealed class SecretProtectorTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), "niksms-sec-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void ProtectAndUnprotect_RoundTripsUnicodeAndAscii()
    {
        var protector = new AesGcmSecretProtector(_tempDir);
        const string original = "Server=192.168.1.10;Password=P@ss!کلمه_عبور_۱۲۳;";

        var encrypted1 = protector.Protect(original);
        var encrypted2 = protector.Protect(original);

        Assert.StartsWith(AesGcmSecretProtector.Prefix, encrypted1, StringComparison.Ordinal);
        Assert.NotEqual(encrypted1, encrypted2);
        Assert.Equal(original, protector.Unprotect(encrypted1));
        Assert.Equal(original, protector.Unprotect(encrypted2));
    }

    [Fact]
    public void ProtectAndUnprotect_EmptyStringReturnsEmpty()
    {
        var protector = new AesGcmSecretProtector(_tempDir);

        Assert.Equal(string.Empty, protector.Protect(string.Empty));
        Assert.Equal(string.Empty, protector.Unprotect(string.Empty));
    }

    [Fact]
    public void MasterKeyPersistsAcrossInstances()
    {
        var first = new AesGcmSecretProtector(_tempDir);
        var cipher = first.Protect("nik-api-key-999");

        var second = new AesGcmSecretProtector(_tempDir);
        Assert.Equal("nik-api-key-999", second.Unprotect(cipher));
        Assert.True(File.Exists(Path.Combine(_tempDir, "master.key")));
    }

    [Fact]
    public void Unprotect_TamperedOrMissingPrefixThrowsCryptographicException()
    {
        var protector = new AesGcmSecretProtector(_tempDir);
        var cipher = protector.Protect("secret-value");
        var tampered = cipher[..^2] + (cipher[^2] == 'A' ? "BB" : "AA");

        Assert.Throws<CryptographicException>(() => protector.Unprotect("plain-not-encrypted"));
        Assert.ThrowsAny<CryptographicException>(() => protector.Unprotect(tampered));
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, recursive: true);
    }
}
