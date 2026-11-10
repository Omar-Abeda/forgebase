public interface ITokenService
{
    AccessTokenResult CreateAccessToken(Guid userId, Guid sessionId);

    string CreateRefreshToken();

    string HashRefreshToken(string refreshToken);
}