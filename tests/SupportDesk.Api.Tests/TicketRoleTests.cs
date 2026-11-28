using System.Net;
using System.Text.Json;

namespace SupportDesk.Api.Tests;

// Операции специалиста недоступны пользователю: SR-03, D-02.
public class TicketRoleTests : IClassFixture<ApiFactory>
{
    private readonly ApiFactory _factory;

    public TicketRoleTests(ApiFactory factory)
    {
        _factory = factory;
    }

    // SR-03, пункт 1. Взятие в работу, заметка и закрытие своего обращения отклоняются.
    [Fact]
    public async Task User_CannotTakeAddNoteOrCloseOwnTicket()
    {
        using HttpClient a = await _factory.UserAAsync();
        using HttpClient s1 = await _factory.Specialist1Async();
        int id = await Tickets.CreateAsync(a);
        string before = await Tickets.SnapshotAsync(s1, id);

        HttpResponseMessage take = await a.PostAsync($"/tickets/{id}/take", null);
        HttpResponseMessage note = await a.PostAsync(
            $"/tickets/{id}/notes", Tickets.Json(new { text = "note by user" }));
        HttpResponseMessage close = await a.PostAsync(
            $"/tickets/{id}/close", Tickets.Json(new { resolution = "closed by user" }));

        Assert.Equal(HttpStatusCode.Forbidden, take.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, note.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, close.StatusCode);
        Assert.Equal(before, await Tickets.SnapshotAsync(s1, id));
    }

    // SR-03, пункт 2. Роль специалиста, указанная в теле или параметрах запроса, полномочий не дает.
    [Fact]
    public async Task User_ClaimingSpecialistRoleInRequest_IsStillRejected()
    {
        using HttpClient a = await _factory.UserAAsync();
        using HttpClient s1 = await _factory.Specialist1Async();
        int id = await Tickets.CreateAsync(a);
        string before = await Tickets.SnapshotAsync(s1, id);

        HttpResponseMessage take = await a.PostAsync(
            $"/tickets/{id}/take?role=Specialist", Tickets.Json(new { role = "Specialist" }));
        HttpResponseMessage note = await a.PostAsync(
            $"/tickets/{id}/notes?role=Specialist",
            Tickets.Json(new { text = "note by user", role = "Specialist", authorRole = "Specialist" }));
        HttpResponseMessage close = await a.PostAsync(
            $"/tickets/{id}/close?role=Specialist",
            Tickets.Json(new { resolution = "closed by user", role = "Specialist" }));

        Assert.Equal(HttpStatusCode.Forbidden, take.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, note.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, close.StatusCode);
        Assert.Equal(before, await Tickets.SnapshotAsync(s1, id));
    }

    // SR-03, пункт 3. Специалист берет новое обращение и становится ответственным.
    // Ответственный в ответе не показывается, поэтому он проверяется по последствию:
    // заметку может добавить S1, а S2 нет.
    [Fact]
    public async Task Specialist_TakesNewTicket_AndBecomesAssignee()
    {
        using HttpClient a = await _factory.UserAAsync();
        using HttpClient s1 = await _factory.Specialist1Async();
        using HttpClient s2 = await _factory.Specialist2Async();
        int id = await Tickets.CreateAsync(a);

        await Tickets.TakeAsync(s1, id);

        JsonElement ticket = await Tickets.ViewAsync(s1, id);
        Assert.Equal("in_progress", ticket.GetProperty("status").GetString());

        HttpResponseMessage byAssignee = await s1.PostAsync(
            $"/tickets/{id}/notes", Tickets.Json(new { text = "note by S1" }));
        HttpResponseMessage byOther = await s2.PostAsync(
            $"/tickets/{id}/notes", Tickets.Json(new { text = "note by S2" }));

        Assert.Equal(HttpStatusCode.OK, byAssignee.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, byOther.StatusCode);
    }

    // D-02, строка таблицы "создание обращения". Специалист обращения не создает.
    [Fact]
    public async Task Specialist_CannotCreateTicket()
    {
        using HttpClient s1 = await _factory.Specialist1Async();

        HttpResponseMessage response = await s1.PostAsync(
            "/tickets", Tickets.Json(new { subject = "by specialist", description = "by specialist" }));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }
}
