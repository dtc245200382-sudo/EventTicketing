using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using System.Text.Json;

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddHostedService<BookingWorker>();
await builder.Build().RunAsync();

class BookingWorker : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        var db = new Store();
        await using var connection = await new ConnectionFactory().CreateConnectionAsync(ct);
        await using var channel = await connection.CreateChannelAsync(new CreateChannelOptions(true, true), ct);
        await Bus.Declare(channel);
        await channel.BasicQosAsync(0, 1, false, ct);
        var consumer = new AsyncEventingBasicConsumer(channel);
        consumer.ReceivedAsync += async (_, ea) =>
        {
            try
            {
                var job = JsonSerializer.Deserialize<Job>(ea.Body.Span) ?? throw new JsonException();
                await Task.Delay(800, ct); // Để quan sát SignalR trong bài demo.
                var status = db.Confirm(job.BookingId);
                Console.WriteLine($"Worker {Environment.ProcessId}: {job.BookingId} {status} priority={job.Priority}");
                // Chương 7: phát kết quả trước khi ACK công việc.
                var result = new Result(job.BookingId, status, DateTime.UtcNow);
                await channel.BasicPublishAsync(Bus.Events, "booking." + status.ToLowerInvariant(),
                    true, new BasicProperties { Persistent = true },
                    JsonSerializer.SerializeToUtf8Bytes(result), ct);
                await channel.BasicAckAsync(ea.DeliveryTag, false, ct);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                Console.Error.WriteLine(ex.Message);
                bool invalid = ex is JsonException or InvalidDataException;
                if (!invalid) await Task.Delay(1000, ct);
                await channel.BasicNackAsync(ea.DeliveryTag, false, !invalid, ct);
            }
        };
        await channel.BasicConsumeAsync(Bus.Requests, false, consumer, ct);
        Console.WriteLine("Đang chờ đơn...");
        await Task.Delay(Timeout.Infinite, ct);
    }
}