using System.Net;
using System.Text.Json;

namespace SupportDesk.Api.Tests;

// Специалист изменяет только назначенные ему обращения: SR-04, D-02.
public class TicketAssigneeTests : IClassFixture<ApiFactory>
{
    private readonly ApiFactory _factory;

    public TicketAssigneeTests(ApiFactory factory)
    {
        _factory = factory;
    }

    // SR-04, пункты 1 и 2. S2 не пишет, не добавляет заметку, не закрывает
    // и не перехватывает обращение S1; запись не меняется, ответственным остается S1.
    [Fact]
    public async Task OtherSpecialist_CannotChangeAssignedTicket()
    {
        using HttpClient a = await _factory.UserAAsync();
        using HttpClient s1 = await _factory.Specialist1Async();
        using HttpClient s2 = await _factory.Specialist2Async();
        int id = await Tickets.CreateAsync(a);
        await Tickets.TakeAsync(s1, id);
        string before = await Tickets.SnapshotAsync(s1, id);

        HttpResponseMessage message = await s2.PostAsync(
            $"/tickets/{id}/messages", Tickets.Json(new { text = "message by S2" }));
        HttpResponseMessage note = await s2.PostAsync(
            $"/tickets/{id}/notes", Tickets.Json(new { text = "note by S2" }));
        HttpResponseMessage close = await s2.PostAsync(
            $"/tickets/{id}/close", Tickets.Json(new { resolution = "closed by S2" }));
        HttpResponseMessage take = await s2.PostAsync($"/tickets/{id}/take", null);

        Assert.Equal(HttpStatusCode.Forbidden, message.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, note.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, close.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, take.StatusCode);
        Assert.Equal(before, await Tickets.SnapshotAsync(s1, id));

        // Ответственным остался S1: ему действие по-прежнему разрешено.
        await Tickets.PostOkAsync(s1, $"/tickets/{id}/notes", new { text = "note by S1" });
    }

    // SR-04, пункт 3. Без взятия в работу специалист не изменяет новое обращение.
    [Fact]
    public async Task Specialist_CannotChangeTicketWithoutTakingIt()
    {
        using HttpClient a = await _factory.UserAAsync();
        using HttpClient s1 = await _factory.Specialist1Async();
        int id = await Tickets.CreateAsync(a);
        string before = await Tickets.SnapshotAsync(s1, id);

        HttpResponseMessage message = await s1.PostAsync(
            $"/tickets/{id}/messages", Tickets.Json(new { text = "message before take" }));
        HttpResponseMessage note = await s1.PostAsync(
            $"/tickets/{id}/notes", Tickets.Json(new { text = "note before take" }));
        HttpResponseMessage close = await s1.PostAsync(
            $"/tickets/{id}/close", Tickets.Json(new { resolution = "closed before take" }));

        Assert.Equal(HttpStatusCode.Forbidden, message.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, note.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, close.StatusCode);
        Assert.Equal(before, await Tickets.SnapshotAsync(s1, id));
    }

    // SR-04, пункт 4, и SR-01, пункт 5 в части решения. Ответственный пишет сообщение,
    // добавляет заметку и закрывает обращение; автор видит решение.
    [Fact]
    public async Task Assignee_CanMessageAddNoteAndCloseWithResolution()
    {
        using HttpClient a = await _factory.UserAAsync();
        using HttpClient s1 = await _factory.Specialist1Async();
        int id = await Tickets.CreateAsync(a);
        await Tickets.TakeAsync(s1, id);

        await Tickets.PostOkAsync(s1, $"/tickets/{id}/messages", new { text = "please restart" });
        await Tickets.PostOkAsync(s1, $"/tickets/{id}/notes", new { text = "driver issue" });
        await Tickets.CloseAsync(s1, id, "driver reinstalled");

        JsonElement forSpecialist = await Tickets.ViewAsync(s1, id);
        Assert.Equal("closed", forSpecialist.GetProperty("status").GetString());
        Assert.Equal("driver reinstalled", forSpecialist.GetProperty("resolution").GetString());
        Assert.Single(forSpecialist.GetProperty("notes").EnumerateArray());
        Assert.Contains(
            forSpecialist.GetProperty("messages").EnumerateArray(),
            m => m.GetProperty("text").GetString() == "please restart");

        JsonElement forAuthor = await Tickets.ViewAsync(a, id);
        Assert.Equal("driver reinstalled", forAuthor.GetProperty("resolution").GetString());
    }
}
