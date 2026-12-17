using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Countersign.Core;
using Countersign.Imaging;
using Countersign.Server;
using Dapper;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using SkiaSharp;

namespace Countersign.Tests;

/// <summary>What a stranger on the internet could try. Each of these worked, or nearly worked, before it was fixed.</summary>
public class SecurityTests(ServerFixture server) : IClassFixture<ServerFixture>
{
    WebApplicationFactory<Lab> Hosted() =>
        server.WithWebHostBuilder(b =>
        {
            b.UseSetting("BoxBesideServer", "http://127.0.0.1:9"); // nothing listens there, so a request that gets through answers 502
            b.UseSetting("ClientAddressHeader", "CF-Connecting-IP");
        });

    static HttpRequestMessage Post(string url, object body, params (string Name, string Value)[] headers)
    {
        var r = new HttpRequestMessage(HttpMethod.Post, url) { Content = JsonContent.Create(body) };
        foreach (var (name, value) in headers)
            r.Headers.Add(name, value);
        return r;
    }

    [Theory]
    [InlineData("scan")]
    [InlineData("scale/place")]
    [InlineData("network")]
    [InlineData("printer")]
    public async Task On_a_hosted_site_a_stranger_cannot_press_the_boxes_buttons(string button)
    {
        using var hosted = Hosted();
        Assert.Equal(HttpStatusCode.Unauthorized, (await hosted.CreateClient().PostAsJsonAsync($"/box/{button}", new { on = false })).StatusCode);
    }

