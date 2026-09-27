using System.Data;
using Forgebase.Application.Common.Interfaces;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;
using Microsoft.EntityFrameworkCore;

namespace Forgebase.Infrastructure.Persistence;

public sealed class EfUnitOfWork : IUnitOfWork, IAsyncDisposable
{
    private readonly ForgebaseDbContext _dbContext;

    private ILogger<EfUnitOfWork> _logger;

    private IDbContextTransaction? _transaction;

    private bool _disposed;
    private bool _failed;

    public EfUnitOfWork(ForgebaseDbContext dbContext, ILogger<EfUnitOfWork> logger)
    {
        _dbContext = dbContext;
        _logger = logger;
    }

    public async Task BeginTransactionAsync(IsolationLevel isolationLevel = IsolationLevel.ReadCommitted,
        CancellationToken cancellationToken = default)
    {
        ThrowIfUnavailable();


        if (_transaction is not null)
        {
            throw new InvalidOperationException(
                "A transaction is already active.");
        }


        _transaction = await _dbContext.Database.BeginTransactionAsync(
            isolationLevel,
            cancellationToken);
    }


    public async Task CommitAsync(
        CancellationToken cancellationToken = default)
    {
        ThrowIfUnavailable();

        var transaction = _transaction
                          ?? throw new InvalidOperationException(
                              "Transaction not started.");

        // This method now owns cleanup.
        _transaction = null;

        try
        {
            await _dbContext.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch
        {
            _failed = true;

            try
            {
                // Cleanup should still run if the request was cancelled.
                await transaction.RollbackAsync(CancellationToken.None);
            }
            catch (Exception cleanupException)
            {
                LogCleanupFailure("rollback", cleanupException);
            }

            throw;
        }
        finally
        {
            await DisposeTransactionSafelyAsync(transaction);
        }
    }
    
    
    public async Task RollbackAsync(
        CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();

        var transaction = _transaction;

        if (transaction is null)
            return;

        _transaction = null;

        // Do not reuse this unit of work after rolling back.
        _failed = true;

        try
        {
            await transaction.RollbackAsync(cancellationToken);
        }
        finally
        {
            await DisposeTransactionSafelyAsync(transaction);
        }
    }

    public void ClearTrackedChanges()
    {
        ThrowIfUnavailable();
        _dbContext.ChangeTracker.Clear();
    }

    public bool HasChanges()
    {
        ThrowIfUnavailable();
        return _dbContext.ChangeTracker.HasChanges();
    }

    private async Task DisposeTransactionSafelyAsync(
        IDbContextTransaction transaction)
    {
        try
        {
            await transaction.DisposeAsync();
        }
        catch (Exception cleanupException)
        {
            _failed = true;
            LogCleanupFailure("disposal", cleanupException);
        }
    }

    private void LogCleanupFailure(string operation, Exception exception)
    {
        // Avoid logging exception messages that may contain sensitive data.
        _logger.LogError(
            "Transaction {Operation} failed. Exception type: {ExceptionType}.",
            operation,
            exception.GetType().FullName);
    }


    private void ThrowIfUnavailable()
    {
        ThrowIfDisposed();

        if (_failed)
        {
            throw new InvalidOperationException(
                "This unit of work cannot be reused after rollback " +
                "or transaction failure. Start a new scope.");
        }
    }

    private void ThrowIfDisposed()
    {
        if (_disposed)
            throw new ObjectDisposedException(nameof(EfUnitOfWork));
    }
    
    public async ValueTask DisposeAsync()
    {
        if (_disposed)
            return;

        _disposed = true;

        var transaction = _transaction;
        _transaction = null;

        if (transaction is not null)
        {
            await DisposeTransactionSafelyAsync(transaction);
        }

        // The DI container owns and disposes the injected DbContext.
    }

}