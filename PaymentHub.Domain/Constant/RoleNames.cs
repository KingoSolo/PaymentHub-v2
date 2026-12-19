namespace PaymentHub.Domain.Constant
{
    // The three roles. Stored by name in the app_role table and written into the token as ClaimTypes.Role.
    public static class RoleNames
    {
        public const string Initiator = "Initiator";     // uploads payment batches and sees its own
        public const string Authorizer = "Authorizer";   // approves or rejects batches uploaded by others
        public const string Admin = "Admin";             // read-only, sees every batch
    }
}