    [Fact]
    public async Task A_signed_in_person_reaches_the_box_but_cannot_wipe_it()
    {
        using var hosted = Hosted();
        var http = hosted.CreateClient();
        var answer = await (await http.PostAsJsonAsync("/api/sign-in", new { userId = "meera", pin = "1234" })).Content.ReadFromJsonAsync<JsonElement>();
        http.DefaultRequestHeaders.Authorization = new("Bearer", answer.GetProperty("token").GetString());
        Assert.Equal(HttpStatusCode.BadGateway, (await http.PostAsJsonAsync("/box/scan", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await http.PostAsync("/box/reload", null)).StatusCode);
    }

    [Fact]
    public async Task A_made_up_address_does_not_buy_more_guesses()
    {
        using var hosted = Hosted();
        var http = hosted.CreateClient();
        var answers = new List<HttpStatusCode>();
        for (var i = 0; i < 12; i++)
        {
            var guess = Post(
                "/api/boxes/enrol",
                new
                {
                    boxId = "BOX-99",
                    code = "x",
                    publicKey = "x",
                },
                ("CF-Connecting-IP", "9.9.9.9"),
                ("X-Forwarded-For", $"1.1.1.{i}")
            );
            answers.Add((await http.SendAsync(guess)).StatusCode);
        }
        Assert.Equal(10, answers.Count(a => a == HttpStatusCode.BadRequest));
        Assert.Equal(2, answers.Count(a => a == HttpStatusCode.TooManyRequests));
    }

    [Fact]
    public async Task Unsigned_records_cannot_fill_the_audit_trail()
    {
        var http = server.CreateClient();
        long Lines()
        {
            using var c = new Db(server.Database).Open();
            return c.ExecuteScalar<long>("SELECT COUNT(*) FROM audit");
        }
        var before = Lines();
        for (var seq = 900_001; seq < 900_021; seq++)
        {
            var junk = new BoxEvent
            {
                BoxId = "BOX-01",
                Seq = seq,
                Type = EventTypes.Weight,
                PrevHash = "x",
                Hash = "x",
                Signature = "x",
            };
            var answer = await http.PostAsJsonAsync("/api/boxes/deliver", new Delivery("BOX-01", [junk], null));
            Assert.Contains("signature", await answer.Content.ReadAsStringAsync());
        }
        Assert.Equal(before + 1, Lines());
    }

    [Fact]
    public async Task An_empty_record_is_refused_politely()
    {
        var answer = await server.CreateClient().PostAsJsonAsync("/api/boxes/deliver", new { boxId = "BOX-01", events = new object?[] { null } });
        Assert.Equal(HttpStatusCode.BadRequest, answer.StatusCode);
    }

    [Fact]
    public void A_small_file_that_unpacks_into_a_huge_picture_is_never_opened()
    {
        using var huge = new SKBitmap(new SKImageInfo(5000, 5000, SKColorType.Gray8));
        using var png = huge.Encode(SKEncodedImageFormat.Png, 100);
        var bytes = png.ToArray();
        Assert.True(bytes.Length < 100_000);
        Assert.Throws<InvalidDataException>(() => Picture.TypeOf(bytes));
        Assert.Throws<InvalidDataException>(() => PhotoStamp.Add(bytes, "stamp"));
        Assert.Throws<InvalidDataException>(() => ColonyCounter.Count(bytes));
    }

    [Theory]
    [InlineData("a\0b")] // Postgres can't store this, so the box would have sent it again for ever
    [InlineData("a|b")] // the signed text is split by this sign
    [InlineData("a name that goes on and on, far longer than any sample code a lab would ever use")]
    public void The_box_never_signs_a_name_the_server_could_not_store(string name)
    {
        using var key = System.Security.Cryptography.ECDsa.Create();
        var log = new BoxLog("BOX-01", key);
        Assert.Throws<ArgumentException>(() => log.Record(EventTypes.Scan, 1, name, "scan"));
        Assert.Equal(0, log.LastSeq);
    }

    [Fact]
    public void A_phone_photo_is_made_smaller_before_it_is_signed()
    {
        using var big = new SKBitmap(new SKImageInfo(4000, 3000));
        using var png = big.Encode(SKEncodedImageFormat.Png, 100);
        using var stamped = SKBitmap.Decode(PhotoStamp.Add(png.ToArray(), "stamp"));
        Assert.Equal((1600, 1200), (stamped.Width, stamped.Height));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_sample_whose_records_were_all_removed_cannot_be_approved(bool onPaper)
    {
        var farah = await server.As("farah");
        using var c = new Db(server.Database).Open(); // straight in the database, so nothing runs the checks again
        var id = c.QueryFirst<string>("SELECT id FROM samples WHERE status = 'ready' AND onPaper = @onPaper ORDER BY id LIMIT 1", new { onPaper });
        c.Execute("DELETE FROM events WHERE sampleId = @id", new { id });
        // The officer opens the page after the deletion, so what they say they saw is what is there.
        var page = await ServerTests.Get(farah, id);
        var answer = await farah.PostAsJsonAsync(
            $"/api/samples/{id}/decide",
            new
            {
                yes = true,
                pin = "1234",
                sheetId = onPaper ? page.GetProperty("sheet").GetProperty("id").GetInt64() : (long?)null,
                seen = page.GetProperty("events").GetArrayLength(),
            }
        );
        Assert.Equal(HttpStatusCode.BadRequest, answer.StatusCode);
    }

    [Fact]
    public async Task Without_practice_mode_the_reset_and_the_editing_do_not_exist()
    {
        using var real = server.WithWebHostBuilder(b => b.UseSetting("Practice", "false"));
        var http = real.CreateClient();
        var answer = await (await http.PostAsJsonAsync("/api/sign-in", new { userId = "arjun", pin = "1234" })).Content.ReadFromJsonAsync<JsonElement>();
        http.DefaultRequestHeaders.Authorization = new("Bearer", answer.GetProperty("token").GetString());
        Assert.Equal(HttpStatusCode.NotFound, (await http.PostAsync("/api/practice/reset", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await http.PostAsJsonAsync("/api/practice/edit-record", new { boxId = "BOX-01", seq = 1 })).StatusCode);
    }

    [Theory]
    [InlineData("""{"values":{},"seed":-1}""")]
    [InlineData("""{"values":{},"seed":1,"stickers":{"before":null}}""")]
    [InlineData("""{"values":{},"seed":1,"stickers":{"before":{"code":"","reading":"1","when":"","sample":"","no":1,"print":1}}}""")]
    public async Task Odd_drawing_requests_never_break_the_server(string body)
    {
        var meera = await server.As("meera");
        var id = await ServerTests.NewWaterSample(meera);
        var answer = await meera.PostAsync($"/api/samples/{id}/draw-sheet", new StringContent(body, System.Text.Encoding.UTF8, "application/json"));
        Assert.True((int)answer.StatusCode < 500, $"{answer.StatusCode}");
    }
}
