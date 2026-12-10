namespace Forgebase.Application.Common.Exceptions;

public class ForbiddenException : Exception
{
    public ForbiddenException() : base("Access denied for the active organization.") { }
}
