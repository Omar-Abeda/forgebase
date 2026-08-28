using System.Diagnostics.CodeAnalysis;
using Forgebase.Application.Interfaces.Repositories;
using Forgebase.Domain.Entities;
using Forgebase.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Forgebase.Infrastructure.Repositories;

[SuppressMessage("ReSharper", "MemberCanBePrivate.Global")]
public class Repository<T>: IRepository<T> where T: BaseEntity
{
    protected readonly ForgebaseDbContext DbContext;
    protected readonly DbSet<T> DbSet;

    public Repository(ForgebaseDbContext dbContext)
    {
        DbContext = dbContext;
        DbSet = DbContext.Set<T>();
    }
    
    
    public virtual async Task<T?> GetByIdAsync(Guid id)
    {
        return await DbSet.FindAsync(id);
    }

    public virtual async Task<T> AddAsync(T entity)
    {
        await DbSet.AddAsync(entity);
        await DbContext.SaveChangesAsync();
        return entity;
    }

    public virtual async Task UpdateAsync(T entity)
    {
        DbSet.Update(entity);
        await DbContext.SaveChangesAsync();
    }
}