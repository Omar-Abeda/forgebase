namespace Forgebase.Application.Common.Queries;

public enum FilterOperation
{
    Eq,
    Neq,
    In,
    Contains,
    Gt,
    Gte,
    Lt,
    Lte,
}

public class FilterRule
{
    public required string Field { get; init; }
    public required FilterOperation Operation { get; init; }
    public required string Value { get; init; }
}

public enum SortDirection
{
    Asc,
    Desc
}

public class QueryParameters
{
    public int Page { get; init; } = 1;
    public int PageSize { get; init; } = 20;
    public List<FilterRule> Filters { get; init; } = [];
    public string? SortBy { get; init; } = "CreatedAt";
    public SortDirection SortDirection { get; init; } = SortDirection.Desc;
}

public class PageResult<T>
{
    public required IReadOnlyList<T> Data { get; init; }
    public required int Page { get; init; }
    public required int PageSize { get; init; }
    public required int TotalCount { get; init; }
    public int TotalPages => (int)Math.Ceiling(TotalCount / (double)PageSize);
}