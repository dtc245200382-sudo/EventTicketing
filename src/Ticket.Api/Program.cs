using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using System.Text.Json;
using Grpc.Core;
using Ticket.Catalog;

using Microsoft.AspNetCore.SignalR;


var builder = WebApplication.CreateBuilder(args);

builder.Services.AddGrpcClient<EventCatalog.EventCatalogClient>(options =>
    options.Address = new Uri("http://localhost:5105"));

var bookings = new Store();
builder.Services.AddSingleton(bookings);
builder.Services.AddSignalR();
await using var rabbit = await new ConnectionFactory().CreateConnectionAsync();
Event Snapshot(EventInfo item) => new(item.Id, item.Name, item.Location, item.PriceVnd,
    bookings.Remaining(item.Id, item.Capacity));

var app = builder.Build();
app.MapHistory(bookings);

// Chương 7: subscriber nhận cả hai loại kết quả và thông báo đúng nhóm.
await using var sub = await rabbit.CreateChannelAsync();
await Bus.Declare(sub);
var hub = app.Services.GetRequiredService<IHubContext<BookingHub>>();
var consumer = new AsyncEventingBasicConsumer(sub);
consumer.ReceivedAsync += async (_, ea) =>
{
    try
    {
        var result = JsonSerializer.Deserialize<Result>(ea.Body.Span) ?? throw new JsonException();
        await hub.Clients.Group(BookingHub.GroupName(result.BookingId))
            .SendAsync("BookingStatusChanged", result);
        Console.WriteLine($"SignalR {result.BookingId}: {result.Status}");
        await sub.BasicAckAsync(ea.DeliveryTag, false);
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine(ex.Message);
        await sub.BasicNackAsync(ea.DeliveryTag, false, ex is not JsonException);
    }
};
await sub.BasicConsumeAsync(Bus.Notifications, false, consumer);
app.Use(async (context, next) =>
{
    try { await next(); }
    catch (RpcException ex) when (!context.Response.HasStarted)
    {
        context.Response.StatusCode = ex.StatusCode switch
        {
            StatusCode.NotFound => 404,
            StatusCode.DeadlineExceeded => 504,
            _ => 503
        };
        await context.Response.WriteAsJsonAsync(new
        {
            message = context.Response.StatusCode == 404
                ? "Event not found." : "Event service unavailable."
        });
    }
});

// GET: Trang chủ
app.MapGet("/", () => Results.Ok(new
{
    service = "EventTicketing API",
    status = "Running",
    endpoints = new[]
    {
        "/events",
        "/events/{id}",
        "/bookings",
        "/bookings/{id}",
        "/users/{userId}/bookings",
        "/hubs/bookings",
        "/graphql"
    }
}));

// GET: Danh sách sự kiện
app.MapGet("/events", async (EventCatalog.EventCatalogClient catalog, CancellationToken ct) =>
{
    using var call = catalog.ListEvents(new ListRequest(),
        deadline: DateTime.UtcNow.AddSeconds(3), cancellationToken: ct);
    var result = new List<Event>();
    await foreach (var item in call.ResponseStream.ReadAllAsync(ct))
        result.Add(Snapshot(item));
    return result;
});

app.MapGet("/events/{id:int}", async (int id, EventCatalog.EventCatalogClient catalog,
    CancellationToken ct) =>
{
    var item = await GetEventAsync(catalog, id, ct);
    return Snapshot(item);
});

// Chương 6: tạo đơn rồi gửi công việc cho một Worker.
app.MapPost("/bookings", async (CreateBookingRequest request,
    EventCatalog.EventCatalogClient catalog, CancellationToken ct) =>
{
    if (string.IsNullOrWhiteSpace(request.UserId) || request.Quantity <= 0)
        return Results.BadRequest(new { message = "Kiểm tra người đặt và số vé." });
    var item = await GetEventAsync(catalog, request.EventId, ct);
    if (!rabbit.IsOpen) return Results.StatusCode(503);
    var booking = bookings.Create(request.UserId.Trim(),
        new Event(item.Id, item.Name, item.Location, item.PriceVnd, item.Capacity), request.Quantity);
    try
    {
        await using var ch = await rabbit.CreateChannelAsync(new CreateChannelOptions(true, true), ct);
        var job = new Job(booking.Id, request.Priority);
        await ch.BasicPublishAsync("", Bus.Requests, true, new BasicProperties { Persistent = true },
            JsonSerializer.SerializeToUtf8Bytes(job), ct);
        return Results.Accepted($"/bookings/{booking.Id}", booking);
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine(ex.Message);
        return Results.Json(new { booking.Id, message = "Chưa xác minh được việc gửi. Tra cứu lại mã đơn." }, statusCode: 503);
    }
});

app.MapGet("/bookings/{id:guid}", (Guid id) =>
    bookings.Find(id) is Booking b ? Results.Ok(b) : Results.NotFound());
app.MapGet("/users/{userId}/bookings", (string userId) => bookings.History(userId));

app.MapHub<BookingHub>("/hubs/bookings");
app.Run();

static async Task<EventInfo> GetEventAsync(EventCatalog.EventCatalogClient catalog,
    int id, CancellationToken ct) =>
    await catalog.GetEventAsync(new EventRequest { Id = id },
        deadline: DateTime.UtcNow.AddSeconds(3), cancellationToken: ct);

public record CreateBookingRequest(string UserId, int EventId, int Quantity, int Priority = 0);