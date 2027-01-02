using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using System.Text.Json;

// Chương 7: đếm đơn theo kết quả trong phiên chạy hiện tại.
await using var connection = await new ConnectionFactory().CreateConnectionAsync();
await using var channel = await connection.CreateChannelAsync();
await Bus.Declare(channel);
await channel.BasicQosAsync(0, 1, false);
var seen = new HashSet<Guid>();
int confirmed = 0, rejected = 0;
var consumer = new AsyncEventingBasicConsumer(channel);
consumer.ReceivedAsync += async (_, ea) =>
{
    try
    {
        var result = JsonSerializer.Deserialize<Result>(ea.Body.Span) ?? throw new JsonException();
        if (result.Status is not ("Confirmed" or "Rejected")) throw new JsonException();
        if (seen.Add(result.BookingId))
        {
            if (result.Status == "Confirmed") confirmed++;
            else rejected++;
            Console.WriteLine($"{result.BookingId} {result.Status} | Confirmed={confirmed} Rejected={rejected}");
        }
        await channel.BasicAckAsync(ea.DeliveryTag, false);
    }
    catch (JsonException)
    {
        await channel.BasicRejectAsync(ea.DeliveryTag, false);
    }
};
await channel.BasicConsumeAsync(Bus.Statistics, false, consumer);
Console.WriteLine("Đang nhận kết quả đặt vé. Dùng Ctrl+C để dừng.");
using var stop = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; stop.Cancel(); };
try { await Task.Delay(Timeout.Infinite, stop.Token); }
catch (OperationCanceledException) { }