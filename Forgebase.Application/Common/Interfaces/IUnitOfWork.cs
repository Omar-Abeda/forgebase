namespace Forgebase.Application.Common.Interfaces;

using System.Data;

public interface IUnitOfWork
{
    Task BeginTransactionAsync(
        IsolationLevel isolationLevel = IsolationLevel.ReadCommitted,
        CancellationToken cancellationToken = default);

    Task CommitAsync(CancellationToken cancellationToken = default);

    Task RollbackAsync(CancellationToken cancellationToken = default);

    void ClearTrackedChanges();

    bool HasChanges();
}