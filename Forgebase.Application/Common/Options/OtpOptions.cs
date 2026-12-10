namespace Forgebase.Application.Common.Options
{
    public class OtpOptions
    {
        public int ExpiryMinutes {get; set;} = 5;

        public bool UseStaticOtp {get; set;} = false;

        public bool RequireForLogin {get; set;} = true;
    }
}