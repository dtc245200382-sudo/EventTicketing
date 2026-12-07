using System.Collections.Concurrent;
using Microsoft.AspNetCore.SignalR;

public sealed class BookingHub(
    ConcurrentDictionary<Guid, Booking> bookings) : Hub
{
    public async Task WatchBooking(Guid bookingId)
    {
        // Kiểm tra booking có tồn tại không
        if (!bookings.ContainsKey(bookingId))
        {
            throw new HubException(
                "Không tìm thấy yêu cầu đặt vé."
            );
        }

        // Tham gia group theo booking ID
        await Groups.AddToGroupAsync(
            Context.ConnectionId,
            GroupName(bookingId)
        );
    }

    internal static string GroupName(Guid bookingId)
    {
        return $"booking:{bookingId:D}";
    }
}