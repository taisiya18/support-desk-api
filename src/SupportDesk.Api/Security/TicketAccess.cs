using SupportDesk.Api.Domain;

namespace SupportDesk.Api.Security;

// Операции с обращениями из таблицы правил D-02.
public enum TicketOperation
{
    Create,
    List,
    View,
    PostMessage,
    Reopen,
    AddNote,
    Close,
    TakeInWork
}

// Решение функции доступа. NotFound отдается пользователю вместо отказа,
// чтобы чужое обращение не отличалось по ответу от несуществующего (D-02).
public enum AccessDecision
{
    Allowed,
    Forbidden,
    NotFound
}

// Единая функция доступа к обращениям (D-02). Ее вызывает каждая операция
// до любых изменений. Субъект и роль берутся из D-01, автор, ответственный
// и состояние из хранилища. Все, чего нет в таблице правил, запрещено.
public static class TicketAccess
{
    public static AccessDecision Decide(Account subject, TicketOperation operation, Ticket? ticket)
    {
        return subject.Role switch
        {
            Role.User => ForUser(subject, operation, ticket),
            Role.Specialist => ForSpecialist(subject, operation, ticket),
            _ => AccessDecision.Forbidden
        };
    }

    private static AccessDecision ForUser(Account subject, TicketOperation operation, Ticket? ticket)
    {
        if (operation is TicketOperation.Create or TicketOperation.List)
        {
            return AccessDecision.Allowed;
        }

        if (ticket is null)
        {
            return AccessDecision.NotFound;
        }

        // Авторство проверяется раньше состояния, поэтому по тексту отказа
        // пользователь не узнает состояние чужого обращения (D-02).
        if (ticket.AuthorId != subject.Id)
        {
            return AccessDecision.NotFound;
        }

        return operation switch
        {
            TicketOperation.View => AccessDecision.Allowed,
            TicketOperation.PostMessage => ticket.Status != TicketStatus.Closed
                ? AccessDecision.Allowed
                : AccessDecision.Forbidden,
            TicketOperation.Reopen => ticket.Status == TicketStatus.Closed
                ? AccessDecision.Allowed
                : AccessDecision.Forbidden,
            _ => AccessDecision.Forbidden
        };
    }

    private static AccessDecision ForSpecialist(Account subject, TicketOperation operation, Ticket? ticket)
    {
        if (operation == TicketOperation.List)
        {
            return AccessDecision.Allowed;
        }

        // Создавать обращения специалист не может.
        if (operation == TicketOperation.Create)
        {
            return AccessDecision.Forbidden;
        }

        if (ticket is null)
        {
            return AccessDecision.NotFound;
        }

        return operation switch
        {
            TicketOperation.View => AccessDecision.Allowed,
            TicketOperation.TakeInWork =>
                ticket.Status == TicketStatus.New && ticket.AssigneeId is null
                    ? AccessDecision.Allowed
                    : AccessDecision.Forbidden,
            TicketOperation.PostMessage or TicketOperation.AddNote or TicketOperation.Close =>
                ticket.AssigneeId == subject.Id && ticket.Status == TicketStatus.InProgress
                    ? AccessDecision.Allowed
                    : AccessDecision.Forbidden,
            _ => AccessDecision.Forbidden
        };
    }
}
