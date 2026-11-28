using Microsoft.EntityFrameworkCore;
using SupportDesk.Api.Domain;

namespace SupportDesk.Api.Data;

// Доступ к хранилищу SQLite. К нему обращается только веб-API (TB-3).
public class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options)
    {
    }

    public DbSet<Account> Accounts => Set<Account>();
    public DbSet<Session> Sessions => Set<Session>();
    public DbSet<Ticket> Tickets => Set<Ticket>();
    // Сообщения и заметки лежат в разных таблицах, чтобы выборка сообщений
    // не могла вернуть заметку пользователю (D-03).
    public DbSet<TicketMessage> TicketMessages => Set<TicketMessage>();
    public DbSet<TicketNote> TicketNotes => Set<TicketNote>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Account>().HasIndex(a => a.Login).IsUnique();
        modelBuilder.Entity<Account>().Property(a => a.Role).HasConversion<string>();

        modelBuilder.Entity<Session>()
            .HasOne(s => s.Account)
            .WithMany()
            .HasForeignKey(s => s.AccountId);

        modelBuilder.Entity<Ticket>(ticket =>
        {
            ticket.Property(t => t.Status).HasConversion<string>();
            ticket.HasOne(t => t.Author)
                .WithMany()
                .HasForeignKey(t => t.AuthorId)
                .OnDelete(DeleteBehavior.Restrict);
            ticket.HasOne(t => t.Assignee)
                .WithMany()
                .HasForeignKey(t => t.AssigneeId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<TicketMessage>(message =>
        {
            message.HasOne(m => m.Ticket)
                .WithMany(t => t.Messages)
                .HasForeignKey(m => m.TicketId)
                .OnDelete(DeleteBehavior.Cascade);
            message.HasOne(m => m.Author)
                .WithMany()
                .HasForeignKey(m => m.AuthorId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<TicketNote>(note =>
        {
            note.HasOne(n => n.Ticket)
                .WithMany(t => t.Notes)
                .HasForeignKey(n => n.TicketId)
                .OnDelete(DeleteBehavior.Cascade);
            note.HasOne(n => n.Author)
                .WithMany()
                .HasForeignKey(n => n.AuthorId)
                .OnDelete(DeleteBehavior.Restrict);
        });
    }
}
