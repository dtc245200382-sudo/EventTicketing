using Microsoft.AspNetCore.SignalR;
using System.Collections.Concurrent;

var builder = WebApplication.CreateBuilder(args);

// Kho dữ liệu sự kiện
var events = new ConcurrentDictionary<int, Event>();

events.TryAdd(1, new Event(
    1, "Music Festival 2026",
    "Hanoi", 500000, 100));

events.TryAdd(2, new Event(
    2, "Technology Conference",
    "Ho Chi Minh City", 300000, 50));

// Kho dữ liệu booking
var bookings = new ConcurrentDictionary<Guid, Booking>();

// Đăng ký kho booking để BookingHub sử dụng
builder.Services.AddSingleton(bookings);

// SignalR
builder.Services.AddSignalR();

var app = builder.Build();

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
        "/hubs/bookings"
    }
}));

// GET: Danh sách sự kiện
app.MapGet("/events", () =>
{
    return Results.Ok(events.Values);
});

// GET: Chi tiết sự kiện
app.MapGet("/events/{id:int}", (int id) =>
{
    return events.TryGetValue(id, out var ev)
        ? Results.Ok(ev)
        : Results.NotFound(new
        {
            message = "Event not found."
        });
});

// POST: Tạo booking
app.MapPost("/bookings", async (
    CreateBookingRequest request,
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

    if (!events.TryGetValue(request.EventId, out var ev))
    {
        return Results.NotFound(new
        {
            message = "Event not found."
        });
    }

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
            request.Quantity * ev.TicketPrice,
            "Pending",
            DateTime.UtcNow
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


// Models
public class Event
{
    public int Id { get; set; }
    public string Name { get; set; }
    public string Location { get; set; }
    public decimal TicketPrice { get; set; }
    public int AvailableTickets { get; set; }

    public Event(
        int id,
        string name,
        string location,
        decimal ticketPrice,
        int availableTickets)
    {
        Id = id;
        Name = name;
        Location = location;
        TicketPrice = ticketPrice;
        AvailableTickets = availableTickets;
    }
}

public record Booking(
    Guid Id,
    string UserId,
    int EventId,
    int Quantity,
    decimal TotalPrice,
    string Status,
    DateTime CreatedAt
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