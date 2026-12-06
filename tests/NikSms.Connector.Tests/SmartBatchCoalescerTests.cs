using NikSms.Connector.Core.Models;
using NikSms.Connector.Host.Workers.Batching;

namespace NikSms.Connector.Tests;

public sealed class SmartBatchCoalescerTests
{
    private readonly NikSmsSettings _settings = new()
    {
        DefaultSenderNumber = "",
        OmitSenderNumberWhenEmpty = true
    };

    [Fact]
    public void Coalesce_IsolatesInvalidRows_GroupsIdentical_AndDeduplicatesPtpMobiles()
    {
        var messages = new List<OutboxMessage>
        {
            new() { Id = 1, RecipientPhone = "02188776655", MessageText = "bad phone" },
            new() { Id = 2, RecipientPhone = "09120000001", MessageText = "   " },
            // 3 identical messages -> GroupBatch(3)
            new() { Id = 3, RecipientPhone = "09120000010", MessageText = "اطلاع‌رسانی تخفیف" },
            new() { Id = 4, RecipientPhone = "۰۹۱۲۰۰۰۰۰۱۱", MessageText = "اطلاع‌رسانی تخفیف" },
            new() { Id = 5, RecipientPhone = "+989120000012", MessageText = "اطلاع‌رسانی تخفیف" },
            // 3 distinct texts where 09120000020 appears TWICE -> must split into separate PTP/Single batches
            new() { Id = 6, RecipientPhone = "09120000020", MessageText = "کد سفارش A1" },
            new() { Id = 7, RecipientPhone = "09120000021", MessageText = "کد سفارش A2" },
            new() { Id = 8, RecipientPhone = "9120000020", MessageText = "یادآوری فاکتور A3" },
            // Separate sender number with single message -> SingleItem
            new() { Id = 9, RecipientPhone = "09120000030", MessageText = "پیام خط اختصاصی", SenderNumber = "50004001" }
        };

        var plan = SmartBatchCoalescer.Coalesce(messages, _settings, groupBatchSize: 50, ptpBatchSize: 20);

        Assert.Equal(2, plan.InvalidItems.Count);
        Assert.Single(plan.GroupBatches);
        Assert.Equal(3, plan.GroupBatches[0].Items.Count);
        Assert.Equal(["09120000010", "09120000011", "09120000012"], plan.GroupBatches[0].Items.Select(x => x.NormalizedPhone).ToArray());

        Assert.Single(plan.PtpBatches);
        Assert.Equal(2, plan.PtpBatches[0].Items.Count);
        Assert.Equal(2, plan.PtpBatches[0].Items.Select(x => x.NormalizedPhone).Distinct().Count());

        Assert.Equal(2, plan.SingleItems.Count);
        Assert.Contains(plan.SingleItems, s => s.Item.NormalizedPhone == "09120000020" && s.Item.Message.Id == 8);
        Assert.Contains(plan.SingleItems, s => s.Item.NormalizedPhone == "09120000030" && s.EffectiveSenderNumber == "50004001");
    }

    [Fact]
    public void Coalesce_ChunksLargeGroupAt50AndDemotesTailOf1()
    {
        var messages = Enumerable.Range(1, 51)
            .Select(i => new OutboxMessage
            {
                Id = i,
                RecipientPhone = $"0912000{i:0000}",
                MessageText = "متن گروهی یکسان"
            })
            .ToList();

        var plan = SmartBatchCoalescer.Coalesce(messages, _settings, groupBatchSize: 50, ptpBatchSize: 20);

        Assert.Single(plan.GroupBatches);
        Assert.Equal(50, plan.GroupBatches[0].Items.Count);
        Assert.Single(plan.SingleItems);
        Assert.Equal(51, plan.SingleItems[0].Item.Message.Id);
    }
}
