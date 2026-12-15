using System.Net.Http.Json;
using System.Text.Json;
using Dapper;
using Microsoft.Extensions.DependencyInjection;
using Rezerwo.Api.Infrastructure;

namespace Rezerwo.Api.Tests;

// Finance week (OpenWiki week-policy, finance-week): office-local Monday 06:00 inclusive
// to the next Monday 06:00 exclusive. Seeded rooms: 1-5 Warsaw (6 inactive), 7-9 Lisbon.
[TestFixture]
public sealed class WeeklyRoomCountTests
{
    private const int Wisla = 1;
    private const int Odra = 2;
    private const int Tejo = 7;

    [Test]
    public async Task List_mid_week_counts_start_boundary_and_excludes_end_boundary_per_office()
    {
        // Warsaw week 2026-11-23T05:00Z .. 2026-11-30T05:00Z; Lisbon 06:00Z .. 06:00Z.
        using var app = CreateApp("2026-11-25T12:00:00Z");
        await Book(app, Wisla, "2026-11-23T05:00:00Z"); // Monday 06:00 Warsaw: start, counted
        await Book(app, Wisla, "2026-11-23T04:59:00Z"); // Monday 05:59 Warsaw: previous week
        await Book(app, Wisla, "2026-11-30T04:59:00Z"); // next Monday 05:59 Warsaw: counted
        await Book(app, Wisla, "2026-11-30T05:00:00Z"); // next Monday 06:00 Warsaw: end, excluded
        await Book(app, Tejo, "2026-11-23T06:00:00Z"); // Monday 06:00 Lisbon: start, counted
        await Book(app, Tejo, "2026-11-23T05:59:00Z"); // Monday 05:59 Lisbon: previous week
        await Book(app, Tejo, "2026-11-30T05:59:00Z"); // next Monday 05:59 Lisbon: counted
        await Book(app, Tejo, "2026-11-30T06:00:00Z"); // next Monday 06:00 Lisbon: end, excluded

        var counts = await WeeklyCounts(app, "/rooms");

        Assert.That(counts, Is.EqualTo(AllActiveRooms(new() { [Wisla] = 2, [Tejo] = 2 })));
    }

    [Test]
    public async Task List_clock_on_monday_before_0600_local_uses_previous_week_for_that_office()
    {
        // 05:30Z is 06:30 in Warsaw (new week 2026-11-30T05:00Z .. 2026-12-07T05:00Z)
        // and 05:30 in Lisbon (still week 2026-11-23T06:00Z .. 2026-11-30T06:00Z).
        using var app = CreateApp("2026-11-30T05:30:00Z");
        await Book(app, Wisla, "2026-11-30T05:00:00Z"); // Warsaw new week start: counted
        await Book(app, Wisla, "2026-11-30T04:59:00Z"); // Warsaw Monday 05:59: previous week
        await Book(app, Wisla, "2026-12-07T05:00:00Z"); // Warsaw new week end: excluded
        await Book(app, Tejo, "2026-11-23T06:00:00Z"); // Lisbon previous week start: counted
        await Book(app, Tejo, "2026-11-30T05:00:00Z"); // Lisbon Monday 05:00: counted
        await Book(app, Tejo, "2026-11-30T06:00:00Z"); // Lisbon week end: excluded

        var counts = await WeeklyCounts(app, "/rooms");

        Assert.That(counts, Is.EqualTo(AllActiveRooms(new() { [Wisla] = 1, [Tejo] = 2 })));
    }

    [Test]
    public async Task List_dst_week_converts_week_end_separately()
    {
        // DST ends 2026-10-25. Warsaw week 2026-10-19T04:00Z .. 2026-10-26T05:00Z (169 h),
        // Lisbon week 2026-10-19T05:00Z .. 2026-10-26T06:00Z.
        using var app = CreateApp("2026-10-21T12:00:00Z");
        await Book(app, Wisla, "2026-10-19T04:00:00Z"); // start: counted
        await Book(app, Wisla, "2026-10-19T03:59:00Z"); // before start: excluded
        await Book(app, Wisla, "2026-10-26T04:30:00Z"); // after start + 168 h, before end: counted
        await Book(app, Wisla, "2026-10-26T05:00:00Z"); // end: excluded
        await Book(app, Tejo, "2026-10-19T05:00:00Z"); // start: counted
        await Book(app, Tejo, "2026-10-26T05:30:00Z"); // after start + 168 h, before end: counted
        await Book(app, Tejo, "2026-10-26T06:00:00Z"); // end: excluded

        var counts = await WeeklyCounts(app, "/rooms");

        Assert.That(counts, Is.EqualTo(AllActiveRooms(new() { [Wisla] = 2, [Tejo] = 2 })));
    }

