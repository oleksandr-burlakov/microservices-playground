using System.Diagnostics.Metrics;
using Order.API.Constants;

namespace Order.API.Services;

public interface IMetricService
{
    void RecordCreatedOrder(string productName);
}

public class MetricService : IMetricService
{
    private readonly Counter<long> _ordersCreated;
    public MetricService(IMeterFactory meterFactory)
    {
        var meter = meterFactory.Create(TelemetryConstants.ProjectMeterName, "1.0");
        _ordersCreated = meter.CreateCounter<long>("orders.created", description: "The number of orders created", unit: "{order}");
    }

    public void RecordCreatedOrder(string productName)
    {
        _ordersCreated.Add(1, new KeyValuePair<string, object?>("product_name", productName));
    }
}