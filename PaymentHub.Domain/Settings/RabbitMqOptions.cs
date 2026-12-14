namespace PaymentHub.Domain.Settings
{
    public class RabbitMqOptions
    {
        public string HostName { get; set; } = "localhost";
        public int Port { get; set; } = 5672;
        public string VirtualHost { get; set; } = "/";

        // Set through user secrets, never in appsettings.json.
        public string UserName { get; set; } = string.Empty;
        public string Password { get; set; } = string.Empty;

        // Set to false to keep the publisher from starting (used by HTTP tests).
        public bool PublisherEnabled { get; set; } = true;

        // Set to false to keep the consumer from starting (used by HTTP tests).
        public bool ConsumerEnabled { get; set; } = true;
    }
}
