using System.Net;
using System.Text;

namespace SupportDesk.Api.Tests;

// Заголовок X-Content-Type-Options: nosniff, запись F-06 в реестре находок.
// Проверяются ответы, которые формируют разные части приложения: обработчик,
// общая проверка сессии, общий обработчик ошибок и проверка доступа к обращению.
public class SecurityHeaderTests : IClassFixture<ApiFactory>
{
    private readonly ApiFactory _factory;

    public SecurityHeaderTests(ApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task EveryKindOfResponse_HasNosniffHeader()
    {
        using HttpClient anonymous = _factory.CreateClient();
        HttpClient userA = await _factory.UserAAsync();
        HttpClient userB = await _factory.UserBAsync();
        int id = await Tickets.CreateAsync(userA);

        await AssertNosniffAsync(anonymous.GetAsync("/health"), HttpStatusCode.OK);
        await AssertNosniffAsync(anonymous.GetAsync("/me"), HttpStatusCode.Unauthorized);
        await AssertNosniffAsync(
            anonymous.PostAsync("/auth/login", new StringContent("{broken", Encoding.UTF8, "application/json")),
            HttpStatusCode.BadRequest);
        await AssertNosniffAsync(userA.GetAsync($"/tickets/{id}"), HttpStatusCode.OK);
        await AssertNosniffAsync(userB.GetAsync($"/tickets/{id}"), HttpStatusCode.NotFound);
    }

    private static async Task AssertNosniffAsync(Task<HttpResponseMessage> request, HttpStatusCode expectedStatus)
    {
        HttpResponseMessage response = await request;

        Assert.Equal(expectedStatus, response.StatusCode);
        Assert.True(
            response.Headers.TryGetValues("X-Content-Type-Options", out IEnumerable<string>? values),
            $"{response.RequestMessage?.RequestUri} без X-Content-Type-Options");
        Assert.Equal(new[] { "nosniff" }, values);
    }
}
