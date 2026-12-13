using System.Net;
using Microsoft.Extensions.DependencyInjection;
using SupportDesk.Api.Data;
using SupportDesk.Api.Domain;

namespace SupportDesk.Api.Tests;

// Проверка достаточности свидетельств SR-03 (EK3, повышенный уровень критерия 5.2).
// TicketRoleTests и проход DAST выдают сессию уже с нужной ролью и не наблюдают,
// что произойдет при смене роли у действующей сессии. Здесь роль меняется в хранилище
// при той же сессии, чтобы увидеть, вступает ли изменение в силу немедленно.
public class RoleChangeTests : IClassFixture<ApiFactory>
{
    private readonly ApiFactory _factory;

    public RoleChangeTests(ApiFactory factory)
    {
        _factory = factory;
    }

    // Понижение специалиста до пользователя при действующей сессии.
    // До смены роли S1 как ответственный добавляет заметку (200) и видит обращение в списке.
    // После смены роли той же сессией заметка больше не проходит, а обращение из списка пропадает.
    [Fact]
    public async Task SpecialistDemotedToUser_LosesPowersWithinSameSession()
    {
        using HttpClient a = await _factory.UserAAsync();
        using HttpClient s1 = await _factory.Specialist1Async();

        int id = await Tickets.CreateAsync(a);
        await Tickets.TakeAsync(s1, id);

        HttpResponseMessage noteBefore = await s1.PostAsync(
            $"/tickets/{id}/notes", Tickets.Json(new { text = "note before demotion" }));
        List<int> listBefore = await Tickets.ListIdsAsync(s1);

        SetRole(ApiFactory.Specialist1Login, Role.User);

        HttpResponseMessage noteAfter = await s1.PostAsync(
            $"/tickets/{id}/notes", Tickets.Json(new { text = "note after demotion" }));
        List<int> listAfter = await Tickets.ListIdsAsync(s1);

        Assert.Equal(HttpStatusCode.OK, noteBefore.StatusCode);
        Assert.Contains(id, listBefore);
        Assert.NotEqual(HttpStatusCode.OK, noteAfter.StatusCode);
        Assert.DoesNotContain(id, listAfter);
    }

    // Повышение пользователя до специалиста при действующей сессии.
    // До смены роли B не видит чужое обращение (404). После смены роли той же сессией
    // B видит его и получает в списке все обращения.
    [Fact]
    public async Task UserPromotedToSpecialist_GainsPowersWithinSameSession()
    {
        using HttpClient a = await _factory.UserAAsync();
        using HttpClient b = await _factory.UserBAsync();

        int id = await Tickets.CreateAsync(a);

        HttpResponseMessage viewBefore = await b.GetAsync($"/tickets/{id}");

        SetRole(ApiFactory.UserBLogin, Role.Specialist);

        HttpResponseMessage viewAfter = await b.GetAsync($"/tickets/{id}");
        List<int> listAfter = await Tickets.ListIdsAsync(b);

        Assert.Equal(HttpStatusCode.NotFound, viewBefore.StatusCode);
        Assert.Equal(HttpStatusCode.OK, viewAfter.StatusCode);
        Assert.Contains(id, listAfter);
    }

    // Меняет роль учетной записи прямо в хранилище, не трогая сессию.
    private void SetRole(string login, Role role)
    {
        using IServiceScope scope = _factory.Services.CreateScope();
        AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Account account = db.Accounts.Single(a => a.Login == login);
        account.Role = role;
        db.SaveChanges();
    }
}
