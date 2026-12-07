public interface IInvitationTokenGenerator
{
    string Generate();
    string Hash(string token);
}