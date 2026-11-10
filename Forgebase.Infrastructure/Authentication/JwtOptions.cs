public sealed class JwtOptions
{
    public required string Issuer { get; init; }
    public required string Audience { get; init; }
    public required string SigningKeyBase64 { get; init; }

    public int AccessTokenMinutes { get; init; } = 15;
}