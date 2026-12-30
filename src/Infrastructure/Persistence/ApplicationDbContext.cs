using Application.Common.Interfaces;
using Domain.Common.Primitives;
using Domain.Entities;
using Infrastructure.Persistence.Outbox;
using Microsoft.EntityFrameworkCore;
using System.Reflection;
using System.Text.Json;

namespace Infrastructure.Persistence
{
    public class ApplicationDbContext : DbContext, IApplicationDbContext
    {
        public ApplicationDbContext(DbContextOptions<ApplicationDbContext> options) : base(options)
        {
        }

        public DbSet<Inbox> Entradas => Set<Inbox>();
        public DbSet<RespostaWa> Respostas => Set<RespostaWa>();
        public DbSet<Categoria> Categorias => Set<Categoria>();
        public DbSet<Application.Financeiro.Criacao> Criacoes => Set<Application.Financeiro.Criacao>();
        public DbSet<Lancamento> Lancamentos => Set<Lancamento>();
        public DbSet<AuditoriaRegistro> AuditoriaRegistros { get; set; }
        public DbSet<OutboxMensagens> OutboxMensagens { get; set; }
        public DbSet<PenalidadeUsuario> PenalidadeUsuarios { get; set; }

        public override async Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            ProcessarEventosOutbox();

            return await base.SaveChangesAsync(cancellationToken);
        }

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);
            modelBuilder.Entity<Application.Financeiro.Criacao>().ToTable("criacoes")
                .HasKey(c => new { c.TitularId, c.Recurso, c.Chave });

            modelBuilder.ApplyConfigurationsFromAssembly(Assembly.GetExecutingAssembly());
        }

        private void ProcessarEventosOutbox()
        {
            var eventosDeDominio = ChangeTracker
                .Entries<EntidadeComEventos>()
                .Select(entry => entry.Entity)
                .SelectMany(entity =>
                {
                    var eventos = entity.EventosDeDominio.ToList();
                    entity.LimparEventosDeDominio();
                    return eventos;
                })
                .ToList();

            if (!eventosDeDominio.Any())
                return;

            var mensagensOutbox = eventosDeDominio.Select(evento => new OutboxMensagens
            {
                DataCriacao = DateTime.Now,
                Tipo = evento.GetType().AssemblyQualifiedName!,
                Conteudo = JsonSerializer.Serialize(evento, evento.GetType())
            }).ToList();

            OutboxMensagens.AddRange(mensagensOutbox);
        }

    }
}