    [Test]
    public async Task List_cancelled_booking_is_not_counted()
    {
        using var app = CreateApp("2026-11-25T12:00:00Z");
        await Book(app, Wisla, "2026-11-26T10:00:00Z");
        await Book(app, Wisla, "2026-11-26T12:00:00Z", "cancelled");

        var counts = await WeeklyCounts(app, "/rooms");

        Assert.That(counts, Is.EqualTo(AllActiveRooms(new() { [Wisla] = 1 })));
    }

    [Test]
    public async Task List_booking_started_before_week_is_not_counted()
    {
        using var app = CreateApp("2026-11-25T12:00:00Z");
        await Book(app, Odra, "2026-11-23T04:30:00Z", hours: 2); // overlaps the week start

        var counts = await WeeklyCounts(app, "/rooms");

        Assert.That(counts, Is.EqualTo(AllActiveRooms(new())));
    }

    [Test]
    public async Task List_rooms_without_bookings_are_listed_with_zero()
    {
        using var app = CreateApp("2026-11-25T12:00:00Z");

        var counts = await WeeklyCounts(app, "/rooms");

        Assert.That(
            counts,
            Is.EqualTo(new Dictionary<int, int>
            {
                [1] = 0, [2] = 0, [3] = 0, [4] = 0, [5] = 0, [7] = 0, [8] = 0, [9] = 0,
            })
        );
    }

    [Test]
    public async Task List_office_filter_still_applies()
    {
        using var app = CreateApp("2026-11-25T12:00:00Z");
        await Book(app, Wisla, "2026-11-26T10:00:00Z");
        await Book(app, Tejo, "2026-11-26T10:00:00Z");

        var counts = await WeeklyCounts(app, "/rooms?officeId=2");

        Assert.That(counts, Is.EqualTo(new Dictionary<int, int> { [7] = 1, [8] = 0, [9] = 0 }));
    }

    [Test]
    public async Task List_equipment_filter_is_still_case_insensitive()
    {
        using var app = CreateApp("2026-11-25T12:00:00Z");
        await Book(app, Odra, "2026-11-26T10:00:00Z");
        await Book(app, Tejo, "2026-11-26T10:00:00Z");

        var counts = await WeeklyCounts(app, "/rooms?equipment=TABLICA");

        Assert.That(
            counts,
            Is.EqualTo(new Dictionary<int, int> { [1] = 0, [2] = 1, [3] = 0, [8] = 0 })
        );
    }

    [TestCase("/offices")]
    [TestCase("/rooms/1/availability?date=2026-11-26")]
    [TestCase("/bookings")]
    public async Task Other_routes_do_not_expose_weekly_booking_count(string path)
    {
        using var app = CreateApp("2026-11-25T12:00:00Z");
        await Book(app, Wisla, "2026-11-26T10:00:00Z");
        using var client = CreateClient(app);

        var body = await client.GetStringAsync(path);

        Assert.That(body, Does.Not.Contain("weekly_booking_count"));
    }

    private static ApiFactory CreateApp(string now)
    {
        var app = new ApiFactory();
        app.Clock.AdjustTime(DateTimeOffset.Parse(now));
        using var c = app.Services.GetRequiredService<Db>().Open();
        c.Execute("DELETE FROM bookings");
        return app;
    }

    private static HttpClient CreateClient(ApiFactory app)
    {
        var client = app.CreateClient();
        client.DefaultRequestHeaders.Add("X-User-Id", "9");
        return client;
    }

    private static async Task Book(
        ApiFactory app,
        int roomId,
        string startsAtUtc,
        string status = "confirmed",
        int hours = 1
    )
    {
        var start = DateTimeOffset.Parse(startsAtUtc).UtcDateTime;
        await using var c = app.Services.GetRequiredService<Db>().Open();
        await c.ExecuteAsync(
            "INSERT INTO bookings(room_id,organizer_id,cost_center_id,title,attendees_count,"
                + "starts_at_utc,ends_at_utc,status,cost_minor,created_at_utc) "
                + "VALUES(@roomId,1,1,'Test',1,@start,@end,@status,0,@created)",
            new { roomId, start, end = start.AddHours(hours), status, created = start.AddDays(-2) }
        );
    }

    private static async Task<Dictionary<int, int>> WeeklyCounts(ApiFactory app, string path)
    {
        using var client = CreateClient(app);
        var rooms = await client.GetFromJsonAsync<JsonElement[]>(path);
        return rooms!.ToDictionary(
            room => room.GetProperty("id").GetInt32(),
            room => room.GetProperty("weekly_booking_count").GetInt32()
        );
    }

    private static Dictionary<int, int> AllActiveRooms(Dictionary<int, int> nonZero)
    {
        var all = new[] { 1, 2, 3, 4, 5, 7, 8, 9 }.ToDictionary(id => id, _ => 0);
        foreach (var (id, count) in nonZero)
            all[id] = count;
        return all;
    }
}
