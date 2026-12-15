using System.Net.Http.Json;
using System.Text.Json;
using Dapper;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Rezerwo.Api.Infrastructure;

namespace Rezerwo.Api.Tests;

// The office financial week runs from 06:00 local time on Monday (inclusive) to
// 06:00 local time on the following Monday (exclusive), in the office's own time
// zone. For 2026-09-28 (Monday) that is:
//   Europe/Warsaw (UTC+2 in September): 2026-09-28T04:00:00Z .. 2026-10-05T04:00:00Z
//   Europe/Lisbon (UTC+1 in September): 2026-09-28T05:00:00Z .. 2026-10-05T05:00:00Z
// The clock is moved to a Thursday within that week, which is well before the
// factory's default seeding instant (2026-12-01T09:00:00Z) and outside the date
// range touched by the seeded historical (previous-month) and upcoming bookings,
// so the seed data never lands inside the test's week window.
[TestFixture]
public sealed class WeeklyRoomCountTests
{
    private static readonly DateTimeOffset Clock = DateTimeOffset.Parse("2026-10-01T12:00:00Z");

    private const int WislaRoomId = 1; // Warszawa
    private const int OdraRoomId = 2; // Warszawa
    private const int NarewRoomId = 4; // Warszawa, left without matching bookings
    private const int TejoRoomId = 7; // Lisboa

    [Test]
    public async Task Weekly_booking_count_respects_office_week_boundaries_and_status()
    {
        using var app = new ApiFactory();
        using var client = app.CreateClient();
        client.DefaultRequestHeaders.Add("X-User-Id", "1");
        app.Clock.AdjustTime(Clock);
        await SeedBookingsAsync(app);

        var rooms = await client.GetFromJsonAsync<JsonElement[]>("/rooms");

        Assert.That(CountFor(rooms!, WislaRoomId), Is.EqualTo(1), "Wisła: booking exactly at Warsaw's week start is included");
        Assert.That(CountFor(rooms!, OdraRoomId), Is.EqualTo(2), "Odra: start-boundary + midweek booking count, end-boundary/cancelled/overlap excluded");
        Assert.That(CountFor(rooms!, NarewRoomId), Is.EqualTo(0), "Narew: no matching bookings, still listed with a zero counter");
        Assert.That(rooms!.Any(r => r.GetProperty("id").GetInt32() == NarewRoomId), Is.True, "Narew: room with zero count still appears in the list");
        Assert.That(CountFor(rooms!, TejoRoomId), Is.EqualTo(2), "Tejo: Lisbon's own week boundary (one hour later in UTC) is used");
    }

    [Test]
    public async Task OfficeId_filter_keeps_working_alongside_the_new_field()
    {
        using var app = new ApiFactory();
        using var client = app.CreateClient();
        client.DefaultRequestHeaders.Add("X-User-Id", "1");
        app.Clock.AdjustTime(Clock);
        await SeedBookingsAsync(app);

        var rooms = await client.GetFromJsonAsync<JsonElement[]>("/rooms?officeId=2");

        Assert.That(rooms!.All(r => r.GetProperty("office_id").GetInt32() == 2), Is.True);
        Assert.That(rooms!.Select(r => r.GetProperty("id").GetInt32()), Is.EquivalentTo(new[] { 7, 8, 9 }));
        Assert.That(CountFor(rooms!, TejoRoomId), Is.EqualTo(2));
    }

    [Test]
    public async Task Equipment_filter_stays_case_insensitive_alongside_the_new_field()
    {
        using var app = new ApiFactory();
        using var client = app.CreateClient();
        client.DefaultRequestHeaders.Add("X-User-Id", "1");
        app.Clock.AdjustTime(Clock);
        await SeedBookingsAsync(app);

        var rooms = await client.GetFromJsonAsync<JsonElement[]>(
            "/rooms?officeId=1&equipment=WIDEOKONFERENCJA"
        );

        Assert.That(
            rooms!.Select(r => r.GetProperty("id").GetInt32()),
            Is.EquivalentTo(new[] { WislaRoomId, OdraRoomId, NarewRoomId })
        );
        Assert.That(CountFor(rooms!, WislaRoomId), Is.EqualTo(1));
        Assert.That(CountFor(rooms!, OdraRoomId), Is.EqualTo(2));
        Assert.That(CountFor(rooms!, NarewRoomId), Is.EqualTo(0));
    }

