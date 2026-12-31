using System.Net.Http.Json;
using Microsoft.AspNetCore.SignalR.Client;
using System.Text.Json;

var apiBaseUrl = args.Length > 0
    ? args[0].TrimEnd('/')
    : "http://localhost:5007";

using var http = new HttpClient
{
    BaseAddress = new Uri(apiBaseUrl)
};

var jsonOptions = new JsonSerializerOptions
{
    WriteIndented = true
};


// 1. Lấy danh sách sự kiện
Console.WriteLine("=== EVENT LIST ===");

var events = await http.GetFromJsonAsync<List<EventDto>>(
    "/events"
);

if (events == null || events.Count == 0)
{
    Console.WriteLine("No events available.");
    return;
}

foreach (var ev in events)
{
    Console.WriteLine(
        $"{ev.Id}. {ev.Name} | {ev.Location} | " +
        $"{ev.TicketPrice:N0} VND | " +
        $"Available: {ev.AvailableTickets}"
    );
}


// 2. Tạo booking
Console.WriteLine("\n=== CREATE BOOKING ===");

var request = new CreateBookingRequest(
    "SV001",
    events[0].Id,
    2
);

using var response = await http.PostAsJsonAsync(
    "/bookings",
    request
);

if (!response.IsSuccessStatusCode)
{
    Console.WriteLine(
        $"Booking failed: {(int)response.StatusCode}"
    );

    Console.WriteLine(
        await response.Content.ReadAsStringAsync()
    );

    return;
}

var booking = await response.Content
    .ReadFromJsonAsync<BookingDto>();

if (booking == null)
{
    Console.WriteLine("Cannot read booking response.");
    return;
}

Console.WriteLine(
    JsonSerializer.Serialize(booking, jsonOptions)
);


// 3. Kết nối SignalR
Console.WriteLine("\n=== SIGNALR CONNECTION ===");

await using var connection = new HubConnectionBuilder()
    .WithUrl($"{apiBaseUrl}/hubs/bookings")
    .WithAutomaticReconnect()
    .Build();

connection.On<BookingStatusMessage>(
    "BookingStatusChanged",
    updated =>
    {
        Console.WriteLine(
            $"\n[REALTIME] Booking: {updated.BookingId}"
        );

        Console.WriteLine(
            $"Status: {updated.Status}"
        );

        Console.WriteLine(
            $"Updated: {updated.UpdatedAt:HH:mm:ss}"
        );
    }
);

await connection.StartAsync();

await connection.InvokeAsync(
    "WatchBooking",
    booking.Id
);

Console.WriteLine("Watching booking status...");


// 4. Theo dõi trạng thái qua REST API
Console.WriteLine("\n=== BOOKING DETAILS ===");

for (int i = 0; i < 6; i++)
{
    var latest = await http.GetFromJsonAsync<BookingDto>(
        $"/bookings/{booking.Id}"
    );

    if (latest != null)
    {
        Console.WriteLine(
            $"Booking: {latest.Id} | Status: {latest.Status}"
        );

        if (latest.Status == "Confirmed")
            break;
    }

    await Task.Delay(1000);
}

// 5. Chương 4: chỉ lấy các trường cần cho lịch sử.
Console.WriteLine("\n=== GRAPHQL BOOKING HISTORY ===");
using var history = await http.PostAsJsonAsync("/graphql", new
{
    query = """
        query History($userId: String!) {
          bookings(userId: $userId) {
            id quantity totalPrice status
            event { name location ticketPrice }
          }
        }
        """,
    variables = new { userId = booking.UserId }
});
history.EnsureSuccessStatusCode();
var result = await history.Content.ReadFromJsonAsync<JsonElement>();
Console.WriteLine(JsonSerializer.Serialize(result, jsonOptions));
if (result.TryGetProperty("errors", out _))
    Environment.ExitCode = 1;

Console.WriteLine("\nPress Enter to exit.");
Console.ReadLine();


// DTOs
public record EventDto(
    int Id,
    string Name,
    string Location,
    decimal TicketPrice,
    int AvailableTickets
);

public record BookingDto(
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