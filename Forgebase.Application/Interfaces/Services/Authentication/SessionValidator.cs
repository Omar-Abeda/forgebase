public sealed class SessionValidator : ISessionValidator
{
    private readonly ISessionRepository _sessionRepository;

    public SessionValidator(ISessionRepository sessionRepository)
    {
        _sessionRepository = sessionRepository;
    }

    public Task<bool> ValidateAndTouchAsync(
        Guid userId,
        Guid sessionId,
        CancellationToken cancellationToken = default)
    {
        var now = DateTime.UtcNow;

        return _sessionRepository.TryTouchActiveSessionAsync(
            userId,
            sessionId,
            now,
            now.AddDays(-30),
            cancellationToken);
    }
}