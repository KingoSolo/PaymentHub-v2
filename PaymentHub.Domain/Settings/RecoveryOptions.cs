namespace PaymentHub.Domain.Settings
{
    public class RecoveryOptions
    {
        // Set to false to keep the recovery worker from starting (used by HTTP tests).
        public bool Enabled { get; set; } = true;

        // How often the worker looks for stuck payments.
        public int ScanIntervalSeconds { get; set; } = 30;

        // A Processing payment untouched for longer than this is stuck. It must be longer than the 15-second bank timeout.
        public int StaleAfterSeconds { get; set; } = 120;
    }
}
