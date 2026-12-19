namespace PaymentHub.Domain.Settings
{
    // Token settings. Key is a secret: it belongs in user secrets, never in appsettings.json.
    public class JwtSettings
    {
        public string Key { get; set; } = string.Empty;
        public string Issuer { get; set; } = string.Empty;
        public string Audience { get; set; } = string.Empty;
        public int DurationInMinutes { get; set; } = 60;
    }
}