    private static int CountFor(JsonElement[] rooms, int roomId) =>
        rooms.Single(r => r.GetProperty("id").GetInt32() == roomId)
            .GetProperty("weekly_booking_count")
            .GetInt32();

    private static async Task SeedBookingsAsync(ApiFactory app)
    {
        var db = app.Services.GetRequiredService<Db>();
        await using var c = db.Open();

        // Wisła (Warszawa): same UTC instant (04:30Z) that is already inside Warsaw's
        // week (which starts at 04:00Z) but still outside Lisbon's week (see Tejo,
        // below, where the same style of booking at 04:30Z is excluded).
        await Insert(c, WislaRoomId, 1, "Wisła - start tygodnia WAW + 30 min", "2026-09-28T04:30:00Z", "2026-09-28T05:30:00Z", "confirmed");

        // Odra (Warszawa): exact boundaries, a plain midweek booking, a cancelled
        // booking, and a booking that only overlaps into the week.
        await Insert(c, OdraRoomId, 1, "Odra - dokladnie poczatek tygodnia", "2026-09-28T04:00:00Z", "2026-09-28T05:00:00Z", "confirmed");
        await Insert(c, OdraRoomId, 1, "Odra - dokladnie koniec tygodnia", "2026-10-05T04:00:00Z", "2026-10-05T05:00:00Z", "confirmed");
        await Insert(c, OdraRoomId, 1, "Odra - w srodku tygodnia", "2026-09-30T10:00:00Z", "2026-09-30T11:00:00Z", "confirmed");
        await Insert(c, OdraRoomId, 1, "Odra - anulowana", "2026-09-29T10:00:00Z", "2026-09-29T11:00:00Z", "cancelled");
        await Insert(c, OdraRoomId, 1, "Odra - zaczeta w niedziele, zachodzi na tydzien", "2026-09-27T20:00:00Z", "2026-09-28T05:00:00Z", "confirmed");

        // Tejo (Lisboa): exact boundaries (one hour later than Warsaw's, in UTC), a
        // midweek booking, and the 04:30Z booking that mirrors Wisła's but falls
        // just short of Lisbon's own week start (05:00Z).
        await Insert(c, TejoRoomId, 3, "Tejo - przed poczatkiem tygodnia LIS", "2026-09-28T04:30:00Z", "2026-09-28T05:30:00Z", "confirmed");
        await Insert(c, TejoRoomId, 3, "Tejo - dokladnie poczatek tygodnia", "2026-09-28T05:00:00Z", "2026-09-28T06:00:00Z", "confirmed");
        await Insert(c, TejoRoomId, 3, "Tejo - dokladnie koniec tygodnia", "2026-10-05T05:00:00Z", "2026-10-05T06:00:00Z", "confirmed");
        await Insert(c, TejoRoomId, 3, "Tejo - w srodku tygodnia", "2026-10-02T09:00:00Z", "2026-10-02T10:00:00Z", "confirmed");
    }

    private static Task Insert(
        Microsoft.Data.Sqlite.SqliteConnection c,
        int roomId,
        int organizerId,
        string title,
        string startsAtUtc,
        string endsAtUtc,
        string status
    )
    {
        var start = DateTime.Parse(startsAtUtc, null, System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal);
        var end = DateTime.Parse(endsAtUtc, null, System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal);
        return c.ExecuteAsync(
            "INSERT INTO bookings(room_id,organizer_id,cost_center_id,title,attendees_count,"
                + "starts_at_utc,ends_at_utc,status,cost_minor,cancellation_fee_minor,"
                + "created_at_utc,cancelled_at_utc) VALUES(@roomId,@organizerId,1,@title,1,"
                + "@start,@end,@status,1000,0,@created,@cancelled)",
            new
            {
                roomId,
                organizerId,
                title,
                start,
                end,
                status,
                created = start.AddDays(-2),
                cancelled = status == "cancelled" ? start.AddHours(-1) : (DateTime?)null,
            }
        );
    }
}
