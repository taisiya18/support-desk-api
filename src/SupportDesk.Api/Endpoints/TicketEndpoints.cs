using Microsoft.EntityFrameworkCore;
using SupportDesk.Api.Data;
using SupportDesk.Api.Domain;
using SupportDesk.Api.Security;

namespace SupportDesk.Api.Endpoints;

// В моделях запроса нет полей автора, роли и состояния: их определяет сервер (SR-05).
public record CreateTicketRequest(string? Subject, string? Description);
public record TextRequest(string? Text);
public record CloseTicketRequest(string? Resolution);

// Краткая модель списка, без сообщений и заметок (D-03).
public record TicketSummaryResponse(int Id, string Subject, string Status, DateTimeOffset CreatedAt);

// Автор показывается отображаемым именем и ролью, логин в ответы не попадает (D-03).
public record MessageResponse(int Id, string AuthorDisplayName, string AuthorRole, string Text, DateTimeOffset CreatedAt);
public record NoteResponse(int Id, string AuthorDisplayName, string Text, DateTimeOffset CreatedAt);

// Модель для пользователя. Поля заметок в ней нет (D-03).
public record TicketForUserResponse(
    int Id, string Subject, string Description, string Status, string? Resolution,
    IReadOnlyList<MessageResponse> Messages);

// Модель для специалиста, дополнительно содержит заметки.
public record TicketForSpecialistResponse(
    int Id, string Subject, string Description, string Status, string? Resolution,
    IReadOnlyList<MessageResponse> Messages, IReadOnlyList<NoteResponse> Notes);

