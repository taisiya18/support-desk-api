using System.Net;
using System.Text.Json;

namespace SupportDesk.Api.Tests;

// Пользователь работает только со своими обращениями: SR-01, D-02.
public class TicketOwnershipTests : IClassFixture<ApiFactory>
{
    private readonly ApiFactory _factory;

    public TicketOwnershipTests(ApiFactory factory)
    {
        _factory = factory;
    }

    // SR-01, пункт 1. Чужое обращение неотличимо от несуществующего и данных не раскрывает.
    [Fact]
    public async Task ForeignTicket_IsIndistinguishableFromMissing_AndRevealsNoData()
    {
        using HttpClient a = await _factory.UserAAsync();
        using HttpClient b = await _factory.UserBAsync();
        int id = await Tickets.CreateAsync(a, "Subject-of-A-41", "Description-of-A-41");

        HttpResponseMessage foreign = await b.GetAsync($"/tickets/{id}");
        HttpResponseMessage missing = await b.GetAsync($"/tickets/{Tickets.MissingId}");
        string foreignBody = await foreign.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.NotFound, foreign.StatusCode);
        Assert.Equal(missing.StatusCode, foreign.StatusCode);
        Assert.Equal(await missing.Content.ReadAsStringAsync(), foreignBody);
        Assert.DoesNotContain("Subject-of-A-41", foreignBody);
        Assert.DoesNotContain("Description-of-A-41", foreignBody);
    }

    // SR-01, пункт 2. Сообщение в чужое обращение отклоняется, переписка не меняется.
    [Fact]
    public async Task ForeignUser_CannotPostMessage_AndTicketIsUnchanged()
    {
        using HttpClient a = await _factory.UserAAsync();
        using HttpClient b = await _factory.UserBAsync();
        using HttpClient s1 = await _factory.Specialist1Async();
        int id = await Tickets.CreateAsync(a);
        string before = await Tickets.SnapshotAsync(s1, id);

        HttpResponseMessage response = await b.PostAsync(
            $"/tickets/{id}/messages", Tickets.Json(new { text = "message from B" }));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(before, await Tickets.SnapshotAsync(s1, id));
    }

    // SR-01, пункт 3. Повторное открытие чужого закрытого обращения отклоняется
    // тем же ответом, что и для несуществующего, и не сообщает, что обращение закрыто.
    [Fact]
    public async Task ForeignUser_CannotReopenClosedTicket_AndLearnsNothingAboutIt()
    {
        using HttpClient a = await _factory.UserAAsync();
        using HttpClient b = await _factory.UserBAsync();
        using HttpClient s1 = await _factory.Specialist1Async();
        int id = await Tickets.CreateAsync(a);
        await Tickets.TakeAsync(s1, id);
        await Tickets.CloseAsync(s1, id);

        HttpResponseMessage foreign = await b.PostAsync(
            $"/tickets/{id}/reopen", Tickets.Json(new { text = "reopen by B" }));
        HttpResponseMessage missing = await b.PostAsync(
            $"/tickets/{Tickets.MissingId}/reopen", Tickets.Json(new { text = "reopen by B" }));
        string foreignBody = await foreign.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.NotFound, foreign.StatusCode);
        Assert.Equal(missing.StatusCode, foreign.StatusCode);
        Assert.Equal(await missing.Content.ReadAsStringAsync(), foreignBody);
        Assert.DoesNotContain("closed", foreignBody);

        JsonElement ticket = await Tickets.ViewAsync(s1, id);
        Assert.Equal("closed", ticket.GetProperty("status").GetString());
    }

    // SR-01, пункт 4. Список строится по субъекту сессии, автор в параметрах запроса не учитывается.
    [Fact]
    public async Task List_ContainsOnlyOwnTickets_EvenWhenAuthorIsGivenInQuery()
    {
        using HttpClient a = await _factory.UserAAsync();
        using HttpClient b = await _factory.UserBAsync();
        int ofA = await Tickets.CreateAsync(a);
        int ofB = await Tickets.CreateAsync(b);

        List<int> ids = await Tickets.ListIdsAsync(
            b, $"/tickets?authorId=1&author={ApiFactory.UserLogin}");

        Assert.Contains(ofB, ids);
        Assert.DoesNotContain(ofA, ids);
    }

    // SR-01, пункт 5. Автор видит свое обращение и пишет в него.
    [Fact]
    public async Task Author_SeesOwnTicket_AndCanPostMessage()
    {
        using HttpClient a = await _factory.UserAAsync();
        int id = await Tickets.CreateAsync(a, "own subject", "own description");

        await Tickets.PostOkAsync(a, $"/tickets/{id}/messages", new { text = "message from A" });

        JsonElement ticket = await Tickets.ViewAsync(a, id);
        Assert.Equal("own subject", ticket.GetProperty("subject").GetString());
        Assert.Equal("own description", ticket.GetProperty("description").GetString());
        Assert.Contains(
            ticket.GetProperty("messages").EnumerateArray(),
            m => m.GetProperty("text").GetString() == "message from A");
    }
}
