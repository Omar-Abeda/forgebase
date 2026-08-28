namespace Forgebase.Application.Interfaces.Repositories;

public interface IRepository<T> where T: class
{
    Task<T?> GetByIdAsync(Guid id);

    Task<T> AddAsync(T entity);

    Task UpdateAsync(T entity);
}