using System.Linq.Expressions;
using Forgebase.Application.Common.Queries;

namespace Forgebase.Infrastructure.Expressions;

public static class FilterExpressionBuilder
{
    public static Expression<Func<T, bool>> Build<T>(FilterRule rule, string propertyName)
    {
        var parameter = Expression.Parameter(typeof(T), "w");

        var property = Expression.Property(parameter, propertyName);

        var targetType = Nullable.GetUnderlyingType(property.Type) ?? property.Type;

        var typedValue = targetType == typeof(Guid)
            ? Guid.Parse(rule.Value)
            : Convert.ChangeType(rule.Value, targetType);
        if (typedValue is DateTime dt)
        {
            typedValue = dt.Kind == DateTimeKind.Unspecified
                ? DateTime.SpecifyKind(dt, DateTimeKind.Utc)
                : dt.ToUniversalTime();
        }

        var constant = Expression.Constant(typedValue, property.Type);

        Expression body = rule.Operation switch
        {
            FilterOperation.Eq => Expression.Equal(property, constant),
            FilterOperation.Neq => Expression.NotEqual(property, constant),
            FilterOperation.Gt => Expression.GreaterThan(property, constant),
            FilterOperation.Gte => Expression.GreaterThanOrEqual(property, constant),
            FilterOperation.Lt => Expression.LessThan(property, constant),
            FilterOperation.Lte => Expression.LessThanOrEqual(property, constant),
            FilterOperation.Contains => Expression.Call(
                property,
                typeof(string).GetMethod(nameof(string.Contains), [typeof(string)])!,
                constant),
            _ => throw new NotSupportedException($"Operation {rule.Operation} not supported")
        };

        return Expression.Lambda<Func<T, bool>>(body, parameter);
    }
}