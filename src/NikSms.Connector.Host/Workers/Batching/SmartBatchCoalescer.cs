using NikSms.Connector.Core.Models;
using NikSms.Connector.NikSmsClient.Validation;

namespace NikSms.Connector.Host.Workers.Batching;

public sealed record ValidatedOutboxItem(
    OutboxMessage Message,
    string NormalizedPhone,
    string? EffectiveSenderNumber,
    string MessageId);

public sealed record InvalidOutboxItem(
    OutboxMessage Message,
    string ErrorCode,
    string ErrorMessage);

public sealed record GroupBatch(
    string? EffectiveSenderNumber,
    string MessageText,
    IReadOnlyList<ValidatedOutboxItem> Items);

public sealed record PtpBatch(
    string? EffectiveSenderNumber,
    IReadOnlyList<ValidatedOutboxItem> Items);

public sealed record SingleItem(
    string? EffectiveSenderNumber,
    ValidatedOutboxItem Item);

public sealed record CoalescedSendPlan(
    IReadOnlyList<InvalidOutboxItem> InvalidItems,
    IReadOnlyList<GroupBatch> GroupBatches,
    IReadOnlyList<PtpBatch> PtpBatches,
    IReadOnlyList<SingleItem> SingleItems);

/// <summary>
/// Pre-validates claimed rows locally and groups valid rows into optimal Group (50),
/// duplicate-free PTP (20), and Single NikSms requests.
/// </summary>
public static class SmartBatchCoalescer
{
    public static CoalescedSendPlan Coalesce(
        IEnumerable<OutboxMessage> rows,
        NikSmsSettings nikSmsSettings,
        int groupBatchSize = 90,
        int ptpBatchSize = 20)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(nikSmsSettings);

        var maxGroup = Math.Max(2, groupBatchSize);
        var maxPtp = Math.Max(2, ptpBatchSize);

        var invalid = new List<InvalidOutboxItem>();
        var valid = new List<ValidatedOutboxItem>();

        foreach (var row in rows)
        {
            if (string.IsNullOrWhiteSpace(row.MessageText))
            {
                invalid.Add(new InvalidOutboxItem(row, "EMPTY_MESSAGE", "Message body is empty."));
                continue;
            }

            if (!PhoneNumberValidator.TryNormalizeIranMobile(row.RecipientPhone, out var normalizedPhone))
            {
                invalid.Add(new InvalidOutboxItem(row, "INVALID_PHONE", $"Invalid Iranian mobile number: '{row.RecipientPhone}'."));
                continue;
            }

            var messageId = string.IsNullOrWhiteSpace(row.NikSmsMessageId)
                ? Guid.NewGuid().ToString("D")
                : row.NikSmsMessageId;

            var sender = SenderNumberResolver.Resolve(row.SenderNumber, nikSmsSettings);
            valid.Add(new ValidatedOutboxItem(row, normalizedPhone, sender, messageId));
        }

        var groupBatches = new List<GroupBatch>();
        var ptpPool = new List<ValidatedOutboxItem>();

        foreach (var sameTextBucket in valid.GroupBy(v => (HasSender: v.EffectiveSenderNumber is not null, Sender: v.EffectiveSenderNumber ?? string.Empty, v.Message.MessageText)))
        {
            var list = sameTextBucket.ToList();
            if (list.Count == 1)
            {
                ptpPool.Add(list[0]);
                continue;
            }

            foreach (var chunk in list.Chunk(maxGroup))
            {
                if (chunk.Length == 1)
                {
                    ptpPool.Add(chunk[0]);
                }
                else
                {
                    groupBatches.Add(new GroupBatch(chunk[0].EffectiveSenderNumber, chunk[0].Message.MessageText, chunk));
                }
            }
        }

        var ptpBatches = new List<PtpBatch>();
        var singleItems = new List<SingleItem>();

        foreach (var sameSenderBucket in ptpPool.GroupBy(v => (HasSender: v.EffectiveSenderNumber is not null, Sender: v.EffectiveSenderNumber ?? string.Empty)))
        {
            var openBatches = new List<(List<ValidatedOutboxItem> Items, HashSet<string> Phones)>();

            foreach (var item in sameSenderBucket)
            {
                var placed = false;
                foreach (var batch in openBatches)
                {
                    if (batch.Items.Count < maxPtp && batch.Phones.Add(item.NormalizedPhone))
                    {
                        batch.Items.Add(item);
                        placed = true;
                        break;
                    }
                }

                if (!placed)
                {
                    var items = new List<ValidatedOutboxItem> { item };
                    var phones = new HashSet<string>(StringComparer.Ordinal) { item.NormalizedPhone };
                    openBatches.Add((items, phones));
                }
            }

            foreach (var batch in openBatches)
            {
                if (batch.Items.Count >= 2)
                {
                    ptpBatches.Add(new PtpBatch(batch.Items[0].EffectiveSenderNumber, batch.Items));
                }
                else
                {
                    singleItems.Add(new SingleItem(batch.Items[0].EffectiveSenderNumber, batch.Items[0]));
                }
            }
        }

        return new CoalescedSendPlan(invalid, groupBatches, ptpBatches, singleItems);
    }
}
