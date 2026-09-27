namespace Forgebase.Application.Common.Exceptions;

public sealed class BadRequestException: Exception
{
    public string Code { get; }

    public BadRequestException(string code, string message) : base(message)
    {
        Code = code;
    }
    
}