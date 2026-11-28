using System.Net;
using System.Text;
using System.Text.Json;

namespace SupportDesk.Api.Tests;

// Общие шаги для проверок обращений. Каждый шаг сразу проверяет код ответа,
// чтобы сбой подготовки не выглядел как результат проверяемого свойства.
internal static class Tickets
{
    public const int MissingId = 999999;

    public static StringContent Json(object body) =>
        new(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");

    public static async Task<int> CreateAsync(
        HttpClient user, string subject = "test subject", string description = "test description")
    {
        HttpResponseMessage response = await user.PostAsync("/tickets", Json(new { subject, description }));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        using JsonDocument document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.GetProperty("id").GetInt32();
    }

    public static async Task TakeAsync(HttpClient specialist, int id)
    {
        HttpResponseMessage response = await specialist.PostAsync($"/tickets/{id}/take", null);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    public static async Task CloseAsync(HttpClient specialist, int id, string resolution = "test resolution")
    {
        await PostOkAsync(specialist, $"/tickets/{id}/close", new { resolution });
    }

    public static async Task PostOkAsync(HttpClient client, string url, object body)
    {
        HttpResponseMessage response = await client.PostAsync(url, Json(body));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    public static async Task<JsonElement> ViewAsync(HttpClient client, int id)
    {
        HttpResponseMessage response = await client.GetAsync($"/tickets/{id}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using JsonDocument document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.Clone();
    }

    // Полный вид обращения глазами специалиста: тема, описание, состояние,
    // решение, сообщения и заметки. Сравнение снимков до и после серии
    // запрещенных запросов показывает, что запись не изменилась.
    public static async Task<string> SnapshotAsync(HttpClient specialist, int id)
    {
        HttpResponseMessage response = await specialist.GetAsync($"/tickets/{id}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadAsStringAsync();
    }

    public static async Task<List<int>> ListIdsAsync(HttpClient client, string url = "/tickets")
    {
        HttpResponseMessage response = await client.GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using JsonDocument document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.EnumerateArray().Select(t => t.GetProperty("id").GetInt32()).ToList();
    }
}
