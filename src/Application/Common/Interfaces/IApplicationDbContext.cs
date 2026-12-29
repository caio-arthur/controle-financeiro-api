using Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;

namespace Application.Common.Interfaces
{
    public interface IApplicationDbContext
    {
        DbSet<Categoria> Categorias { get; }
        DbSet<Application.Financeiro.Criacao> Criacoes { get; }
        DbSet<Lancamento> Lancamentos { get; }
        DbSet<AuditoriaRegistro> AuditoriaRegistros { get; set; }
        DbSet<PenalidadeUsuario> PenalidadeUsuarios { get; set; }
        IModel Model { get; }
        Task<int> SaveChangesAsync(CancellationToken cancellationToken);
        DatabaseFacade Database { get; }
        EntityEntry Add(object entity);
    }
}
