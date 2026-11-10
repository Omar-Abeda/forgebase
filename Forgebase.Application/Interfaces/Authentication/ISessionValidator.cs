public interface ISessionValidator
{
    Task<bool> ValidateAndTouchAsync(
        Guid userId,
        Guid sessionId,
        CancellationToken cancellationToken = default);
}