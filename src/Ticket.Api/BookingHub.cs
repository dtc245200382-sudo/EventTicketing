using Microsoft.AspNetCore.SignalR;

public sealed class BookingHub(
    Store bookings
) : Hub
{
    public async Task WatchBooking(Guid bookingId)
    {
        // Kiểm tra booking trong SQLite
        if (bookings.Find(bookingId) is null)
        {
            throw new HubException(
                "Không tìm thấy yêu cầu đặt vé."
            );
        }

        // Tham gia nhóm SignalR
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