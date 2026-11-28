namespace SupportDesk.Api.Domain;

// Внутренняя заметка специалиста. Хранится в отдельной таблице,
// чтобы выборка сообщений не могла вернуть заметку пользователю (D-03).
public class TicketNote
{
    public int Id { get; set; }
    public int TicketId { get; set; }
    public Ticket? Ticket { get; set; }
    public int AuthorId { get; set; }
    public Account? Author { get; set; }
    public required string Text { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}
