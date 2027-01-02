using RabbitMQ.Client;
using System.Text.Json.Serialization;

public record Event(int Id, string Name, string Location, decimal TicketPrice, int AvailableTickets);
public record Booking(Guid Id, string UserId, int EventId, int Quantity, decimal TotalPrice,
    string Status, DateTime CreatedAt, [property: JsonIgnore] Event Event, string? Reason = null);
public record Job(Guid BookingId, int Priority);

public static class Bus
{
    // Một queue chia việc cho các Worker, hai queue nhận bản sao kết quả.
    public const string Statistics = "ticket67.statistics";
    public static async Task Declare(IChannel channel)
    {
        await channel.QueueDeclareAsync(Requests, true, false, false);
        await channel.ExchangeDeclareAsync(Events, ExchangeType.Topic, true, false);
        foreach (var queue in new[] { Notifications, Statistics })
        {
            await channel.QueueDeclareAsync(queue, true, false, false);
            await channel.QueueBindAsync(queue, Events, "booking.*");
        }
    }

    public const string Requests = "ticket67.requests";
    public const string Events = "ticket67.events";
    public const string Notifications = "ticket67.notifications";
}
public record Result(Guid BookingId, string Status, DateTime UpdatedAt);