using System.Diagnostics.Metrics;

namespace Forgebase.Infrastructure.BackgroundJobs;

internal static class EmailOutboxMetrics
{
    private static readonly Meter Meter = new("Forgebase.EmailOutbox");
    internal static readonly Counter<long> Delivered = Meter.CreateCounter<long>("email_outbox.delivered");
    internal static readonly Counter<long> Failed = Meter.CreateCounter<long>("email_outbox.failed");
    internal static readonly Histogram<double> DeliveryLag = Meter.CreateHistogram<double>("email_outbox.delivery_lag", "s");
}
