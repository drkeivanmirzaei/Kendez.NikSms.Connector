namespace NikSms.Connector.Core.Security;

/// <summary>
/// Encrypts and decrypts sensitive local configuration values (such as API keys and DB connection strings).
/// </summary>
public interface ISecretProtector
{
    string Protect(string plaintext);
    string Unprotect(string protectedValue);
}
