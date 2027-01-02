using Microsoft.Data.Sqlite;

public sealed class Store
{
    private readonly string connection;
    public Store()
    {
        var folder = Environment.GetEnvironmentVariable("TICKET_DATA") ??
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "EventTicketing-Lab67");
        Directory.CreateDirectory(folder);
        connection = new SqliteConnectionStringBuilder
        {
            DataSource = Path.GetFullPath(Path.Combine(folder, "tickets.db")),
            DefaultTimeout = 10
        }.ToString();
        using var db = Open();
        Run(db, null, """
            PRAGMA journal_mode=WAL;
            CREATE TABLE IF NOT EXISTS Stock(id INTEGER PRIMARY KEY, leftCount INTEGER NOT NULL CHECK(leftCount>=0));
            CREATE TABLE IF NOT EXISTS Bookings(
              id TEXT PRIMARY KEY, user TEXT NOT NULL,  eventId INTEGER,
              quantity INTEGER, price INTEGER, name TEXT, location TEXT, created TEXT, status TEXT, reason TEXT);
            """);
    }

    SqliteConnection Open()
    {
        var db = new SqliteConnection(connection);
        db.Open();
        return db;
    }

    static SqliteCommand Command(SqliteConnection db, SqliteTransaction? tx, string sql, params object?[] values)
    {
        var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        for (int i = 0; i < values.Length; i++) cmd.Parameters.AddWithValue("$" + i, values[i] ?? DBNull.Value);
        return cmd;
    }

    static int Run(SqliteConnection db, SqliteTransaction? tx, string sql, params object?[] values)
    {
        using var cmd = Command(db, tx, sql, values);
        return cmd.ExecuteNonQuery();
    }

    public int Remaining(int id, int capacity)
    {
        using var db = Open();
        using var cmd = Command(db, null, "SELECT leftCount FROM Stock WHERE id=$0", id);
        return Convert.ToInt32(cmd.ExecuteScalar() ?? capacity);
    }

    static List<Booking> Read(SqliteConnection db, SqliteTransaction? tx, string filter, params object[] values)
    {
        // filter chỉ nhận các biểu thức cố định trong lớp này.
        using var cmd = Command(db, tx, """
            SELECT b.id,user,eventId,quantity,price,name,location,created,status,reason,leftCount
            FROM Bookings b JOIN Stock s ON b.eventId=s.id WHERE
            """ + " " + filter + " ORDER BY created DESC", values);
        using var r = cmd.ExecuteReader();
        var rows = new List<Booking>();
        while (r.Read())
        {
            var ev = new Event(r.GetInt32(2), r.GetString(5), r.GetString(6), r.GetInt64(4), r.GetInt32(10));
            rows.Add(new Booking(r.GetGuid(0), r.GetString(1), ev.Id, r.GetInt32(3), r.GetInt32(3) * ev.TicketPrice,
                r.GetString(8), DateTime.SpecifyKind(r.GetDateTime(7), DateTimeKind.Utc), ev,
                r.IsDBNull(9) ? null : r.GetString(9)));
        }
        return rows;
    }

    public Booking? Find(Guid id)
    {
        using var db = Open();
        return Read(db, null, "b.id=$0", id).SingleOrDefault();
    }

    public List<Booking> History(string user)
    {
        using var db = Open();
        return Read(db, null, "user=$0", user);
    }

    public Booking Create(string user, Event ev, int quantity)
    {
        using var db = Open();
        using var tx = db.BeginTransaction();
        Run(db, tx, "INSERT OR IGNORE INTO Stock VALUES($0,$1)", ev.Id, ev.AvailableTickets);
        var b = new Booking(Guid.NewGuid(), user, ev.Id, quantity,
            quantity * ev.TicketPrice, "Pending", DateTime.UtcNow, ev);
        Run(db, tx, "INSERT INTO Bookings VALUES($0,$1,$2,$3,$4,$5,$6,$7,'Pending',NULL)",
            b.Id, user, ev.Id, quantity, (long)ev.TicketPrice, ev.Name, ev.Location, b.CreatedAt);
        tx.Commit();
        return b;
    }

    public string Confirm(Guid id)
    {
        using var db = Open();
        using var tx = db.BeginTransaction(deferred: false);
        var b = Read(db, tx, "b.id=$0", id).SingleOrDefault()
            ?? throw new InvalidDataException("Không tìm thấy đơn");
        // Nếu RabbitMQ giao lại, giữ kết quả cũ và không trừ thêm vé.
        if (b.Status != "Pending") return b.Status;
        var ok = Run(db, tx, "UPDATE Stock SET leftCount=leftCount-$0 WHERE id=$1 AND leftCount >= $0",
            b.Quantity, b.EventId) == 1;
        var status = ok ? "Confirmed" : "Rejected";
        Run(db, tx, "UPDATE Bookings SET status=$0,reason=$1 WHERE id=$2",
            status, ok ? null : "Không đủ vé", id);
        tx.Commit();
        return status;
    }
}