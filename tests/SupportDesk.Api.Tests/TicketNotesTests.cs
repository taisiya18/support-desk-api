using System.Net;
using System.Text;
using System.Text.Json;

namespace SupportDesk.Api.Tests;

// Заметки не попадают к пользователю ни в одном ответе: SR-02, D-03.
// Здесь же проверяется, что логин специалиста не виден пользователю (SR-06).
public class TicketNotesTests : IClassFixture<ApiFactory>
{
    private const string NoteMarker = "NOTE-MARKER-5c1e";
    private const string SpecialistAnswer = "answer from specialist";

    private readonly ApiFactory _factory;

    public TicketNotesTests(ApiFactory factory)
    {
        _factory = factory;
    }

    // Обращение A с сообщениями обеих сторон и заметкой S1, в тексте заметки метка.
    private static async Task<int> CreateTicketWithNoteAsync(HttpClient a, HttpClient s1)
    {
        int id = await Tickets.CreateAsync(a);
        await Tickets.TakeAsync(s1, id);
        await Tickets.PostOkAsync(s1, $"/tickets/{id}/messages", new { text = SpecialistAnswer });
        await Tickets.PostOkAsync(a, $"/tickets/{id}/messages", new { text = "answer from user" });
        await Tickets.PostOkAsync(s1, $"/tickets/{id}/notes", new { text = $"diagnostics {NoteMarker}" });
        return id;
    }

    // SR-02, все пункты для автора, и SR-06, пункт про логины в ответах.
    // Метка, имя поля заметок и логин S1 ищутся в каждом ответе пользователю,
    // включая ответы операций записи и ответ об ошибке.
    [Fact]
    public async Task ResponsesToAuthor_ContainNoNotesAndNoSpecialistLogin()
    {
        using HttpClient a = await _factory.UserAAsync();
        using HttpClient s1 = await _factory.Specialist1Async();
        int id = await CreateTicketWithNoteAsync(a, s1);

        HttpResponseMessage[] responses =
        {
            await a.GetAsync($"/tickets/{id}"),
            await a.GetAsync("/tickets"),
            await a.PostAsync($"/tickets/{id}/messages", Tickets.Json(new { text = "one more" })),
            await a.PostAsync($"/tickets/{id}/notes", Tickets.Json(new { text = "note by user" })),
            await a.GetAsync($"/tickets/{id}/notes"),
            await a.PostAsync(
                $"/tickets/{id}/messages", new StringContent("{broken", Encoding.UTF8, "application/json"))
        };

        foreach (HttpResponseMessage response in responses)
        {
            string body = await response.Content.ReadAsStringAsync();
            Assert.DoesNotContain(NoteMarker, body);
            Assert.DoesNotContain("\"notes\"", body);
            Assert.DoesNotContain(ApiFactory.Specialist1Login, body);
        }
    }

    // SR-02, пункт 3. Попытки автора добавить или прочитать заметки отклоняются.
    [Fact]
    public async Task AuthorAttemptsOnNotes_AreRejected()
    {
        using HttpClient a = await _factory.UserAAsync();
        using HttpClient s1 = await _factory.Specialist1Async();
        int id = await CreateTicketWithNoteAsync(a, s1);

        HttpResponseMessage add = await a.PostAsync(
            $"/tickets/{id}/notes", Tickets.Json(new { text = "note by user" }));
        HttpResponseMessage read = await a.GetAsync($"/tickets/{id}/notes");

        Assert.Equal(HttpStatusCode.Forbidden, add.StatusCode);
        Assert.False(read.IsSuccessStatusCode);
    }

    // D-03. Сообщение специалиста показано автору отображаемым именем и ролью, без поля заметок.
    [Fact]
    public async Task AuthorView_ShowsSpecialistMessageByDisplayNameAndRole()
    {
        using HttpClient a = await _factory.UserAAsync();
        using HttpClient s1 = await _factory.Specialist1Async();
        int id = await CreateTicketWithNoteAsync(a, s1);

        JsonElement ticket = await Tickets.ViewAsync(a, id);
        JsonElement answer = ticket.GetProperty("messages").EnumerateArray()
            .Single(m => m.GetProperty("text").GetString() == SpecialistAnswer);

        Assert.False(ticket.TryGetProperty("notes", out _));
        Assert.Equal(ApiFactory.Specialist1DisplayName, answer.GetProperty("authorDisplayName").GetString());
        Assert.Equal("Specialist", answer.GetProperty("authorRole").GetString());
    }

    // SR-02, пункт 5. Специалист видит заметку с автором и временем.
    // Заодно контроль: поиск метки находит ее там, где она должна быть.
    [Fact]
    public async Task SpecialistView_ContainsNoteWithAuthorAndTime()
    {
        using HttpClient a = await _factory.UserAAsync();
        using HttpClient s1 = await _factory.Specialist1Async();
        int id = await CreateTicketWithNoteAsync(a, s1);

        JsonElement ticket = await Tickets.ViewAsync(s1, id);
        JsonElement note = ticket.GetProperty("notes").EnumerateArray().Single();

        Assert.Contains(NoteMarker, note.GetProperty("text").GetString());
        Assert.Equal(ApiFactory.Specialist1DisplayName, note.GetProperty("authorDisplayName").GetString());
        Assert.True(note.TryGetProperty("createdAt", out _));
    }
}