public static class TicketEndpoints
{
    public static void MapTicketEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/tickets", CreateAsync);
        app.MapGet("/tickets", ListAsync);
        app.MapGet("/tickets/{id:int}", ViewAsync);
        app.MapPost("/tickets/{id:int}/messages", PostMessageAsync);
        app.MapPost("/tickets/{id:int}/notes", AddNoteAsync);
        app.MapPost("/tickets/{id:int}/take", TakeAsync);
        app.MapPost("/tickets/{id:int}/close", CloseAsync);
        app.MapPost("/tickets/{id:int}/reopen", ReopenAsync);
    }

    private static async Task<IResult> CreateAsync(
        CreateTicketRequest request, CurrentUser currentUser, AppDbContext db, CancellationToken ct)
    {
        Account subject = currentUser.Account!;

        IResult? denied = Deny(TicketAccess.Decide(subject, TicketOperation.Create, null));
        if (denied is not null)
        {
            return denied;
        }

        if (string.IsNullOrWhiteSpace(request.Subject) || string.IsNullOrWhiteSpace(request.Description))
        {
            return BadInput();
        }

        // Автором записывается субъект из D-01, поле автора из запроса не читается (SR-05).
        Ticket ticket = new()
        {
            Subject = request.Subject,
            Description = request.Description,
            Status = TicketStatus.New,
            AuthorId = subject.Id,
            CreatedAt = DateTimeOffset.UtcNow
        };

        db.Tickets.Add(ticket);
        await db.SaveChangesAsync(ct);

        return Results.Created($"/tickets/{ticket.Id}", Summary(ticket));
    }

    private static async Task<IResult> ListAsync(CurrentUser currentUser, AppDbContext db, CancellationToken ct)
    {
        Account subject = currentUser.Account!;

        IResult? denied = Deny(TicketAccess.Decide(subject, TicketOperation.List, null));
        if (denied is not null)
        {
            return denied;
        }

        // Условие выборки строится по субъекту из D-01, параметры запроса в него не попадают (D-02).
        IQueryable<Ticket> query = db.Tickets;
        if (subject.Role == Role.User)
        {
            query = query.Where(t => t.AuthorId == subject.Id);
        }

        List<Ticket> tickets = await query.OrderBy(t => t.Id).ToListAsync(ct);
        return Results.Ok(tickets.Select(Summary).ToList());
    }

    private static async Task<IResult> ViewAsync(
        int id, CurrentUser currentUser, AppDbContext db, CancellationToken ct)
    {
        Account subject = currentUser.Account!;
        bool specialist = subject.Role == Role.Specialist;

        IQueryable<Ticket> query = db.Tickets
            .Include(t => t.Messages).ThenInclude(m => m.Author);

        // Запрос пользователя к таблице заметок не обращается (D-03).
        if (specialist)
        {
            query = query.Include(t => t.Notes).ThenInclude(n => n.Author);
        }

        Ticket? ticket = await query.FirstOrDefaultAsync(t => t.Id == id, ct);

        IResult? denied = Deny(TicketAccess.Decide(subject, TicketOperation.View, ticket));
        if (denied is not null)
        {
            return denied;
        }

        // Модель ответа выбирает сервер по роли из D-01 (D-03).
        if (specialist)
        {
            return Results.Ok(ForSpecialist(ticket!));
        }

        return Results.Ok(ForUser(ticket!));
    }

    private static async Task<IResult> PostMessageAsync(
        int id, TextRequest request, CurrentUser currentUser, AppDbContext db, CancellationToken ct)
    {
        Account subject = currentUser.Account!;
        Ticket? ticket = await db.Tickets.FirstOrDefaultAsync(t => t.Id == id, ct);

        IResult? denied = Deny(TicketAccess.Decide(subject, TicketOperation.PostMessage, ticket));
        if (denied is not null)
        {
            return denied;
        }

        if (string.IsNullOrWhiteSpace(request.Text))
        {
            return BadInput();
        }

        db.TicketMessages.Add(new TicketMessage
        {
            TicketId = ticket!.Id,
            AuthorId = subject.Id,
            Text = request.Text,
            CreatedAt = DateTimeOffset.UtcNow
        });
        await db.SaveChangesAsync(ct);

        return Results.Ok(Summary(ticket));
    }

    private static async Task<IResult> AddNoteAsync(
        int id, TextRequest request, CurrentUser currentUser, AppDbContext db, CancellationToken ct)
    {
        Account subject = currentUser.Account!;
        Ticket? ticket = await db.Tickets.FirstOrDefaultAsync(t => t.Id == id, ct);

        IResult? denied = Deny(TicketAccess.Decide(subject, TicketOperation.AddNote, ticket));
        if (denied is not null)
        {
            return denied;
        }

        if (string.IsNullOrWhiteSpace(request.Text))
        {
            return BadInput();
        }

        db.TicketNotes.Add(new TicketNote
        {
            TicketId = ticket!.Id,
            AuthorId = subject.Id,
            Text = request.Text,
            CreatedAt = DateTimeOffset.UtcNow
        });
        await db.SaveChangesAsync(ct);

        return Results.Ok(Summary(ticket));
    }

    private static async Task<IResult> TakeAsync(
        int id, CurrentUser currentUser, AppDbContext db, CancellationToken ct)
    {
        Account subject = currentUser.Account!;
        Ticket? ticket = await db.Tickets.FirstOrDefaultAsync(t => t.Id == id, ct);

        IResult? denied = Deny(TicketAccess.Decide(subject, TicketOperation.TakeInWork, ticket));
        if (denied is not null)
        {
            return denied;
        }

        // Условие "новое и без ответственного" проверяется еще раз в самой записи,
        // одной командой к базе. Если обращение успел взять другой специалист,
        // строка не изменится и запрос получит отказ, ответственный не заменяется (SR-04).
        int updated = await db.Tickets
            .Where(t => t.Id == id && t.Status == TicketStatus.New && t.AssigneeId == null)
            .ExecuteUpdateAsync(setters =>
            {
                setters.SetProperty(t => t.AssigneeId, (int?)subject.Id);
                setters.SetProperty(t => t.Status, TicketStatus.InProgress);
            }, ct);

        if (updated == 0)
        {
            return Deny(AccessDecision.Forbidden)!;
        }

        ticket!.AssigneeId = subject.Id;
        ticket.Status = TicketStatus.InProgress;
        return Results.Ok(Summary(ticket));
    }

    private static async Task<IResult> CloseAsync(
        int id, CloseTicketRequest request, CurrentUser currentUser, AppDbContext db, CancellationToken ct)
    {
        Account subject = currentUser.Account!;
        Ticket? ticket = await db.Tickets.FirstOrDefaultAsync(t => t.Id == id, ct);

        IResult? denied = Deny(TicketAccess.Decide(subject, TicketOperation.Close, ticket));
        if (denied is not null)
        {
            return denied;
        }

        if (string.IsNullOrWhiteSpace(request.Resolution))
        {
            return BadInput();
        }

        ticket!.Resolution = request.Resolution;
        ticket.Status = TicketStatus.Closed;
        await db.SaveChangesAsync(ct);

        return Results.Ok(Summary(ticket));
    }

    private static async Task<IResult> ReopenAsync(
        int id, TextRequest request, CurrentUser currentUser, AppDbContext db, CancellationToken ct)
    {
        Account subject = currentUser.Account!;
        Ticket? ticket = await db.Tickets.FirstOrDefaultAsync(t => t.Id == id, ct);

        IResult? denied = Deny(TicketAccess.Decide(subject, TicketOperation.Reopen, ticket));
        if (denied is not null)
        {
            return denied;
        }

        if (string.IsNullOrWhiteSpace(request.Text))
        {
            return BadInput();
        }

        // Обращение возвращается в работу к тому же специалисту, комментарий
        // пользователя сохраняется как обычное сообщение переписки.
        db.TicketMessages.Add(new TicketMessage
        {
            TicketId = ticket!.Id,
            AuthorId = subject.Id,
            Text = request.Text,
            CreatedAt = DateTimeOffset.UtcNow
        });
        ticket.Status = TicketStatus.InProgress;
        await db.SaveChangesAsync(ct);

        return Results.Ok(Summary(ticket));
    }

    private static IResult? Deny(AccessDecision decision) => decision switch
    {
        AccessDecision.Allowed => null,
        AccessDecision.NotFound => Results.Json(
            new { error = "ticket not found" }, statusCode: StatusCodes.Status404NotFound),
        _ => Results.Json(
            new { error = "operation not allowed" }, statusCode: StatusCodes.Status403Forbidden)
    };

    private static IResult BadInput() => Results.Json(
        new { error = "bad request" }, statusCode: StatusCodes.Status400BadRequest);

    private static string Name(TicketStatus status) => status switch
    {
        TicketStatus.New => "new",
        TicketStatus.InProgress => "in_progress",
        _ => "closed"
    };

    private static TicketSummaryResponse Summary(Ticket ticket) =>
        new(ticket.Id, ticket.Subject, Name(ticket.Status), ticket.CreatedAt);

    private static MessageResponse Message(TicketMessage message) => new(
        message.Id,
        message.Author!.DisplayName,
        message.Author.Role.ToString(),
        message.Text,
        message.CreatedAt);

    private static TicketForUserResponse ForUser(Ticket ticket) => new(
        ticket.Id, ticket.Subject, ticket.Description, Name(ticket.Status), ticket.Resolution,
        ticket.Messages.OrderBy(m => m.Id).Select(Message).ToList());

    private static TicketForSpecialistResponse ForSpecialist(Ticket ticket) => new(
        ticket.Id, ticket.Subject, ticket.Description, Name(ticket.Status), ticket.Resolution,
        ticket.Messages.OrderBy(m => m.Id).Select(Message).ToList(),
        ticket.Notes.OrderBy(n => n.Id)
            .Select(n => new NoteResponse(n.Id, n.Author!.DisplayName, n.Text, n.CreatedAt))
            .ToList());
}
