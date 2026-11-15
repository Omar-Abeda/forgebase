using Forgebase.Domain.Entities;

public class Otp: BaseEntity
{
    public bool IsPasswordRecovery { get; set; }

    public required string OtpCode {get; set;}

    public Guid UserId {get; set;}

    public bool IsUsed {get; set;} = false;

    public int Attempts {get; set;} = 0;
}