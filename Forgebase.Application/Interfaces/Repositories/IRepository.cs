using System.Linq.Expressions;
using Forgebase.Application.Common.Queries;

namespace Forgebase.Application.Interfaces.Repositories;

public interface IRepository<T> where T: class
{
    Task<T?> GetByIdAsync(Guid id);

    Task<T> AddAsync(T entity);

    Task UpdateAsync(T entity);

    Task<PageResult<T>> PaginateDataAsync(QueryParameters parameters,
        CancellationToken cancellationToken = default, Expression<Func<T, bool>>? predicate = null,
        params Expression<Func<T, object>>[] includes);
}