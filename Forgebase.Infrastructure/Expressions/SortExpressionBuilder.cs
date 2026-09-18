using System.Linq.Expressions;
using Forgebase.Application.Common.Queries;

namespace Forgebase.Infrastructure.Expressions;

public static class SortExpressionBuilder
{
    public static IOrderedQueryable<T> ApplySort<T>(
        IQueryable<T> query,
        string propertyName,
        SortDirection direction)
    {
        var keySelector = BuildKeySelector<T>(propertyName);
        return direction == SortDirection.Asc ? query.OrderBy(keySelector) : query.OrderByDescending(keySelector);
    }


    public static IOrderedQueryable<T> ApplyTieBreaker<T>(IOrderedQueryable<T> query, string propertyName)
    {
        var keySelector = BuildKeySelector<T>(propertyName);
        return query.ThenBy(keySelector);
    }

    private static Expression<Func<T, object>> BuildKeySelector<T>(string propertyName)
    {
        var parameter = Expression.Parameter(typeof(T), "w");
        var property = Expression.Property(parameter, propertyName);
        var boxed = Expression.Convert(property, typeof(object));
        return Expression.Lambda<Func<T, object>>(boxed, parameter);
    }
}