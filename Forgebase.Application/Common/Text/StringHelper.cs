namespace Forgebase.Application.Common.Text;

public static class StringHelper
{
    public static string TrimRequired(
        string? value,
        bool toLowerCase = false)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new ArgumentException(
                "Value cannot be empty or whitespace.",
                nameof(value));
        }

        var result = value.Trim();

        return toLowerCase
            ? result.ToLowerInvariant()
            : result;
    }
}