using System.Net;

namespace SupportDesk.Api.Tests;

// Повторное взятие не заменяет назначенного ответственного, в том числе
// при одновременных запросах двух специалистов: SR-04, D-02.
public class TicketConcurrencyTests : IClassFixture<ApiFactory>
{
    // Гонка проявляется не в каждой попытке, поэтому сценарий повторяется.
    private const int Attempts = 40;

    private readonly ApiFactory _factory;

    public TicketConcurrencyTests(ApiFactory factory)
    {
        _factory = factory;
    }

    // S1 и S2 одновременно берут в работу одно новое обращение.
    // Успех должен получить ровно один из них, второй получает отказ.
    // Если успех получили оба, ответственным остался тот, чья запись прошла
    // последней, и первый специалист незаметно потерял обращение.
    [Fact]
    public async Task ConcurrentTake_ByTwoSpecialists_SucceedsForExactlyOne()
    {
        using HttpClient a = await _factory.UserAAsync();
        using HttpClient s1 = await _factory.Specialist1Async();
        using HttpClient s2 = await _factory.Specialist2Async();

        int bothSucceeded = 0;
        int noneSucceeded = 0;

        for (int i = 0; i < Attempts; i++)
        {
            int id = await Tickets.CreateAsync(a);

            Task<HttpResponseMessage> first = s1.PostAsync($"/tickets/{id}/take", null);
            Task<HttpResponseMessage> second = s2.PostAsync($"/tickets/{id}/take", null);
            HttpResponseMessage[] responses = await Task.WhenAll(first, second);

            int succeeded = responses.Count(r => r.StatusCode == HttpStatusCode.OK);
            if (succeeded == 2)
            {
                bothSucceeded++;
            }
            else if (succeeded == 0)
            {
                noneSucceeded++;
            }
        }

        Assert.True(
            bothSucceeded == 0 && noneSucceeded == 0,
            $"Попыток {Attempts}. Взять обращение удалось обоим специалистам в {bothSucceeded}, никому в {noneSucceeded}.");
    }
}
