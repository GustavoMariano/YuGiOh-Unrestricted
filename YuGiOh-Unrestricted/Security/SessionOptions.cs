namespace YuGiOh_Unrestricted.Security;

public sealed class SessionOptions
{
    public int LifetimeMinutes { get; set; } = 480;
    public int AttemptsPerOrigin { get; set; } = 10;
    public int RevalidationSeconds { get; set; } = 15;
    public string? GameHubOrigin { get; set; }
}
