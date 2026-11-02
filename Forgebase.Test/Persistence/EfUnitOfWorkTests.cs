// using System.Data;
// using System.Data.Common;
// using Forgebase.Application.Common.Interfaces;
// using Forgebase.Domain.Entities;
// using Forgebase.Infrastructure;
// using Forgebase.Infrastructure.Persistence;
// using Microsoft.EntityFrameworkCore;
// using Microsoft.EntityFrameworkCore.Infrastructure;
// using Microsoft.EntityFrameworkCore.Storage;
// using Microsoft.Extensions.Configuration;
// using Microsoft.Extensions.DependencyInjection;
// using Microsoft.Extensions.Logging;
// using Xunit;
//
// namespace Forgebase.Test.Persistence;
//
// public sealed class EfUnitOfWorkTests
// {
//     [Theory]
//     [InlineData(IsolationLevel.ReadCommitted)]
//     [InlineData(IsolationLevel.Serializable)]
//     public async Task Begin_ForwardsIsolationAndCancellation_RejectsNestedTransaction(IsolationLevel isolation)
//     {
//         await using var fixture = new Fixture();
//         using var cancellation = new CancellationTokenSource();
//         await fixture.Unit.BeginTransactionAsync(isolation, cancellation.Token);
//         Assert.Equal(isolation, fixture.Manager.Isolation);
//         Assert.Equal(cancellation.Token, fixture.Manager.Token);
//         await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.Unit.BeginTransactionAsync());
//         Assert.Equal(1, fixture.Manager.BeginCalls);
//     }
//
//     [Fact]
//     public async Task BeginFailure_AllowsRetry()
//     {
//         await using var fixture = new Fixture();
//         fixture.Manager.BeginError = new InvalidOperationException("begin failed");
//         Assert.Same(fixture.Manager.BeginError,
//             await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.Unit.BeginTransactionAsync()));
//         fixture.Manager.BeginError = null;
//         await fixture.Unit.BeginTransactionAsync();
//         Assert.Equal(IsolationLevel.ReadCommitted, fixture.Manager.Isolation);
//     }
//
//     [Fact]
//     public async Task CommitWithoutTransaction_ThrowsWithoutSaving()
//     {
//         await using var fixture = new Fixture();
//         await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.Unit.CommitAsync());
//         Assert.Empty(fixture.Manager.Events);
//     }
//
//     [Fact]
//     public async Task Commit_SavesBeforeCommitting_DisposesAndAllowsAnotherTransaction()
//     {
//         await using var fixture = new Fixture();
//         using var cancellation = new CancellationTokenSource();
//         fixture.Context.Users.Add(new User { Username = "saved" });
//         await fixture.Unit.BeginTransactionAsync();
//         var transaction = fixture.Manager.Transaction;
//         await fixture.Unit.CommitAsync(cancellation.Token);
//         Assert.Equal(new[] { "save", "commit", "dispose" }, fixture.Manager.Events);
//         Assert.Equal(cancellation.Token, fixture.Context.SaveToken);
//         Assert.Equal(cancellation.Token, transaction.CommitToken);
//         Assert.False(fixture.Unit.HasChanges());
//         fixture.Context.ChangeTracker.Clear();
//         Assert.Equal("saved", (await fixture.Context.Users.SingleAsync()).Username);
//         await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.Unit.CommitAsync());
//         await fixture.Unit.BeginTransactionAsync();
//         Assert.NotSame(transaction, fixture.Manager.Transaction);
//     }
//
//     [Theory]
//     [InlineData(false, false)]
//     [InlineData(false, true)]
//     [InlineData(true, false)]
//     [InlineData(true, true)]
//     public async Task CommitFailure_PreservesOriginalError_CleansUpAndPreventsReuse(bool failCommit, bool failCleanup)
//     {
//         await using var fixture = new Fixture();
//         await fixture.Unit.BeginTransactionAsync();
//         var original = new InvalidOperationException("original failure");
//         if (failCommit) fixture.Manager.Transaction.CommitError = original;
//         else fixture.Context.SaveError = original;
//         if (failCleanup)
//         {
//             fixture.Manager.Transaction.RollbackError = new Exception("secret rollback details");
//             fixture.Manager.Transaction.DisposeError = new Exception("secret disposal details");
//         }
//
//         Assert.Same(original, await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.Unit.CommitAsync()));
//         Assert.Equal(failCommit ? new[] { "save", "commit", "rollback", "dispose" }
//             : new[] { "save", "rollback", "dispose" }, fixture.Manager.Events);
//         Assert.Equal(CancellationToken.None, fixture.Manager.Transaction.RollbackToken);
//         await AssertUnavailable(fixture.Unit);
//         await fixture.Unit.RollbackAsync();
//         if (failCleanup)
//         {
//             Assert.Equal(2, fixture.Logger.Messages.Count);
//             Assert.All(fixture.Logger.Messages, message => Assert.DoesNotContain("secret", message));
//             Assert.Contains(fixture.Logger.Messages, message => message.Contains("rollback"));
//             Assert.Contains(fixture.Logger.Messages, message => message.Contains("disposal"));
//         }
//     }
//
//     [Fact]
//     public async Task CancelledCommit_RollsBackWithUncancelledToken()
//     {
//         await using var fixture = new Fixture();
//         await fixture.Unit.BeginTransactionAsync();
//         using var cancellation = new CancellationTokenSource();
//         cancellation.Cancel();
//         fixture.Context.SaveError = new OperationCanceledException(cancellation.Token);
//         await Assert.ThrowsAsync<OperationCanceledException>(() => fixture.Unit.CommitAsync(cancellation.Token));
//         Assert.Equal(cancellation.Token, fixture.Context.SaveToken);
//         Assert.Equal(CancellationToken.None, fixture.Manager.Transaction.RollbackToken);
//         Assert.Equal(new[] { "save", "rollback", "dispose" }, fixture.Manager.Events);
//         await AssertUnavailable(fixture.Unit);
//     }
//
//     [Theory]
//     [InlineData(false)]
//     [InlineData(true)]
//     public async Task Rollback_DisposesEvenOnFailure_AndPreventsReuse(bool fails)
//     {
//         await using var fixture = new Fixture();
//         await fixture.Unit.BeginTransactionAsync();
//         using var cancellation = new CancellationTokenSource();
//         if (fails)
//         {
//             var error = new InvalidOperationException("rollback failed");
//             fixture.Manager.Transaction.RollbackError = error;
//             Assert.Same(error, await Assert.ThrowsAsync<InvalidOperationException>(() =>
//                 fixture.Unit.RollbackAsync(cancellation.Token)));
//         }
//         else await fixture.Unit.RollbackAsync(cancellation.Token);
//         Assert.Equal(cancellation.Token, fixture.Manager.Transaction.RollbackToken);
//         await fixture.Unit.RollbackAsync();
//         Assert.Equal(new[] { "rollback", "dispose" }, fixture.Manager.Events);
//         await AssertUnavailable(fixture.Unit);
//     }
//
//     [Fact]
//     public async Task RollbackWithoutTransaction_IsNoOp_AndAllowsBegin()
//     {
//         await using var fixture = new Fixture();
//         await fixture.Unit.RollbackAsync();
//         Assert.Empty(fixture.Manager.Events);
//         await fixture.Unit.BeginTransactionAsync();
//     }
//
//     [Fact]
//     public async Task DisposalFailureAfterCommit_IsLoggedAndPreventsReuse()
//     {
//         await using var fixture = new Fixture();
//         await fixture.Unit.BeginTransactionAsync();
//         fixture.Manager.Transaction.DisposeError = new Exception("secret");
//         await fixture.Unit.CommitAsync();
//         Assert.Contains("disposal", Assert.Single(fixture.Logger.Messages));
//         await AssertUnavailable(fixture.Unit);
//     }
//
//     [Fact]
//     public async Task ChangeTracking_DetectsAddedModifiedDeleted_AndClearDetachesWithoutSaving()
//     {
//         await using var fixture = new Fixture();
//         Assert.False(fixture.Unit.HasChanges());
//         var user = new User { Username = "original" };
//         fixture.Context.Users.Add(user);
//         Assert.True(fixture.Unit.HasChanges());
//         await fixture.Context.SaveChangesAsync();
//         Assert.False(fixture.Unit.HasChanges());
//         user.Username = "modified";
//         Assert.True(fixture.Unit.HasChanges());
//         fixture.Unit.ClearTrackedChanges();
//         Assert.False(fixture.Unit.HasChanges());
//         Assert.Empty(fixture.Context.ChangeTracker.Entries());
//         var persisted = await fixture.Context.Users.SingleAsync();
//         Assert.Equal("original", persisted.Username);
//         fixture.Context.Users.Remove(persisted);
//         Assert.True(fixture.Unit.HasChanges());
//         fixture.Unit.ClearTrackedChanges();
//         Assert.False(fixture.Unit.HasChanges());
//         Assert.Equal(1, await fixture.Context.Users.CountAsync());
//     }
//
//     [Theory]
//     [InlineData(false)]
//     [InlineData(true)]
//     public async Task Dispose_IsIdempotent_RejectsOperations_AndLeavesContextUsable(bool activeTransaction)
//     {
//         await using var fixture = new Fixture();
//         if (activeTransaction) await fixture.Unit.BeginTransactionAsync();
//         await fixture.Unit.DisposeAsync();
//         await fixture.Unit.DisposeAsync();
//         Assert.Equal(activeTransaction ? new[] { "dispose" } : Array.Empty<string>(), fixture.Manager.Events);
//         await Assert.ThrowsAsync<ObjectDisposedException>(() => fixture.Unit.BeginTransactionAsync());
//         await Assert.ThrowsAsync<ObjectDisposedException>(() => fixture.Unit.CommitAsync());
//         await Assert.ThrowsAsync<ObjectDisposedException>(() => fixture.Unit.RollbackAsync());
//         Assert.Throws<ObjectDisposedException>(() => fixture.Unit.HasChanges());
//         Assert.Throws<ObjectDisposedException>(() => fixture.Unit.ClearTrackedChanges());
//         fixture.Context.Users.Add(new User { Username = "context still alive" });
//         await fixture.Context.SaveChangesAsync();
//     }
//
//     [Fact]
//     public async Task DependencyInjection_ResolvesSameUnitWithinScope_AndDifferentUnitsAcrossScopes()
//     {
//         var services = new ServiceCollection();
//         services.AddLogging();
//         services.AddInfrastructure(new ConfigurationBuilder().AddInMemoryCollection(
//             new Dictionary<string, string?> { ["ConnectionStrings:DefaultConnection"] = "Host=localhost;Database=test" }).Build());
//         await using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
//         await using var first = provider.CreateAsyncScope();
//         await using var second = provider.CreateAsyncScope();
//         var unit = first.ServiceProvider.GetRequiredService<IUnitOfWork>();
//         Assert.IsType<EfUnitOfWork>(unit);
//         Assert.Same(unit, first.ServiceProvider.GetRequiredService<IUnitOfWork>());
//         Assert.NotSame(unit, second.ServiceProvider.GetRequiredService<IUnitOfWork>());
//         first.ServiceProvider.GetRequiredService<ForgebaseDbContext>().Users.Add(new User { Username = "shared" });
//         Assert.True(unit.HasChanges());
//     }
//
//     private static async Task AssertUnavailable(EfUnitOfWork unit)
//     {
//         await Assert.ThrowsAsync<InvalidOperationException>(() => unit.BeginTransactionAsync());
//         await Assert.ThrowsAsync<InvalidOperationException>(() => unit.CommitAsync());
//         Assert.Throws<InvalidOperationException>(() => unit.HasChanges());
//         Assert.Throws<InvalidOperationException>(() => unit.ClearTrackedChanges());
//     }
//
//     private sealed class Fixture : IAsyncDisposable
//     {
//         public TestContext Context { get; } = new();
//         public RecordingLogger Logger { get; } = new();
//         public TestTransactionManager Manager => Context.GetService<IDbContextTransactionManager>() as TestTransactionManager
//             ?? throw new InvalidOperationException("Test transaction manager was not registered.");
//         public EfUnitOfWork Unit { get; }
//         public Fixture() => Unit = new EfUnitOfWork(Context, Logger);
//         public async ValueTask DisposeAsync()
//         {
//             await Unit.DisposeAsync();
//             await Context.DisposeAsync();
//         }
//     }
//
//     private sealed class TestContext() : ForgebaseDbContext(new DbContextOptionsBuilder<ForgebaseDbContext>()
//         .UseInMemoryDatabase(Guid.NewGuid().ToString())
//         .ReplaceService<IDbContextTransactionManager, TestTransactionManager>().Options)
//     {
//         public Exception? SaveError { get; set; }
//         public CancellationToken SaveToken { get; private set; }
//         public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
//         {
//             ((TestTransactionManager)this.GetService<IDbContextTransactionManager>()).Events.Add("save");
//             SaveToken = cancellationToken;
//             return SaveError is null ? base.SaveChangesAsync(cancellationToken) : Task.FromException<int>(SaveError);
//         }
//     }
//
//     // Implements EF's transaction service so relational extension methods can be exercised
//     // without pretending that the InMemory provider supports real database transactions.
//     public sealed class TestTransactionManager : IRelationalTransactionManager
//     {
//         public List<string> Events { get; } = [];
//         public TestTransaction Transaction { get; private set; } = null!;
//         public IsolationLevel Isolation { get; private set; }
//         public CancellationToken Token { get; private set; }
//         public int BeginCalls { get; private set; }
//         public Exception? BeginError { get; set; }
//         public IDbContextTransaction? CurrentTransaction => Transaction;
//         public Task<IDbContextTransaction> BeginTransactionAsync(IsolationLevel isolationLevel, CancellationToken cancellationToken = default)
//         {
//             BeginCalls++;
//             Isolation = isolationLevel;
//             Token = cancellationToken;
//             if (BeginError is not null) return Task.FromException<IDbContextTransaction>(BeginError);
//             Transaction = new TestTransaction(Events);
//             return Task.FromResult<IDbContextTransaction>(Transaction);
//         }
//         public Task<IDbContextTransaction> BeginTransactionAsync(CancellationToken cancellationToken = default) =>
//             BeginTransactionAsync(IsolationLevel.Unspecified, cancellationToken);
//         public IDbContextTransaction BeginTransaction() => throw new NotSupportedException();
//         public IDbContextTransaction BeginTransaction(IsolationLevel isolationLevel) => throw new NotSupportedException();
//         public void CommitTransaction() => throw new NotSupportedException();
//         public Task CommitTransactionAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
//         public void RollbackTransaction() => throw new NotSupportedException();
//         public Task RollbackTransactionAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
//         public IDbContextTransaction? UseTransaction(DbTransaction? transaction) => throw new NotSupportedException();
//         public IDbContextTransaction? UseTransaction(DbTransaction? transaction, Guid transactionId) => throw new NotSupportedException();
//         public Task<IDbContextTransaction?> UseTransactionAsync(DbTransaction? transaction, CancellationToken cancellationToken = default) => throw new NotSupportedException();
//         public Task<IDbContextTransaction?> UseTransactionAsync(DbTransaction? transaction, Guid transactionId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
//         public void ResetState() { }
//         public Task ResetStateAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
//     }
//
//     public sealed class TestTransaction(List<string> events) : IDbContextTransaction
//     {
//         public Guid TransactionId { get; } = Guid.NewGuid();
//         public Exception? CommitError { get; set; }
//         public Exception? RollbackError { get; set; }
//         public Exception? DisposeError { get; set; }
//         public CancellationToken CommitToken { get; private set; }
//         public CancellationToken RollbackToken { get; private set; }
//         public Task CommitAsync(CancellationToken cancellationToken = default)
//         {
//             events.Add("commit");
//             CommitToken = cancellationToken;
//             return CommitError is null ? Task.CompletedTask : Task.FromException(CommitError);
//         }
//         public Task RollbackAsync(CancellationToken cancellationToken = default)
//         {
//             events.Add("rollback");
//             RollbackToken = cancellationToken;
//             return RollbackError is null ? Task.CompletedTask : Task.FromException(RollbackError);
//         }
//         public ValueTask DisposeAsync()
//         {
//             events.Add("dispose");
//             return DisposeError is null ? ValueTask.CompletedTask : ValueTask.FromException(DisposeError);
//         }
//         public void Commit() => throw new NotSupportedException();
//         public void Rollback() => throw new NotSupportedException();
//         public void Dispose() => throw new NotSupportedException();
//     }
//
//     private sealed class RecordingLogger : ILogger<EfUnitOfWork>
//     {
//         public List<string> Messages { get; } = [];
//         public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
//         public bool IsEnabled(LogLevel logLevel) => true;
//         public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
//             Func<TState, Exception?, string> formatter)
//         {
//             Assert.Equal(LogLevel.Error, logLevel);
//             Assert.Null(exception);
//             Messages.Add(formatter(state, exception));
//         }
//     }
// }
