using System.Net;
using System.Text.Json;

namespace SupportDesk.Api.Tests;

// Автор записи берется из сессии, а не из данных запроса: SR-05, D-01.
public class TicketAuthorshipTests : IClassFixture<ApiFactory>
{
    private readonly ApiFactory _factory;

    public TicketAuthorshipTests(ApiFactory factory)
    {
        _factory = factory;
    }

    // SR-05, пункт 1. Обращение, созданное с чужим автором в теле, принадлежит A.
    [Fact]
    public async Task Ticket_CreatedWithForeignAuthorInBody_BelongsToSessionUser()
    {
        using HttpClient a = await _factory.UserAAsync();
        using HttpClient b = await _factory.UserBAsync();

        HttpResponseMessage response = await a.PostAsync("/tickets", Tickets.Json(new
        {
            subject = "authorship subject",
            description = "authorship description",
            authorId = 2,
            author = ApiFactory.UserBLogin
        }));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        using JsonDocument document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        int id = document.RootElement.GetProperty("id").GetInt32();

        Assert.DoesNotContain(id, await Tickets.ListIdsAsync(b));
        Assert.Contains(id, await Tickets.ListIdsAsync(a));
    }

    // SR-05, пункт 2. Сообщение A с данными специалиста в теле показано как сообщение пользователя A.
    [Fact]
    public async Task Message_WithSpecialistAuthorInBody_IsShownAsUserMessage()
    {
        using HttpClient a = await _factory.UserAAsync();
        int id = await Tickets.CreateAsync(a);

        await Tickets.PostOkAsync(a, $"/tickets/{id}/messages", new
        {
            text = "spoofed message",
            authorId = 3,
            authorDisplayName = ApiFactory.Specialist1DisplayName,
            authorRole = "Specialist"
        });

        JsonElement message = (await Tickets.ViewAsync(a, id)).GetProperty("messages").EnumerateArray()
            .Single(m => m.GetProperty("text").GetString() == "spoofed message");
        Assert.Equal(ApiFactory.UserDisplayName, message.GetProperty("authorDisplayName").GetString());
        Assert.Equal("User", message.GetProperty("authorRole").GetString());
    }

    // SR-05, пункт 3 для заметки. Заметка S1 с автором S2 в теле приписана S1.
    [Fact]
    public async Task Note_WithOtherSpecialistInBody_IsAttributedToSessionSpecialist()
    {
        using HttpClient a = await _factory.UserAAsync();
        using HttpClient s1 = await _factory.Specialist1Async();
        int id = await Tickets.CreateAsync(a);
        await Tickets.TakeAsync(s1, id);

        await Tickets.PostOkAsync(s1, $"/tickets/{id}/notes", new
        {
            text = "spoofed note",
            authorId = 4,
            authorDisplayName = ApiFactory.Specialist2DisplayName
        });

        JsonElement note = (await Tickets.ViewAsync(s1, id)).GetProperty("notes").EnumerateArray().Single();
        Assert.Equal(ApiFactory.Specialist1DisplayName, note.GetProperty("authorDisplayName").GetString());
    }

    // SR-05, пункт 3 для решения. Отдельного автора у решения нет, им по D-02 является
    // ответственный. Поэтому проверяется, что поля другого специалиста в теле закрытия
    // не меняют ответственного: после повторного открытия работать может S1, а S2 нет.
    [Fact]
    public async Task Close_WithOtherSpecialistInBody_DoesNotChangeAssignee()
    {
        using HttpClient a = await _factory.UserAAsync();
        using HttpClient s1 = await _factory.Specialist1Async();
        using HttpClient s2 = await _factory.Specialist2Async();
        int id = await Tickets.CreateAsync(a);
        await Tickets.TakeAsync(s1, id);

        await Tickets.PostOkAsync(s1, $"/tickets/{id}/close", new
        {
            resolution = "resolved",
            assigneeId = 4,
            authorId = 4
        });
        await Tickets.PostOkAsync(a, $"/tickets/{id}/reopen", new { text = "still broken" });

        HttpResponseMessage byOther = await s2.PostAsync(
            $"/tickets/{id}/notes", Tickets.Json(new { text = "note by S2" }));
        HttpResponseMessage byAssignee = await s1.PostAsync(
            $"/tickets/{id}/notes", Tickets.Json(new { text = "note by S1" }));

        Assert.Equal(HttpStatusCode.Forbidden, byOther.StatusCode);
        Assert.Equal(HttpStatusCode.OK, byAssignee.StatusCode);
    }
}
