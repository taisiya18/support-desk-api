using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;

namespace SupportDesk.Api.Tests;

// Поднимает приложение в памяти с отдельной временной базой и собственной учебной
// записью, чтобы тесты не зависели от секретов на машине разработчика.
public class ApiFactory : WebApplicationFactory<Program>
{
    public const string UserLogin = "tests-user";
    public const string UserPassword = "tests-user-password";
    public const string UserDisplayName = "Tests User";

    // Второй пользователь и два специалиста нужны для проверок вида
    // "B обращается к обращению A" и "S2 вмешивается в обращение S1".
    public const string UserBLogin = "tests-user-b";
    public const string UserBPassword = "tests-user-b-password";
    public const string UserBDisplayName = "Tests Second User";
    public const string Specialist1Login = "tests-spec-1";
    public const string Specialist1Password = "tests-spec-1-password";
    public const string Specialist1DisplayName = "Tests Specialist One";
    public const string Specialist2Login = "tests-spec-2";
    public const string Specialist2Password = "tests-spec-2-password";
    public const string Specialist2DisplayName = "Tests Specialist Two";

    // Сессии хранятся на время жизни фабрики, чтобы не выполнять вход в каждом тесте.
    private readonly ConcurrentDictionary<string, string> _sessions = new();

    private readonly string _databasePath =
        Path.Combine(Path.GetTempPath(), $"supportdesk-tests-{Guid.NewGuid():N}.db");

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        // Development выбран намеренно, тк в нем ASP.NET Core включает страницу ошибок
        // для разработчика. Проверка ответа об ошибке имеет смысл только в этом окружении.
        builder.UseEnvironment("Development");

        builder.ConfigureAppConfiguration((_, configuration) =>
        {
            configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:AppDb"] = $"Data Source={_databasePath}",
                ["SeedAccounts:0:Login"] = UserLogin,
                ["SeedAccounts:0:DisplayName"] = UserDisplayName,
                ["SeedAccounts:0:Role"] = "User",
                ["SeedAccounts:0:Password"] = UserPassword,
                ["SeedAccounts:1:Login"] = UserBLogin,
                ["SeedAccounts:1:DisplayName"] = UserBDisplayName,
                ["SeedAccounts:1:Role"] = "User",
                ["SeedAccounts:1:Password"] = UserBPassword,
                ["SeedAccounts:2:Login"] = Specialist1Login,
                ["SeedAccounts:2:DisplayName"] = Specialist1DisplayName,
                ["SeedAccounts:2:Role"] = "Specialist",
                ["SeedAccounts:2:Password"] = Specialist1Password,
                ["SeedAccounts:3:Login"] = Specialist2Login,
                ["SeedAccounts:3:DisplayName"] = Specialist2DisplayName,
                ["SeedAccounts:3:Role"] = "Specialist",
                ["SeedAccounts:3:Password"] = Specialist2Password
            });
        });
    }

    public Task<HttpClient> UserAAsync() => CreateClientForAsync(UserLogin, UserPassword);
    public Task<HttpClient> UserBAsync() => CreateClientForAsync(UserBLogin, UserBPassword);
    public Task<HttpClient> Specialist1Async() => CreateClientForAsync(Specialist1Login, Specialist1Password);
    public Task<HttpClient> Specialist2Async() => CreateClientForAsync(Specialist2Login, Specialist2Password);

    // Клиент с заголовком Authorization от имени указанной учетной записи.
    public async Task<HttpClient> CreateClientForAsync(string login, string password)
    {
        HttpClient client = CreateClient();

        if (!_sessions.TryGetValue(login, out string? sessionId))
        {
            string body = JsonSerializer.Serialize(new { login, password });
            HttpResponseMessage response = await client.PostAsync(
                "/auth/login", new StringContent(body, Encoding.UTF8, "application/json"));
            response.EnsureSuccessStatusCode();

            using JsonDocument document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            sessionId = document.RootElement.GetProperty("sessionId").GetString()!;
            _sessions[login] = sessionId;
        }

        client.DefaultRequestHeaders.Add("Authorization", $"Bearer {sessionId}");
        return client;
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);

        if (!disposing)
        {
            return;
        }

        // SQLite в режиме wal создает рядом с базой еще два файла.
        foreach (string suffix in new[] { "", "-wal", "-shm" })
        {
            try
            {
                File.Delete(_databasePath + suffix);
            }
            catch (IOException)
            {
                // Временный файл мог остаться занятым, для теста это не важно.
            }
        }
    }
}
