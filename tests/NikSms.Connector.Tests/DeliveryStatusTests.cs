using NikSms.Connector.Core.Enums;

namespace NikSms.Connector.Tests;

public sealed class DeliveryStatusTests
{
    [Fact]
    public void Resolve_SentStatusIsTerminalAndDelivered()
    {
        var info = NikSmsDeliveryStatusInfo.Resolve((byte)NikSmsDeliveryStatus.Sent);

        Assert.True(info.IsTerminal);
        Assert.True(info.IsDelivered);
        Assert.False(string.IsNullOrWhiteSpace(info.GetDescription("fa")));
        Assert.False(string.IsNullOrWhiteSpace(info.GetDescription("en")));
    }

    [Theory]
    [InlineData((byte)NikSmsDeliveryStatus.NotFound)]
    [InlineData((byte)NikSmsDeliveryStatus.DoNotSend)]
    [InlineData((byte)NikSmsDeliveryStatus.InQueue)]
    [InlineData((byte)NikSmsDeliveryStatus.WaitingForDeliveryBeforeSend)]
    [InlineData((byte)NikSmsDeliveryStatus.Unknown)]
    public void Resolve_PendingStatusesAreNonTerminal(byte code)
    {
        var info = NikSmsDeliveryStatusInfo.Resolve(code);

        Assert.False(info.IsTerminal);
        Assert.False(info.IsDelivered);
    }

    [Theory]
    [InlineData((byte)NikSmsDeliveryStatus.InsufficientCredit)]
    [InlineData((byte)NikSmsDeliveryStatus.NotDeliverdBlackList)]
    [InlineData((byte)NikSmsDeliveryStatus.NotDeliveredUnknownNumber)]
    [InlineData((byte)NikSmsDeliveryStatus.NotDeliverForbiddenTime)]
    public void Resolve_FailureStatusesAreTerminalAndNotDelivered(byte code)
    {
        var info = NikSmsDeliveryStatusInfo.Resolve(code);

        Assert.True(info.IsTerminal);
        Assert.False(info.IsDelivered);
    }

    [Fact]
    public void Resolve_UnknownFutureCodeHandledSafely()
    {
        var info = NikSmsDeliveryStatusInfo.Resolve(250);

        Assert.False(info.IsTerminal);
        Assert.False(info.IsDelivered);
        Assert.Contains("250", info.GetDescription("fa"));
        Assert.Contains("250", info.GetDescription("en"));
    }
}
