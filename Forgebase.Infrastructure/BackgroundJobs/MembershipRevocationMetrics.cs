using System.Diagnostics.Metrics;

namespace Forgebase.Infrastructure.BackgroundJobs;

internal static class MembershipRevocationMetrics
{
    private static readonly Meter Meter = new("Forgebase.MembershipOutbox");
    internal static readonly Counter<long> Delivered = Meter.CreateCounter<long>("membership_outbox.delivered");
    internal static readonly Counter<long> Failed = Meter.CreateCounter<long>("membership_outbox.failed");
    internal static readonly Histogram<double> DeliveryLag = Meter.CreateHistogram<double>("membership_outbox.delivery_lag", "s");
}
