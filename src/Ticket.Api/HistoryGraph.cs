using System.Collections.Concurrent;
using System.Text.Json;
using GraphQL;
using GraphQL.SystemTextJson;
using GraphQL.Types;

public record HistoryRequest(string Query, JsonElement? Variables, string? OperationName);

public static class HistoryGraph
{
    public static void MapHistory(this WebApplication app, ConcurrentDictionary<Guid, Booking> bookings)
    {
        var root = new ObjectGraphType { Name = "Query" };
        root.Field<NonNullGraphType<ListGraphType<NonNullGraphType<BookingGraph>>>>("bookings")
            .Argument<NonNullGraphType<StringGraphType>>("userId")
            .Resolve(ctx =>
            {
                var user = ctx.GetArgument<string>("userId");
                if (string.IsNullOrWhiteSpace(user))
                    throw new ExecutionError("userId is required.");
                return bookings.Values.Where(b => b.UserId == user)
                    .OrderByDescending(b => b.CreatedAt);
            });

        var schema = new Schema { Query = root };
        schema.Initialize();
        app.Lifetime.ApplicationStopped.Register(schema.Dispose);
        var serializer = new GraphQLSerializer();
        var executor = new DocumentExecuter();
        app.MapPost("/graphql", async (HistoryRequest body, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(body.Query) ||
                body.Variables is { ValueKind: not JsonValueKind.Object })
                return Results.BadRequest(new { errors = new[] { new { message = "Invalid GraphQL request" } } });

            var result = await executor.ExecuteAsync(options =>
            {
                options.Schema = schema;
                options.Query = body.Query;
                options.OperationName = body.OperationName;
                if (body.Variables is JsonElement variables)
                    options.Variables = serializer.Deserialize<Inputs>(variables.GetRawText());
                options.CancellationToken = ct;
            });
            return Results.Text(serializer.Serialize(result), "application/json");
        });
    }
}

public sealed class BookingGraph : ObjectGraphType<Booking>
{
    public BookingGraph()
    {
        Name = "Booking";
        Field(b => b.Id);
        Field(b => b.UserId);
        Field(b => b.EventId);
        Field(b => b.Quantity);
        Field(b => b.TotalPrice);
        Field(b => b.Status);
        Field(b => b.CreatedAt);
        Field<EventGraph>("event").Resolve(ctx => ctx.Source.Event);
    }
}

public sealed class EventGraph : ObjectGraphType<Event>
{
    public EventGraph()
    {
        Name = "Event";
        Field(e => e.Id);
        Field(e => e.Name);
        Field(e => e.Location);
        Field(e => e.TicketPrice);
    }
}