using System.Linq.Expressions;
using System.Diagnostics.CodeAnalysis;
using Forgebase.Application.Common.Queries;
using Forgebase.Application.Interfaces.Repositories;
using Forgebase.Domain.Entities;
using Forgebase.Infrastructure.Expressions;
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
    
    public async Task<PageResult<T>> PaginateDataAsync(QueryParameters parameters,
        CancellationToken cancellationToken = default, Expression<Func<T, bool>>? predicate = null,
        params Expression<Func<T, object>>[] includes)
    {
        var pageSize = Math.Clamp(parameters.PageSize, 1, 100);
        var page = Math.Clamp(parameters.Page, 1, int.MaxValue / pageSize);

        IQueryable<T> query = DbSet.Where(w => !w.IsDeleted);
        if (predicate is not null) query = query.Where(predicate);
        foreach (var include in includes) query = query.Include(include);

        query = (from rule in parameters.Filters
                let field = ResolveField(rule.Field)
                select FilterExpressionBuilder.Build<T>(rule, field))
            .Aggregate(query, (current, predicate) => current.Where(predicate));

        var totalCount = await query.CountAsync(cancellationToken);

        var sortedFiled = parameters.SortBy is not null ? ResolveField(parameters.SortBy) : nameof(BaseEntity.CreatedAt);

        var sorted = SortExpressionBuilder.ApplySort(query, sortedFiled, parameters.SortDirection);
        sorted = SortExpressionBuilder.ApplyTieBreaker(sorted, nameof(BaseEntity.Id));

        var data = await sorted.Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(cancellationToken);

        return new PageResult<T>
        {
            Data = data,
            Page = page,
            PageSize = pageSize,
            TotalCount = totalCount,
        };
    }
    
    
    private string ResolveField(string field)
    {
        var match = AllowedFields.FirstOrDefault(f =>
            string.Equals(f, field, StringComparison.OrdinalIgnoreCase));

        return match ?? throw new ArgumentException($"Field '{field}' is not filterable or sortable.");
    }


    private static readonly HashSet<string> AllowedFields = BuildAllowedFields();
    
    private static HashSet<string> BuildAllowedFields()
    {
        var simpleTypes = new[]
        {
            typeof(string), typeof(Guid), typeof(DateTime), typeof(bool),
            typeof(int), typeof(long), typeof(decimal), typeof(double),
        };
        
        var denied = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            nameof(BaseEntity.IsDeleted),
            nameof(BaseEntity.DeletedAt),
        };

        var fields = typeof(T)
            .GetProperties()
            .Where(p =>
            {
                var type = Nullable.GetUnderlyingType(p.PropertyType) ?? p.PropertyType;
                return (simpleTypes.Contains(type) || type.IsEnum)
                       && !denied.Contains(p.Name);
            })
            .Select(p => p.Name);

        return new HashSet<string>(fields, StringComparer.OrdinalIgnoreCase);
    }

    
    
    
}