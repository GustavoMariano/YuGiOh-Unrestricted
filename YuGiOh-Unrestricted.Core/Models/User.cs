namespace YuGiOh_Unrestricted.Core.Models;

public class User
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Nickname { get; set; } = "";
    public bool IsAdmin { get; set; } = false;
    [System.Text.Json.Serialization.JsonIgnore]
    public string PasswordHash { get; set; } = "";
    public bool RequiresPasswordReset { get; set; }
    public Guid CredentialVersion { get; set; } = Guid.NewGuid();
    public ICollection<Deck> Decks { get; set; } = new List<Deck>();
}
