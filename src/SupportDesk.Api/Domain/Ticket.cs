namespace SupportDesk.Api.Domain;

public enum TicketStatus
{
    New = 0,
    InProgress = 1,
    Closed = 2
}

// Обращение пользователя в поддержку. Автор и ответственный хранятся
// ссылками на учетные записи, по ним принимается решение о доступе (D-02).
public class Ticket
{
    public int Id { get; set; }
    public required string Subject { get; set; }
    public required string Description { get; set; }
    public TicketStatus Status { get; set; } = TicketStatus.New;

    public int AuthorId { get; set; }
    public Account? Author { get; set; }

    public int? AssigneeId { get; set; }
    public Account? Assignee { get; set; }

    public string? Resolution { get; set; }
    public DateTimeOffset CreatedAt { get; set; }

    public List<TicketMessage> Messages { get; set; } = new();
    public List<TicketNote> Notes { get; set; } = new();
}
