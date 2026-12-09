using Forgebase.Application.Common.Queries;
using Forgebase.Domain.Entities;
using Forgebase.Infrastructure.Persistence;
using Forgebase.Infrastructure.Repositories;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Forgebase.Test.Repositories;

public sealed class RepositoryPaginationTests
{
    [Fact]
    public async Task PaginateDataAsync_FiltersGuidBeforeCounting()
    {
        await using var context = CreateContext();
        var selected = CreateEntity(1, "Selected");
        await context.AddRangeAsync(selected, CreateEntity(2, "Other"));
        await context.SaveChangesAsync();
        var result = await CreateRepository(context).PaginateDataAsync(new QueryParameters
        {
            Filters = [new FilterRule
            {
                Field = nameof(TestEntity.Id), Operation = FilterOperation.Eq, Value = selected.Id.ToString()
            }]
        });
        Assert.Equal(1, result.TotalCount);
        Assert.Equal(selected.Id, Assert.Single(result.Data).Id);
    }

    [Fact]
    public async Task PaginateDataAsync_LargePageDoesNotOverflowOffset()
    {
        await using var context = CreateContext();
        await context.AddAsync(CreateEntity(1, "First"));
        await context.SaveChangesAsync();
        var result = await CreateRepository(context).PaginateDataAsync(new QueryParameters
        {
            Page = int.MaxValue, PageSize = 100
        });
        Assert.Empty(result.Data);
        Assert.Equal(int.MaxValue / 100, result.Page);
        Assert.Equal(1, result.TotalCount);
    }

    [Fact]
    public async Task PaginateDataAsync_ReturnsRequestedPage_WithCorrectMetadata()
    {
        await using var context = CreateContext();
        var entities = Enumerable.Range(1, 5)
            .Select(index => CreateEntity(index, $"Item {index}"))
            .ToArray();
        await context.AddRangeAsync(entities);
        await context.SaveChangesAsync();

        var result = await CreateRepository(context).PaginateDataAsync(new QueryParameters
        {
            Page = 2,
            PageSize = 2,
            SortBy = nameof(TestEntity.Sequence),
            SortDirection = SortDirection.Asc,
        });

        Assert.Equal(2, result.Page);
        Assert.Equal(2, result.PageSize);
        Assert.Equal(5, result.TotalCount);
        Assert.Equal(3, result.TotalPages);
        Assert.Equal([3, 4], result.Data.Select(entity => entity.Sequence));
    }

    [Fact]
    public async Task PaginateDataAsync_ClampsPageAndPageSize_ToSupportedBounds()
    {
        await using var context = CreateContext();
        await context.AddRangeAsync(
            CreateEntity(1, "First"),
            CreateEntity(2, "Second"));
        await context.SaveChangesAsync();

        var result = await CreateRepository(context).PaginateDataAsync(new QueryParameters
        {
            Page = 0,
            PageSize = 500,
            SortBy = nameof(TestEntity.Sequence),
            SortDirection = SortDirection.Asc,
        });

        Assert.Equal(1, result.Page);
        Assert.Equal(100, result.PageSize);
        Assert.Equal(2, result.Data.Count);
    }

    [Fact]
    public async Task PaginateDataAsync_ExcludesSoftDeletedEntities()
    {
        await using var context = CreateContext();
        await context.AddRangeAsync(
            CreateEntity(1, "Visible"),
            CreateEntity(2, "Deleted", isDeleted: true));
        await context.SaveChangesAsync();

        var result = await CreateRepository(context).PaginateDataAsync(new QueryParameters());

        var entity = Assert.Single(result.Data);
        Assert.Equal("Visible", entity.Name);
        Assert.Equal(1, result.TotalCount);
    }

    [Fact]
    public async Task PaginateDataAsync_AppliesFiltersBeforeCountingAndPaging()
    {
        await using var context = CreateContext();
        await context.AddRangeAsync(
            CreateEntity(1, "Alpha"),
            CreateEntity(2, "Beta"),
            CreateEntity(3, "Alphabet"));
        await context.SaveChangesAsync();

        var result = await CreateRepository(context).PaginateDataAsync(new QueryParameters
        {
            Filters =
            [
                new FilterRule
                {
                    Field = nameof(TestEntity.Name),
                    Operation = FilterOperation.Contains,
                    Value = "Alpha",
                },
            ],
            SortBy = nameof(TestEntity.Sequence),
            SortDirection = SortDirection.Asc,
        });

        Assert.Equal(2, result.TotalCount);
        Assert.Equal(["Alpha", "Alphabet"], result.Data.Select(entity => entity.Name));
    }

    [Fact]
    public async Task PaginateDataAsync_UsesIdAsTieBreaker_ForStableOrdering()
    {
        await using var context = CreateContext();
        var largerId = new Guid("00000000-0000-0000-0000-000000000002");
        var smallerId = new Guid("00000000-0000-0000-0000-000000000001");
        await context.AddRangeAsync(
            CreateEntity(1, "Same", id: largerId),
            CreateEntity(2, "Same", id: smallerId));
        await context.SaveChangesAsync();

        var result = await CreateRepository(context).PaginateDataAsync(new QueryParameters
        {
            SortBy = nameof(TestEntity.Name),
            SortDirection = SortDirection.Asc,
        });

        Assert.Equal([smallerId, largerId], result.Data.Select(entity => entity.Id));
    }

    [Fact]
    public async Task PaginateDataAsync_RejectsFieldsThatAreNotAllowed()
    {
        await using var context = CreateContext();

        var exception = await Assert.ThrowsAsync<ArgumentException>(() =>
            CreateRepository(context).PaginateDataAsync(new QueryParameters
            {
                SortBy = nameof(BaseEntity.IsDeleted),
            }));

        Assert.Contains(nameof(BaseEntity.IsDeleted), exception.Message);
    }

    private static Repository<TestEntity> CreateRepository(ForgebaseDbContext context) => new(context);

    private static TestDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<ForgebaseDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        return new TestDbContext(options);
    }

    private static TestEntity CreateEntity(int sequence, string name, bool isDeleted = false, Guid? id = null) =>
        new()
        {
            Id = id ?? Guid.NewGuid(),
            Sequence = sequence,
            Name = name,
            IsDeleted = isDeleted,
            CreatedAt = DateTime.UtcNow.AddMinutes(sequence),
        };

    private sealed class TestDbContext(DbContextOptions<ForgebaseDbContext> options)
        : ForgebaseDbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder builder)
        {
            base.OnModelCreating(builder);
            builder.Entity<TestEntity>().HasKey(entity => entity.Id);
        }
    }

    private sealed class TestEntity : BaseEntity
    {
        public required string Name { get; init; }
        public int Sequence { get; init; }
    }
}
