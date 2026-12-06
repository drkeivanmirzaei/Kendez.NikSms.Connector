using NikSms.Connector.Data.Sql;

namespace NikSms.Connector.Tests;

public sealed class SqlIdentifierGuardTests
{
    [Theory]
    [InlineData("niksms_outbox")]
    [InlineData("_outbox_2")]
    [InlineData("OutboxQueue")]
    public void ValidateRequiredIdentifier_AcceptsSafeNames(string name)
    {
        Assert.Equal(name, SqlIdentifierGuard.ValidateRequiredIdentifier(name, "tableName"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("1starts_with_digit")]
    [InlineData("niksms-outbox")]
    [InlineData("dbo.niksms_outbox")]
    [InlineData("tbl; DROP TABLE users;--")]
    [InlineData("[niksms_outbox]")]
    public void ValidateRequiredIdentifier_RejectsUnsafeOrInjectionNames(string? unsafeName)
    {
        Assert.Throws<ArgumentException>(() => SqlIdentifierGuard.ValidateRequiredIdentifier(unsafeName, "tableName"));
    }

    [Fact]
    public void ValidateOptionalSchema_HandlesNullBlankAndValid()
    {
        Assert.Null(SqlIdentifierGuard.ValidateOptionalSchema(null));
        Assert.Null(SqlIdentifierGuard.ValidateOptionalSchema("   "));
        Assert.Equal("dbo", SqlIdentifierGuard.ValidateOptionalSchema(" dbo "));
        Assert.Throws<ArgumentException>(() => SqlIdentifierGuard.ValidateOptionalSchema("dbo;drop"));
    }
}
