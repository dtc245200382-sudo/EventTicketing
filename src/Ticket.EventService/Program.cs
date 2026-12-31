using Grpc.Core;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Ticket.Catalog;

var builder = WebApplication.CreateBuilder(args);
// HTTP/2 không TLS chỉ dùng cho demo trên máy cá nhân.
builder.WebHost.ConfigureKestrel(k =>
    k.ListenLocalhost(5105, o => o.Protocols = HttpProtocols.Http2));
builder.Services.AddGrpc();
var app = builder.Build();
app.MapGrpcService<CatalogService>();
app.Run();

public sealed class CatalogService : EventCatalog.EventCatalogBase
{
    // Danh mục chỉ đọc. Số vé còn lại do Ticket.Api quản lý.
    private static readonly EventInfo[] Events =
    [
        new() { Id = 1, Name = "Music Festival 2026", Location = "Hanoi",
                PriceVnd = 500000, Capacity = 100 },
        new() { Id = 2, Name = "Technology Conference", Location = "Ho Chi Minh City",
                PriceVnd = 300000, Capacity = 50 }
    ];

    public override Task<EventInfo> GetEvent(EventRequest request, ServerCallContext context)
    {
        var item = Events.FirstOrDefault(e => e.Id == request.Id)
            ?? throw new RpcException(new Status(StatusCode.NotFound, "Event not found."));
        return Task.FromResult(item);
    }

    public override async Task ListEvents(ListRequest request,
        IServerStreamWriter<EventInfo> stream, ServerCallContext context)
    {
        foreach (var item in Events)
            await stream.WriteAsync(item);
    }
}