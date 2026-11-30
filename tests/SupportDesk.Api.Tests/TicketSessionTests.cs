using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SupportDesk.Api.Data;

namespace SupportDesk.Api.Tests;

// Операции с обращениями без действующей сессии: SR-06, пункт 1; D-01.
// Раньше отказ без сессии автотестами проверялся только на /me.
public class TicketSessionTests : IClassFixture<ApiFactory>
{
    private readonly ApiFactory _factory;

    public TicketSessionTests(ApiFactory factory)
    {
        _factory = factory;
    }

    [Theory]
    [InlineData("none")]
    [InlineData("unknown")]
    [InlineData("altered")]
    public async Task TicketOperations_WithoutValidSession_AreRejected_AndChangeNothing(string credential)
    {
        using HttpClient a = await _factory.UserAAsync();
        using HttpClient s1 = await _factory.Specialist1Async();

        // Три обращения в разных состояниях, чтобы каждая операция была применима по смыслу.
        int fresh = await Tickets.CreateAsync(a, "Subject-SR06-new", "Description-SR06-new");
        int inWork = await Tickets.CreateAsync(a, "Subject-SR06-work", "Description-SR06-work");
        await Tickets.TakeAsync(s1, inWork);
        int closed = await Tickets.CreateAsync(a, "Subject-SR06-closed", "Description-SR06-closed");
        await Tickets.TakeAsync(s1, closed);
        await Tickets.CloseAsync(s1, closed);

        List<int> allBefore = await Tickets.ListIdsAsync(s1);
        string[] snapshotsBefore =
        {
            await Tickets.SnapshotAsync(s1, fresh),
            await Tickets.SnapshotAsync(s1, inWork),
            await Tickets.SnapshotAsync(s1, closed)
        };

        using HttpClient intruder = _factory.CreateClient();
        string? header = credential switch
        {
            "unknown" => "Bearer 00112233445566778899aabbccddeeff",
            "altered" => Altered(a.DefaultRequestHeaders.GetValues("Authorization").Single()),
            _ => null
        };
        if (header is not null)
        {
            intruder.DefaultRequestHeaders.TryAddWithoutValidation("Authorization", header);
        }

        (HttpMethod Method, string Url, object? Body)[] operations =
        {
            (HttpMethod.Post, "/tickets", new { subject = "Subject-SR06-intruder", description = "intruder" }),
            (HttpMethod.Get, "/tickets", null),
            (HttpMethod.Get, $"/tickets/{inWork}", null),
            (HttpMethod.Post, $"/tickets/{inWork}/messages", new { text = "intruder message" }),
            (HttpMethod.Post, $"/tickets/{inWork}/notes", new { text = "intruder note" }),
            (HttpMethod.Post, $"/tickets/{fresh}/take", null),
            (HttpMethod.Post, $"/tickets/{inWork}/close", new { resolution = "intruder resolution" }),
            (HttpMethod.Post, $"/tickets/{closed}/reopen", new { text = "intruder reopen" })
        };

        foreach ((HttpMethod method, string url, object? body) in operations)
        {
            using HttpRequestMessage request = new(method, url);
            if (body is not null)
            {
                request.Content = Tickets.Json(body);
            }

            HttpResponseMessage response = await intruder.SendAsync(request);
            string responseBody = await response.Content.ReadAsStringAsync();

            Assert.True(
                response.StatusCode == HttpStatusCode.Unauthorized,
                $"{method} {url} ({credential}): ожидался 401, получен {(int)response.StatusCode}");
            Assert.DoesNotContain("SR06", responseBody);
        }

        Assert.Equal(allBefore, await Tickets.ListIdsAsync(s1));
        Assert.Equal(snapshotsBefore[0], await Tickets.SnapshotAsync(s1, fresh));
        Assert.Equal(snapshotsBefore[1], await Tickets.SnapshotAsync(s1, inWork));
        Assert.Equal(snapshotsBefore[2], await Tickets.SnapshotAsync(s1, closed));
    }

    // Сессия, которая была действующей, перестает работать после истечения срока
    // и после удаления записи из хранилища: будущая проверка D-01.
    [Theory]
    [InlineData("expired")]
    [InlineData("deleted")]
    public async Task Session_StopsWorking_WhenExpiredOrDeletedInStore(string change)
    {
        using HttpClient s1 = await _factory.Specialist1Async();
        List<int> allBefore = await Tickets.ListIdsAsync(s1);

        // Отдельный вход, чтобы не испортить сессию A, общую для других тестов класса.
        using HttpClient client = _factory.CreateClient();
        string sessionId = await LoginAsync(client);
        client.DefaultRequestHeaders.TryAddWithoutValidation("Authorization", $"Bearer {sessionId}");

        HttpResponseMessage before = await client.GetAsync("/tickets");
        Assert.Equal(HttpStatusCode.OK, before.StatusCode);

        using (IServiceScope scope = _factory.Services.CreateScope())
        {
            AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var session = await db.Sessions.SingleAsync(x => x.Id == sessionId);
            if (change == "expired")
            {
                session.ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(-1);
            }
            else
            {
                db.Sessions.Remove(session);
            }

            await db.SaveChangesAsync();
        }

        HttpResponseMessage list = await client.GetAsync("/tickets");
        HttpResponseMessage create = await client.PostAsync(
            "/tickets", Tickets.Json(new { subject = "Subject-SR06-stale", description = "stale session" }));

        Assert.Equal(HttpStatusCode.Unauthorized, list.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, create.StatusCode);
        Assert.Equal(allBefore, await Tickets.ListIdsAsync(s1));
    }

    private static async Task<string> LoginAsync(HttpClient client)
    {
        HttpResponseMessage response = await client.PostAsync(
            "/auth/login", Tickets.Json(new { login = ApiFactory.UserLogin, password = ApiFactory.UserPassword }));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using JsonDocument document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.GetProperty("sessionId").GetString()!;
    }

    // Действующий идентификатор A с одним измененным последним символом.
    private static string Altered(string bearerHeader)
    {
        char last = bearerHeader[^1];
        return bearerHeader[..^1] + (last == '0' ? '1' : '0');
    }
}
