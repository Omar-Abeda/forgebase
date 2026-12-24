namespace Forgebase.Application.Common.Exceptions;

public sealed class TooManyRequestsException : Exception
{
    public string Code { get; }
    public TimeSpan RetryAfter { get; }

    public TooManyRequestsException(string code, string message, TimeSpan retryAfter) : base(message)
    {
        Code = code;
        RetryAfter = retryAfter;
    }
}
