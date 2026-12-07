using System.Net.Mail;

namespace backend.Services;

public sealed class SmtpEmailOptions
{
    public string Host { get; set; } = "";
    public int Port { get; set; } = 1025;
    public string? Username { get; set; }
    public string? Password { get; set; }
    public bool EnableSsl { get; set; }
    public string FromAddress { get; set; } = "";
    public string FromName { get; set; } = "Kineline";
    public int TimeoutMilliseconds { get; set; } = 10000;

    public bool IsValid()
    {
        if (string.IsNullOrWhiteSpace(Host)
            || Port is < 1 or > 65535
            || TimeoutMilliseconds is < 1 or > 120000
            || string.IsNullOrWhiteSpace(FromAddress)
            || string.IsNullOrWhiteSpace(FromName)
            || string.IsNullOrWhiteSpace(Username) != string.IsNullOrWhiteSpace(Password))
        {
            return false;
        }

        try
        {
            _ = new MailAddress(FromAddress);
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }
}
