namespace SupportDesk.Api.Domain;

// Сообщение в переписке. Его видят и автор обращения, и специалист.
public class TicketMessage
{
    public int Id { get; set; }
    public int TicketId { get; set; }
    public Ticket? Ticket { get; set; }
    public int AuthorId { get; set; }
    public Account? Author { get; set; }
    public required string Text { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}
