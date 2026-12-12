namespace PaymentHub.Domain.Enum
{
    public enum AccountType
    {
        Settlement = 1,
        Internal = 2,
    }

    public enum AccountStatus
    {
        Active = 1,
        Inactive = 2,
        Frozen = 3,
        Blocked = 4,
    }

    public enum ParticipantStatus
    {
        Active = 1,
        Inactive = 2,
    }

    public enum ParticipantType
    {
        LocalFi = 1,
        PaymentHubInternal = 2,
        SettlementPartner = 3,
    }

    public enum RequestType
    {
        New = 1,
        Edit = 2,
        Delete = 3
    }
}
