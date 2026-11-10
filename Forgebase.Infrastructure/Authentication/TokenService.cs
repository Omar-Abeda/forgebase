using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

public class TokenService: ITokenService
{
    private readonly JwtOptions _options;

    private readonly SigningCredentials _signingCredentials;

    public TokenService(IOptions<JwtOptions> options)
    {
        _options = options.Value;

        var keyBytes = Convert.FromBase64String(_options.SigningKeyBase64);

        if(keyBytes.Length < 32)
        {
             throw new InvalidOperationException(
                "JWT signing key must contain at least 32 bytes.");
        }

         var securityKey = new SymmetricSecurityKey(keyBytes);

        _signingCredentials = new SigningCredentials(
            securityKey,
            SecurityAlgorithms.HmacSha256);
       
    }


     public AccessTokenResult CreateAccessToken(
        Guid userId,
        Guid sessionId)
    {
        var now = DateTime.UtcNow;
        var expiresAt = now.AddMinutes(_options.AccessTokenMinutes);

        var claims = new[]
        {
            new Claim(
                JwtRegisteredClaimNames.Sub,
                userId.ToString()),

            new Claim(
                "sid",
                sessionId.ToString()),

            new Claim(
                JwtRegisteredClaimNames.Jti,
                Guid.NewGuid().ToString())
        };

        var token = new JwtSecurityToken(
            issuer: _options.Issuer,
            audience: _options.Audience,
            claims: claims,
            notBefore: now,
            expires: expiresAt,
            signingCredentials: _signingCredentials);

        var encodedToken = new JwtSecurityTokenHandler()
            .WriteToken(token);

        return new AccessTokenResult(encodedToken, expiresAt);
    }

    public string CreateRefreshToken()
    {
        var randomBytes = RandomNumberGenerator.GetBytes(32);

        return Base64UrlEncoder.Encode(randomBytes);
    }

    public string HashRefreshToken(string refreshToken)
    {
        var bytes = Encoding.UTF8.GetBytes(refreshToken);
        var hash = SHA256.HashData(bytes);

        return Convert.ToHexString(hash);
    }



}