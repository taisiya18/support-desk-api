using System.Collections.Concurrent;
using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SupportDesk.Api.Data;

namespace SupportDesk.Api.Tests;

// Пароли не хранятся и не выводятся в открытом виде: SR-07, D-04.
public class PasswordStorageTests : IClassFixture<ApiFactory>
{
    private static readonly (string Login, string Password)[] Accounts =
    {
        (ApiFactory.UserLogin, ApiFactory.UserPassword),
        (ApiFactory.UserBLogin, ApiFactory.UserBPassword),
        (ApiFactory.Specialist1Login, ApiFactory.Specialist1Password),
        (ApiFactory.Specialist2Login, ApiFactory.Specialist2Password)
    };

    private readonly ApiFactory _factory;

    public PasswordStorageTests(ApiFactory factory)
    {
        _factory = factory;
    }

    // SR-07, пункт 1. В хранилище только медленный хеш с солью, ни одного пароля в открытом виде.
    [Fact]
    public async Task StoredValues_ContainNoPasswords_AndUseSaltedPbkdf2()
    {
        using HttpClient client = _factory.CreateClient();
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health")).StatusCode);

        using IServiceScope scope = _factory.Services.CreateScope();
        AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        foreach ((string login, _) in Accounts)
        {
            string stored = await db.Accounts.Where(a => a.Login == login).Select(a => a.PasswordHash).SingleAsync();
            string[] parts = stored.Split('$');

            Assert.Equal(4, parts.Length);
            Assert.Equal("pbkdf2-sha256", parts[0]);
            Assert.Equal("600000", parts[1]);
            Assert.Equal(16, Convert.FromBase64String(parts[2]).Length);
            foreach ((_, string password) in Accounts)
            {
                Assert.DoesNotContain(password, stored);
            }
        }
    }

    // SR-07, пункт 2. Пароль не попадает ни в ответ на вход, ни в журнал сервера.
    [Fact]
    public async Task Login_DoesNotRevealPassword_InResponsesOrServerLog()
    {
        const string wrongPassword = "SR07-wrong-password-marker";
        const string unknownPassword = "SR07-unknown-password-marker";
        var log = new CapturingLoggerProvider();

        using WebApplicationFactory<Program> logged =
            _factory.WithWebHostBuilder(builder => builder.ConfigureLogging(logging => logging.AddProvider(log)));
        using HttpClient client = logged.CreateClient();

        HttpResponseMessage success = await client.PostAsync(
            "/auth/login", Tickets.Json(new { login = ApiFactory.UserLogin, password = ApiFactory.UserPassword }));
        HttpResponseMessage wrong = await client.PostAsync(
            "/auth/login", Tickets.Json(new { login = ApiFactory.UserLogin, password = wrongPassword }));
        HttpResponseMessage unknown = await client.PostAsync(
            "/auth/login", Tickets.Json(new { login = "sr07-unknown-login", password = unknownPassword }));

        Assert.Equal(HttpStatusCode.OK, success.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, unknown.StatusCode);

        string responses = await success.Content.ReadAsStringAsync()
            + await wrong.Content.ReadAsStringAsync()
            + await unknown.Content.ReadAsStringAsync();
        string journal = string.Join("\n", log.Messages);

        // Пустой журнал означал бы, что перехват не сработал, а не что паролей нет.
        Assert.NotEmpty(log.Messages);
        foreach (string secret in new[] { ApiFactory.UserPassword, wrongPassword, unknownPassword })
        {
            Assert.DoesNotContain(secret, responses);
            Assert.DoesNotContain(secret, journal);
        }
    }

    // Сохраняет все сообщения журнала сервера, чтобы искать в них пароль.
    private sealed class CapturingLoggerProvider : ILoggerProvider
    {
        public ConcurrentQueue<string> Messages { get; } = new();

        public ILogger CreateLogger(string categoryName) => new CapturingLogger(Messages);

        public void Dispose()
        {
        }

        private sealed class CapturingLogger : ILogger
        {
            private readonly ConcurrentQueue<string> _messages;

            public CapturingLogger(ConcurrentQueue<string> messages)
            {
                _messages = messages;
            }

            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
                Func<TState, Exception?, string> formatter)
            {
                _messages.Enqueue(formatter(state, exception) + exception);
            }
        }
    }
}
