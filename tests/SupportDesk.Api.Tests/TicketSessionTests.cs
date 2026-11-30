using System.Net;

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

    // Действующий идентификатор A с одним измененным последним символом.
    private static string Altered(string bearerHeader)
    {
        char last = bearerHeader[^1];
        return bearerHeader[..^1] + (last == '0' ? '1' : '0');
    }
}
