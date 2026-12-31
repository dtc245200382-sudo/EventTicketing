using Grpc.Core;
using Ticket.Catalog;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.SignalR;
using System.Collections.Concurrent;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddGrpcClient<EventCatalog.EventCatalogClient>(options =>
    options.Address = new Uri("http://localhost:5105"));

// Một API giữ tồn kho. Chỉ khởi tạo một lần cho mỗi mã sự kiện.
var inventory = new ConcurrentDictionary<int, Stock>();
Stock StockOf(EventInfo e) => inventory.GetOrAdd(e.Id, _ => new Stock(e.Capacity));

// Kho dữ liệu booking
var bookings = new ConcurrentDictionary<Guid, Booking>();

// Đăng ký kho booking để BookingHub sử dụng
builder.Services.AddSingleton(bookings);

// SignalR
builder.Services.AddSignalR();

var app = builder.Build();
app.MapHistory(bookings);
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
        await context.Response.WriteAsJsonAsync(new {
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
        result.Add(StockOf(item).Snapshot(item));
    return result;
});

app.MapGet("/events/{id:int}", async (int id, EventCatalog.EventCatalogClient catalog,
    CancellationToken ct) =>
{
    var item = await GetEventAsync(catalog, id, ct);
    return StockOf(item).Snapshot(item);
});

// POST: Tạo booking
app.MapPost("/bookings", async (
    CreateBookingRequest request,
    EventCatalog.EventCatalogClient catalog, CancellationToken ct,
    IHubContext<BookingHub> hub) =>
{
    if (string.IsNullOrWhiteSpace(request.UserId))
    {
        return Results.BadRequest(new
        {
            message = "UserId is required."
        });
    }

    if (request.Quantity <= 0)
    {
        return Results.BadRequest(new
        {
            message = "Quantity must be greater than 0."
        });
    }

    // Chốt giá từ gRPC trước khi khóa tồn kho.
    var item = await GetEventAsync(catalog, request.EventId, ct);
    var ev = StockOf(item);

    Booking booking;

    // Khóa theo từng sự kiện để tránh bán vượt tồn kho
    lock (ev)
    {
        if (ev.AvailableTickets < request.Quantity)
        {
            return Results.BadRequest(new
            {
                message = "Not enough tickets available."
            });
        }

        // Trừ số vé còn lại
        ev.AvailableTickets -= request.Quantity;

        // Tạo booking
        booking = new Booking(
            Guid.NewGuid(),
            request.UserId,
            request.EventId,
            request.Quantity,
            request.Quantity * (decimal)item.PriceVnd,
            "Pending",
            DateTime.UtcNow,
            ev.Snapshot(item)
        );

        bookings.TryAdd(booking.Id, booking);
    }

    // Xử lý booking bất đồng bộ
    _ = ProcessBookingAsync(
        booking.Id,
        bookings,
        hub
    );

    return Results.Created(
        $"/bookings/{booking.Id}",
        booking
    );
});

// GET: Chi tiết booking
app.MapGet("/bookings/{id:guid}", (Guid id) =>
{
    return bookings.TryGetValue(id, out var booking)
        ? Results.Ok(booking)
        : Results.NotFound(new
        {
            message = "Booking not found."
        });
});

// GET: Booking của người dùng
app.MapGet("/users/{userId}/bookings", (string userId) =>
{
    var result = bookings.Values
        .Where(b => b.UserId == userId)
        .ToArray();

    return Results.Ok(result);
});

// SignalR Hub
app.MapHub<BookingHub>("/hubs/bookings");

app.Run();


// Xử lý booking bất đồng bộ
static async Task ProcessBookingAsync(
    Guid bookingId,
    ConcurrentDictionary<Guid, Booking> bookings,
    IHubContext<BookingHub> hub)
{
    // Cho Client thời gian kết nối SignalR
    await Task.Delay(500);

    await UpdateStatusAsync(
        bookingId,
        "Processing",
        bookings,
        hub
    );

    await Task.Delay(2000);

    await UpdateStatusAsync(
        bookingId,
        "Confirmed",
        bookings,
        hub
    );
}


// Cập nhật trạng thái booking
static async Task UpdateStatusAsync(
    Guid bookingId,
    string status,
    ConcurrentDictionary<Guid, Booking> bookings,
    IHubContext<BookingHub> hub)
{
    if (!bookings.TryGetValue(bookingId, out var booking))
        return;

    var updated = booking with
    {
        Status = status
    };

    bookings[bookingId] = updated;

    // Gửi thông báo đến Client đang theo dõi booking
    await hub.Clients
        .Group(BookingHub.GroupName(bookingId))
        .SendAsync(
            "BookingStatusChanged",
            new BookingStatusMessage(
                bookingId,
                status,
                DateTime.UtcNow
            )
        );
}


static async Task<EventInfo> GetEventAsync(EventCatalog.EventCatalogClient catalog,
    int id, CancellationToken ct) =>
    await catalog.GetEventAsync(new EventRequest { Id = id },
        deadline: DateTime.UtcNow.AddSeconds(3), cancellationToken: ct);

public sealed class Stock(int capacity)
{
    public int AvailableTickets = capacity;
    public Event Snapshot(EventInfo item)
    {
        lock (this)
            return new Event(item.Id, item.Name, item.Location, item.PriceVnd, AvailableTickets);
    }
}

public record Event(int Id, string Name, string Location, decimal TicketPrice, int AvailableTickets);

public record Booking(
    Guid Id,
    string UserId,
    int EventId,
    int Quantity,
    decimal TotalPrice,
    string Status,
    DateTime CreatedAt,
    [property: JsonIgnore] Event Event
);

public record CreateBookingRequest(
    string UserId,
    int EventId,
    int Quantity
);

public record BookingStatusMessage(
    Guid BookingId,
    string Status,
    DateTime UpdatedAt
);